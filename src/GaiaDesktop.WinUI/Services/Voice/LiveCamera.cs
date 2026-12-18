using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using GaiaDesktop.Shared.Services.Voice;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace GaiaDesktop.WinUI.Services.Voice;

/// <summary>Opens video only. Voice retains exclusive ownership of its microphone.</summary>
internal sealed class LiveCamera : ILiveCamera
{
    public async Task<IReadOnlyList<LiveCameraSource>> ListAsync(CancellationToken cancellationToken)
    {
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture).AsTask(cancellationToken);
        return devices.Where(device => device.IsEnabled)
            .Select(device => new LiveCameraSource(device.Id, device.Name))
            .ToArray();
    }

    public async Task StreamAsync(LiveCameraSource device, Action<LiveCameraPreview> attachPreview,
        LiveCameraSender sender, CancellationToken cancellationToken)
    {
        // Initialize on the UI thread so Windows can present camera consent.
        using var capture = await OpenAsync(device.Id, sender.StreamFps > 0, cancellationToken);
        var source = capture.FrameSources.Values
            .Where(item => item.Info.SourceKind == MediaFrameSourceKind.Color)
            .OrderByDescending(item => item.Info.MediaStreamType == MediaStreamType.VideoPreview)
            .FirstOrDefault() ?? throw new InvalidOperationException("No color video stream.");

        var fps = await SelectRateAsync(source, sender.StreamFps, cancellationToken);
        var size = PreviewSize(source.CurrentFormat.VideoFormat);
        using var reader = await StartReaderAsync(capture, source, size, fps > 0, cancellationToken);
        var feed = new LiveCameraFeed();
        reader.FrameArrived += feed.ReadFrame;

        try
        {
            await feed.RunAsync(device, attachPreview, sender, fps, cancellationToken);
        }
        finally
        {
            reader.FrameArrived -= feed.ReadFrame;
            await reader.StopAsync();
        }
    }

    private static async Task<MediaCapture> OpenAsync(string id, bool configureRate, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var capture = new MediaCapture();

        try
        {
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                VideoDeviceId = id,
                StreamingCaptureMode = StreamingCaptureMode.Video,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                SharingMode = configureRate ? MediaCaptureSharingMode.ExclusiveControl : MediaCaptureSharingMode.SharedReadOnly
            }).AsTask(token);
            return capture;
        }
        catch (COMException) when (configureRate && !token.IsCancellationRequested)
        {
            capture.Dispose();
            return await OpenAsync(id, false, token);
        }
        catch
        {
            capture.Dispose();
            throw;
        }
    }

    private static async Task<int> SelectRateAsync(MediaFrameSource source, int requested, CancellationToken token)
    {
        if (requested <= 0)
            return 0;

        var format = source.SupportedFormats
            .Where(item => item.VideoFormat.Width >= 320 && item.VideoFormat.Height >= 240)
            .OrderByDescending(item => Math.Min(requested, FrameRate(item)))
            .ThenBy(item => Math.Abs(FrameRate(item) - requested))
            .ThenBy(item => Math.Abs((long)item.VideoFormat.Width - 640) + Math.Abs((long)item.VideoFormat.Height - 360))
            .FirstOrDefault();

        if (format != null)
        {
            try
            {
                await source.SetFormatAsync(format).AsTask(token);
            }
            catch (Exception error) when (error is COMException or InvalidOperationException or UnauthorizedAccessException)
            {
                // Shared cameras keep the rate chosen by the device owner.
            }
        }

        var actual = FrameRate(source.CurrentFormat);
        return actual > 0 ? Math.Min(requested, actual) : requested;
    }

    private static int FrameRate(MediaFrameFormat format) => format.FrameRate.Denominator == 0
        ? 0 : (int)Math.Round((double)format.FrameRate.Numerator / format.FrameRate.Denominator);

    private static BitmapSize PreviewSize(VideoMediaFrameFormat format)
    {
        var scale = Math.Min(1, 640d / Math.Max(format.Width, format.Height));
        return new BitmapSize
        {
            Width = 2 * (uint)Math.Max(1, Math.Round(format.Width * scale / 2)),
            Height = 2 * (uint)Math.Max(1, Math.Round(format.Height * scale / 2))
        };
    }

    private static async Task<MediaFrameReader> StartReaderAsync(MediaCapture capture, MediaFrameSource source,
        BitmapSize size, bool stream, CancellationToken token)
    {
        MediaFrameReader? reader = null;
        try
        {
            var subtype = stream ? MediaEncodingSubtypes.Nv12 : MediaEncodingSubtypes.Bgra8;
            reader = await capture.CreateFrameReaderAsync(source, subtype, size).AsTask(token);
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;

            if (await reader.StartAsync().AsTask(token) != MediaFrameReaderStartStatus.Success)
                throw new InvalidOperationException("Could not start the camera.");

            return reader;
        }
        catch (Exception error) when (stream && error is COMException or InvalidOperationException or ArgumentException)
        {
            reader?.Dispose();
            return await StartReaderAsync(capture, source, size, false, token);
        }
        catch
        {
            reader?.Dispose();
            throw;
        }
    }
}
