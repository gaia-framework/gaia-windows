namespace Gaia.Sdk.Contracts.Models.Memories;

public sealed class MemoryItem
{
    public string Id { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string? ProjectId { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class MemoryPage
{
    public List<MemoryItem> Memories { get; set; } = new();
    public int Total { get; set; }
    public string? NextCursor { get; set; }
}

public sealed class UpdateMemoryRequest
{
    public string Memory { get; set; } = string.Empty;
}

public sealed class UpdateMemoryResponse
{
    public MemoryItem Memory { get; set; } = new();
}

public sealed class ClearMemoriesResult
{
    public int DeletedCount { get; set; }
}

public sealed record FreshChatDefault(bool Fresh)
{
    public bool? WorkUpdatesSupported { get; init; }
}
public sealed record OrganizeMemoryReceipt(int Queued);
public sealed record MemoryLearningPreference(bool Enabled, bool Available);
public sealed record LearnedMemory(string Id, string Kind, string State, string Quote, string Verification,
    string ConversationId, string MessageId, string? ProjectId, long ObservedAt, bool Pinned, string Basis, long? SupersededAt, List<MemoryActionLink> Actions, List<MemorySupport>? Support = null)
{
    public string EvidenceSummary => string.Join("\n", (Support ?? []).Select(s => string.Join(" · ", s.Role, s.Quote, s.ConversationId + (s.ObservedAt is long at ? " · " + DateTimeOffset.FromUnixTimeMilliseconds(at).ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture) : ""))));
    public string Description => Kind.Replace('_',' ') + " · " + State + (SupersededAt.HasValue ? " · earlier version" : "") + (Pinned ? " · pinned" : "");
    public bool CanComplete => IsCurrent && Kind == "prospective" && State == "open";
    public bool IsCurrent => !SupersededAt.HasValue;
    public string PinLabel => Pinned ? "Unpin" : "Pin";
    public string ActionSummary => string.Join(", ", Actions.Select(a => a.Kind + " · " + a.Status + (a.DeliveryStatus is null ? "" : " · " + a.DeliveryStatus) + (a.DeliveryReceipt is null ? "" : " · " + a.DeliveryReceipt.At) + (a.ExecutionReceipt is null ? "" : " · " + a.ExecutionReceipt.Status + " · " + a.ExecutionReceipt.At)));
}
public sealed record MemoryActionLink(string Kind, string Status, string ResourceId, string? DeliveryStatus, MemoryExecutionReceipt? ExecutionReceipt = null, MemoryExecutionReceipt? DeliveryReceipt = null);
public sealed record MemorySupport(string MessageId, string ConversationId, string Role, string Quote, long? ObservedAt = null);
public sealed record MemoryExecutionReceipt(string Id, string Status, string At);
public sealed record MemoryRevisionReceipt(string Id);
public sealed record LearnedMemoryChange(
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Content = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Pinned = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? State = null);
public sealed record LearnedMemoryPage(List<LearnedMemory> Memories, string? NextCursor = null);
