using System.Net.WebSockets;

namespace Gaia.Sdk.Realtime;

public sealed class RealtimeConnectOptions
{
    public required string Platform { get; init; }

    public string? ConversationId { get; init; }
}

public sealed class RealtimeConfigureOptions
{
    public bool UseAudio { get; init; } = true;

    public string? Instructions { get; init; }

    public object? Tools { get; init; }

    public string? Voice { get; init; }

    public string? Model { get; init; }
}

public enum RealtimeSessionMessageKind
{
    Text,
    Binary,
    Close,
}

public sealed class RealtimeSessionMessage
{
    public required RealtimeSessionMessageKind Kind { get; init; }

    public string? Text { get; init; }

    public byte[]? Binary { get; init; }

    public WebSocketCloseStatus? CloseStatus { get; init; }

    public string? CloseStatusDescription { get; init; }
}
