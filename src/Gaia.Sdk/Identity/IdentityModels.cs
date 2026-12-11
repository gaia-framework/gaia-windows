using System.Text.Json.Serialization;

namespace Gaia.Sdk.Identity;

[JsonConverter(typeof(JsonStringEnumConverter<IdentityMode>))]
public enum IdentityMode
{
    [JsonStringEnumMemberName("off")] Off,
    [JsonStringEnumMemberName("use")] Use,
    [JsonStringEnumMemberName("learn")] Learn,
}

public sealed record IdentitySettings(
    IdentityMode Mode, bool Available, bool LearningAvailable, int Revision,
    bool? ConversationLearningEnabled = null, bool? HistoryEnabled = null, bool? ReflectionConfigured = null,
    bool Shadow = false, IdentityVoiceRoutes? VoiceRoutes = null, IdentityWorkerState? Worker = null);

public sealed record IdentityWorkerState(string Status, DateTimeOffset? LastSeenAt, long? OldestPendingAgeMs);

public sealed record IdentityVoiceRoute(bool Profile, bool SelfMemoryTools, bool LearnsFromFinalSpeech);

public sealed record IdentityVoiceRoutes(IdentityVoiceRoute Managed, IdentityVoiceRoute Gateway, IdentityVoiceRoute Direct);

public sealed record IdentityJournalEntry(
    string Id,
    string Kind,
    string Content,
    string? ProjectId,
    string ConversationId,
    string MessageId,
    string Evidence,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    int Revision,
    bool Pinned,
    bool Retired,
    string Author,
    string? PreviousContent = null,
    string? CauseEntryId = null);

public sealed record IdentityJournalPage(IReadOnlyList<IdentityJournalEntry> Entries, string? NextCursor = null);

public sealed record IdentityJournalChange(int Revision, string? Content = null, bool? Pinned = null, bool? Retired = null);

public sealed record IdentityReflectionReceipt(int Queued);

public sealed record IdentityJournalImpact(int Entries, int DerivedEntries, int SharedLessons,
    IReadOnlyList<IdentityAffectedTendency>? AffectedTendencies = null, bool AffectedTendenciesTruncated = false);

public sealed record IdentityAffectedTendency(string Id, string Content);

public sealed record IdentityRelatedEntry(string Relation, IdentityJournalEntry Entry);

public sealed record IdentityActionReceipt(string FunctionName, string Status);

public sealed record IdentityJournalDetail(
    IdentityJournalEntry Entry,
    IReadOnlyList<IdentityRelatedEntry> Related,
    IReadOnlyList<IdentityActionReceipt> Actions);
