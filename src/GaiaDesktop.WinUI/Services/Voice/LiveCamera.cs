using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GaiaDesktop.Shared.Services.Voice;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

namespace GaiaDesktop.WinUI.Services.Voice;

/// <summary>Captures the latest color frame on demand. The call's microphone remains owned by its audio transport.</summary>
internal sealed class LiveCamera : ILiveCamera
{
    public async Task<IReadOnlyList<LiveCameraSource>> ListAsync(CancellationToken cancellationToken)
    {
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture).AsTask(cancellationToken);
        return devices.Where(device => device.IsEnabled)
            .Select(device => new LiveCameraSource(device.Id, device.Name))
            .ToArray();
    }

    public async Task StreamAsync(LiveCameraSource device, Func<byte[], Task> send, CancellationToken cancellationToken)
    {
        // Initialize on the UI thread so Windows can present camera consent.
        cancellationToken.ThrowIfCancellationRequested();
        using var capture = new MediaCapture();

        await capture.InitializeAsync(new MediaCaptureInitializationSettings
        {
            VideoDeviceId = device.Id,
            StreamingCaptureMode = StreamingCaptureMode.Video,
            MemoryPreference = MediaCaptureMemoryPreference.Cpu,
            SharingMode = MediaCaptureSharingMode.SharedReadOnly
        }).AsTask(cancellationToken).ConfigureAwait(false);

        var source = capture.FrameSources.Values
            .Where(source => source.Info.SourceKind == MediaFrameSourceKind.Color)
            .OrderByDescending(source => source.Info.MediaStreamType == MediaStreamType.VideoPreview)
            .FirstOrDefault() ?? throw new InvalidOperationException("No color video stream.");

        using var reader = await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8)
            .AsTask(cancellationToken).ConfigureAwait(false);
        reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;

        if (await reader.StartAsync().AsTask(cancellationToken).ConfigureAwait(false) != MediaFrameReaderStartStatus.Success)
            throw new InvalidOperationException("Could not start the camera.");

        try
        {
            await PumpAsync(reader, send, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await reader.StopAsync();
        }
    }

    private static async Task PumpAsync(MediaFrameReader reader, Func<byte[], Task> send, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var jpeg = await ReadFrameAsync(reader, token).ConfigureAwait(false);

            token.ThrowIfCancellationRequested();
            await send(jpeg).ConfigureAwait(false);
            await Task.Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
        }
    }

    private static async Task<byte[]> ReadFrameAsync(MediaFrameReader reader, CancellationToken token)
    {
        // Subscribe only while awaiting a fresh sample. Keep neither the reader's buffers nor a queue
        // during the delay between frames. A disconnected device times out independently of audio.
        var next = new TaskCompletionSource<SoftwareBitmap>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnFrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
        {
            if (next.Task.IsCompleted)
                return;

            try
            {
                using var frame = sender.TryAcquireLatestFrame();
                var sample = frame?.VideoMediaFrame?.SoftwareBitmap;

                if (sample != null && !next.TrySetResult(sample))
                    sample.Dispose();
            }
            catch (Exception error)
            {
                next.TrySetException(error);
            }
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        using var cancellation = deadline.Token.Register(() => next.TrySetCanceled(deadline.Token));
        reader.FrameArrived += OnFrameArrived;

        try
        {
            using var bitmap = await next.Task.ConfigureAwait(false);
            var jpeg = await EncodeAsync(bitmap, 640, token).ConfigureAwait(false);

            // Keep the control socket responsive on busy scenes as well as for static feeds.
            return jpeg.Length <= 48 * 1024 ? jpeg : await EncodeAsync(bitmap, 320, token).ConfigureAwait(false);
        }
        finally
        {
            reader.FrameArrived -= OnFrameArrived;
        }
    }

    private static async Task<byte[]> EncodeAsync(SoftwareBitmap bitmap, int maxEdge, CancellationToken token)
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
