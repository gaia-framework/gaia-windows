namespace GaiaDesktop.Shared.Services.Voice;

public sealed record LiveCameraSource(string Id, string Name);

public interface ILiveCamera
{
    Task<IReadOnlyList<LiveCameraSource>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Starts from the UI thread on explicit consent. No frames are persisted or replayed.</summary>
    Task StreamAsync(LiveCameraSource source, Func<byte[], Task> send, CancellationToken cancellationToken);
}
