using System.Text;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Voice;

namespace Gaia.Sdk.Contracts.Services.Voice;

public interface IRealtimeVoiceSessionService
{
    Task<IRealtimeVoiceSession> ConnectAsync(string platform, string? conversationId = null, CancellationToken cancellationToken = default);

    Task<IRealtimeVoiceSession> ConnectVoiceAsync(
        VoiceModelDto model,
        string conversationId,
        string? recoverSessionId = null,
        CancellationToken cancellationToken = default) => model.Runtime == "realtime" ? ConnectAsync(model.Provider, conversationId, cancellationToken) : throw new NotSupportedException("This voice service does not support Live.");
}

public interface IRealtimeVoiceSession : IAsyncDisposable
{
    bool IsOpen { get; }

    Task ConfigureAsync(RealtimeVoiceConfigureOptions options, CancellationToken cancellationToken = default);

    Task SendTextAsync(string text, string platform, CancellationToken cancellationToken = default);

    Task SendToolApprovalDecisionAsync(string approvalRequestId, string decision, CancellationToken cancellationToken = default);

    Task SendPlaybackCompletedAsync(string continuationId, CancellationToken cancellationToken = default);

    Task SendPlaybackCancelledAsync(string continuationId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    Task SendAudioAsync(byte[] audio, CancellationToken cancellationToken = default);

    Task<RealtimeVoiceSessionMessage> ReceiveAsync(CancellationToken cancellationToken = default);

    Task CloseAsync(string reason, CancellationToken cancellationToken = default);
}

public sealed class RealtimeVoiceConfigureOptions
{
    public bool UseAudio { get; init; } = true;

    public string[] ClientTransports { get; init; } = ["websocket"];
    /// <summary>The host provides call-owned child inspection and canonical child approval review.</summary>
    public bool SupportsSubagents { get; init; }

    public bool SupportsAgentTeams { get; init; }

    public string? Instructions { get; init; }

    public string? DelegationMode { get; init; }

    public string? VoiceInstructions { get; init; }

    public ToolReference[]? Tools { get; init; }

    public string? Voice { get; init; }

    public string? Model { get; init; }
}

public enum RealtimeVoiceSessionMessageKind
{
    Text,
    Binary,
    Close,
}

public sealed class RealtimeVoiceSessionMessage
{
    public required RealtimeVoiceSessionMessageKind Kind { get; init; }

    private string? text;
    private byte[]? utf8Text;

    public string? Text
    {
        get => text ?? (utf8Text == null ? null : text = Encoding.UTF8.GetString(utf8Text));
        init => text = value;
    }

    public byte[]? Binary { get; init; }

    // A detached, SDK-validated Live event; legacy Realtime messages still use Text.
    public JsonElement? LiveEvent { get; private init; }

    public static RealtimeVoiceSessionMessage FromLiveEvent(JsonElement value, ReadOnlySpan<byte> utf8) => new()
    {
        Kind = RealtimeVoiceSessionMessageKind.Text,
        LiveEvent = value.Clone(),
        utf8Text = utf8.ToArray()
    };
}
