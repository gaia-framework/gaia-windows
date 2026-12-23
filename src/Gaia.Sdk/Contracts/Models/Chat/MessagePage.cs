using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Chat;

public sealed record MessagePageRequest(
    int Limit = 50,
    string? Before = null,
    string? After = null,
    string? AroundMessageId = null,
    bool IncludeIntermediate = false,
    string? SourceConversationId = null,
    string? AnswerMessageId = null);

public sealed class MessagePage
{
    public required List<ChatMessage> Messages { get; init; }
    public string? OlderCursor { get; init; }
    public string? NewerCursor { get; init; }
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public long? LatestMessageSequence { get; init; }
    public bool AtLatest { get; init; }
}
