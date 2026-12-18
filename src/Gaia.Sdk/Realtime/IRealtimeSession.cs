namespace Gaia.Sdk.Realtime;

public interface IRealtimeSession : IAsyncDisposable
{
    bool IsOpen { get; }

    Task ConfigureAsync(RealtimeConfigureOptions options, CancellationToken cancellationToken = default);

    Task SendTextAsync(string text, string platform, CancellationToken cancellationToken = default);

    Task SendToolApprovalDecisionAsync(string approvalRequestId, string decision, CancellationToken cancellationToken = default);

    Task SendPlaybackCompletedAsync(string continuationId, CancellationToken cancellationToken = default);

    Task SendPlaybackCancelledAsync(string continuationId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    Task SendBinaryAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);

    Task<RealtimeSessionMessage> ReceiveAsync(CancellationToken cancellationToken = default);

    Task CloseAsync(string reason, CancellationToken cancellationToken = default);
}
