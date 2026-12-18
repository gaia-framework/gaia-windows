namespace GaiaDesktop.Shared.Services.Voice;

public sealed record LiveCameraSource(string Id, string Name);

/// <summary>A call-scoped surface owned by the camera. It never enters the SDK or the media library.</summary>
public abstract record LiveCameraPreview(LiveCameraSource Camera, int StreamFps);

/// <summary>One transport per call. A positive rate requires H.264, zero selects JPEG snapshots.</summary>
public sealed record LiveCameraSender(int StreamFps, Func<byte[], Task> Send);

public interface ILiveCamera
{
    Task<IReadOnlyList<LiveCameraSource>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Attaches a local preview on the UI thread once, then samples independently for the call.</summary>
    Task StreamAsync(LiveCameraSource source, Action<LiveCameraPreview> attachPreview,
        LiveCameraSender sender, CancellationToken cancellationToken);
}
