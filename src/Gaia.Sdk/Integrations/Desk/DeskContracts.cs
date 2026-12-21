using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Integrations.Desk;

/// <summary>Owner-private work returned from Integrations. Text must be presented as inert content.</summary>
public sealed record DeskOverview(DeskItem[] Items, DeskEntry[] Contacts);

public sealed record DeskSearch(DeskEntry[] Entries, bool Partial);

/// <summary>Current provider status of the saved copy. No provider content is returned.</summary>
public sealed record DeskDraftCheck(string Status);

public sealed record DeskEntry(
    string Id,
    string Title,
    string Detail,
    string? Email = null,
    string? Version = null,
    string? Kind = null,
    string? Phone = null,
    string? Alias = null,
    string? FollowUpEmail = null)
{
    public string[]? OtherEmails { get; init; }

    public string? Relationship { get; init; }

    public string? ImportantDate { get; init; }

    public string? MailState { get; init; }

    public bool? CanReply { get; init; }
}

public sealed record DeskRecipientSource(
    string Provider, string Id, string Version, string Email, string? ProviderAccountId = null)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnrecognizedFields { get; init; }
}

public sealed record DeskInput(string Kind, string Provider, string Title)
{
    public string? ProviderAccountId { get; init; }

    public string? Body { get; init; }

    public string? Email { get; init; }

    public string[]? OtherEmails { get; init; }

    public string? Relationship { get; init; }

    public string? ImportantDate { get; init; }

    public string? Alias { get; init; }

    public string? Phone { get; init; }

    public string[]? To { get; init; }

    public DeskRecipientSource[]? RecipientSources { get; init; }

    public string[]? Cc { get; init; }

    public string[]? Bcc { get; init; }

    public string? ResourceId { get; init; }

    public string? Version { get; init; }

    public string? DestinationId { get; init; }

    public string? Format { get; init; }

    public string? Action { get; init; }

    public string[]? Ids { get; init; }

    public string? AttachmentId { get; init; }

    public string? SourceDocumentId { get; init; }

    public string? ReplySubject { get; init; }

    public string? ReplyBody { get; init; }

    public string? Id { get; init; }

    public int? Revision { get; init; }

    // A future field can affect an external dispatch. Never approve a preview we cannot render.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnrecognizedFields { get; init; }

    public bool HasUnrecognizedFields() => UnrecognizedFields is { Count: > 0 }
        || RecipientSources?.Any(source => source == null || source.UnrecognizedFields is { Count: > 0 }) == true;
}

public sealed record DeskItem(
    string Id,
    int Revision,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DeskInput Input,
    string[] Details,
    string Digest,
    string? Result = null);

public sealed record DeskDownload(string FileName, byte[] Bytes);
