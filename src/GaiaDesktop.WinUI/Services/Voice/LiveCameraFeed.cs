using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using GaiaDesktop.Services.Voice;
using GaiaDesktop.Shared.Services.Voice;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Capture.Frames;
using Windows.Storage.Streams;

namespace GaiaDesktop.WinUI.Services.Voice;

internal sealed record WinCameraPreview(LiveCameraSource Device, int Fps, SoftwareBitmapSource Surface)
    : LiveCameraPreview(Device, Fps);

/// <summary>Latest-frame display and a separately paced, single-flight encoder. No capture is queued behind audio.</summary>
internal sealed class LiveCameraFeed
{
    private readonly Channel<SoftwareBitmap> previews = LatestFrame();
    private readonly Channel<SoftwareBitmap> samples = LatestFrame();

    private static Channel<SoftwareBitmap> LatestFrame() => Channel.CreateBounded<SoftwareBitmap>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
        static dropped => dropped.Dispose());

    public void ReadFrame(MediaFrameReader reader, MediaFrameArrivedEventArgs args)
    {
        try
        {
            using var frame = reader.TryAcquireLatestFrame();
            if (frame?.VideoMediaFrame?.SoftwareBitmap is { } bitmap)
                Offer(bitmap);
        }
        catch (Exception error)
        {
            previews.Writer.TryComplete(error);
        }
    }

    internal void Offer(SoftwareBitmap frame)
    {
        try
        {
            var sample = SoftwareBitmap.Copy(frame);
            if (!samples.Writer.TryWrite(sample))
                sample.Dispose();
        }
        finally
        {
            if (!previews.Writer.TryWrite(frame))
                frame.Dispose();
        }
    }

    public async Task RunAsync(LiveCameraSource device, Action<LiveCameraPreview> attach,
        LiveCameraSender sender, int fps, CancellationToken token)
    {
        using var surface = new SoftwareBitmapSource();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        var rate = new Progress<int>(active =>
        {
            if (!token.IsCancellationRequested)
                attach(new WinCameraPreview(device, active, surface));
        });
        var sending = Task.Run(() => PublishAsync(sender, fps, rate, deadline.Token), deadline.Token);

        try
        {
            while (true)
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                using var bitmap = await previews.Reader.ReadAsync(deadline.Token);
                token.ThrowIfCancellationRequested();
                if (sending.IsCompleted)
                    await sending;

                using var display = SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                await surface.SetBitmapAsync(display);
            }
        }
        finally
        {
            deadline.Cancel();
            previews.Writer.TryComplete();
            samples.Writer.TryComplete();
            try
            {
                await sending;
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                // Discard pending frames when the camera stops. Never flush a previous camera into a new call.
            }
            finally
            {
                while (previews.Reader.TryRead(out var preview))
                    preview.Dispose();
                while (samples.Reader.TryRead(out var sample))
                    sample.Dispose();
            }
        }
    }

    private async Task PublishAsync(LiveCameraSender sender, int fps, IProgress<int> rate, CancellationToken token)
    {
        if (fps > 0)
            await StreamAsync(sender, fps, rate, token).ConfigureAwait(false);

        rate.Report(0);
        while (true)
        {
            using (var sample = await samples.Reader.ReadAsync(token).ConfigureAwait(false))
            {
                using var bitmap = SoftwareBitmap.Convert(sample, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                var jpeg = await EncodeJpegAsync(bitmap, 640, token).ConfigureAwait(false);
                if (jpeg.Length > 48 * 1024)
                    jpeg = await EncodeJpegAsync(bitmap, 320, token).ConfigureAwait(false);

                token.ThrowIfCancellationRequested();
                await sender.SendJpeg(jpeg).ConfigureAwait(false);
            }

            await Task.Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
        }
    }

    private async Task StreamAsync(LiveCameraSender sender, int fps, IProgress<int> rate, CancellationToken token)
    {
        LiveH264Encoder? encoder = null;
        byte[]? pixels = null;
        var period = (double)Stopwatch.Frequency / fps;
        var next = 0d;

        try
        {
            while (true)
            {
                using var sample = await samples.Reader.ReadAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (sample.BitmapPixelFormat != BitmapPixelFormat.Nv12)
                    return;

                // Fractional deadlines tolerate clock jitter at 29.97 and 59.94 Hz, without catching up in bursts.
                var now = Stopwatch.GetTimestamp();
                if (now < next - period * 0.45)
                    continue;

                next = Math.Max(next + period, now + period * 0.55);
                byte[] unit;

                try
                {
                    if (encoder == null)
                    {
                        encoder = new LiveH264Encoder(sample.PixelWidth, sample.PixelHeight, fps);
                        pixels = new byte[sample.PixelWidth * sample.PixelHeight * 3 / 2];
                        rate.Report(fps);
                    }

                    sample.CopyToBuffer(pixels!.AsBuffer());
                    unit = encoder.Encode(pixels!);
                }
                catch (Exception)
                {
                    // Missing Media Foundation codec or unsupported camera format. Fall back without losing audio.
                    return;
                }

                token.ThrowIfCancellationRequested();
                await sender.SendH264(unit).ConfigureAwait(false);
            }
        }
        finally
        {
            encoder?.Dispose();
        }
    }

    private static async Task<byte[]> EncodeJpegAsync(SoftwareBitmap bitmap, int maxEdge, CancellationToken token)
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, stream).AsTask(token).ConfigureAwait(false);
        encoder.SetSoftwareBitmap(bitmap);
        var scale = Math.Min(1, (double)maxEdge / Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));
        encoder.BitmapTransform.ScaledWidth = (uint)Math.Max(1, Math.Round(bitmap.PixelWidth * scale));
        encoder.BitmapTransform.ScaledHeight = (uint)Math.Max(1, Math.Round(bitmap.PixelHeight * scale));
        await encoder.FlushAsync().AsTask(token).ConfigureAwait(false);

        stream.Seek(0);
        var bytes = new byte[checked((int)stream.Size)];
        using var input = stream.AsStreamForRead();
        await input.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return bytes;
    }
}
