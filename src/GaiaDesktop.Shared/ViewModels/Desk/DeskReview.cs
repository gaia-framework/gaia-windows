using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Integrations.Desk;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public sealed record DeskField(string Label, string Value);

/// <summary>Only an exact, complete and supported server preview can enable a decision.</summary>
public sealed class DeskReview(DeskItem item)
{
    private const string CompletedStatus = "completed";
    private const string DraftKind = "draft";
    private const string LocalProvider = "local";
    private const string PendingStatus = "pending";

    public DeskItem Item => item;

    public string Title => item.Input.Title;

    public string Description => $"{Operation?.Label ?? "Unknown action"} · {Status} · {item.CreatedAt.LocalDateTime:g}";

    public string Status => item.Status switch
    {
        PendingStatus => "Awaiting review",
        "dispatching" => "Checking progress",
        "unknown" => "Outcome unknown",
        "failed" => "Failed",
        CompletedStatus => "Completed",
        "cancelled" => "Cancelled",
        _ => "Unsupported status"
    };

    public string Notice => item.Status switch
    {
        "unknown" or "dispatching" => "Check the provider before taking further action. Do not repeat this request.",
        PendingStatus => $"Review {item.Revision} · Expires {item.ExpiresAt.LocalDateTime:g}",
        _ => $"Review {item.Revision}"
    };

    public DeskOperation? Operation => DeskOperation.Find(item.Input.Kind);

    public DeskSection Section => Operation?.Section ?? DeskSection.Mail;

    public bool Saved => item.Status == CompletedStatus && (item.Input.Kind == DraftKind
        || item.Input is { Provider: LocalProvider, Kind: "document" or "contact", ResourceId: null });

    public string ActionLabel => Operation?.ActionLabel(item.Input) ?? "Update required";

    public string Heading => item switch
    {
        { Status: PendingStatus, Input.Kind: "send" } => "Email ready for review",
        { Status: PendingStatus, Input.Kind: DraftKind } => "Review draft",
        _ => Title
    };

    public bool IsPending => item.Status == PendingStatus;

    public bool CanExport => item is { Status: CompletedStatus, Input: { Kind: "document", Provider: LocalProvider, Format: null or "text" or "markdown" or "docx" } };

    internal DeskDocumentEvidence? Document => DeskDocumentEvidence.Read(item);

    public bool IsDraft => item is { Status: CompletedStatus, Input.Kind: DraftKind }
        && !item.Input.HasUnrecognizedFields();

    public bool CanCheckDraft => IsDraft && item.Input.Provider is "google" or "microsoft";

    public bool CanReuseDocument => CanExport && Document != null
        && !string.IsNullOrWhiteSpace(item.Input.Body) && !item.Input.HasUnrecognizedFields();

    public bool CanDecide(DateTimeOffset now) => IsPending && item.ExpiresAt > now
        && item.Revision > 0 && Guid.TryParseExact(item.Id, "D", out _) && item.Digest is { Length: 64 } && item.Digest.All(char.IsAsciiHexDigitLower);

    public string? ApprovalError(DateTimeOffset now)
    {
        var input = item.Input;

        if (!CanDecide(now))
            return "This review is no longer available. Refresh Desk before continuing.";

        if (input.Kind is "summary" or "compare")
            return "This request should only display a result. Refresh Desk to check its status.";

        if (Operation == null || input.HasUnrecognizedFields())
            return "This action requires an updated version of GAIA.";

        if (item.Details is not { Length: > 0 } || item.Details.Any(string.IsNullOrWhiteSpace))
            return "The complete preview is missing. Cancel and request a new review.";

        if ((input.Kind == "document" || input.AttachmentId != null) && Document == null)
            return "Document verification is missing. Request a new review.";

        return DeskValidation.Error(input);
    }

    public bool Matches(DeskItem current)
        => JsonSerializer.Serialize(item, GaiaJson.Options) == JsonSerializer.Serialize(current, GaiaJson.Options);

    internal bool MatchesCopy(DeskInput copy) => CanReuseDocument && copy.Title == Title && copy.Body == item.Input.Body
        && (copy.Format ?? "text") == (item.Input.Format ?? "text");

    public IEnumerable<DeskField> Fields
    {
        get
        {
            var input = item.Input;
            if (input.Kind is not (DraftKind or "send") || input.ProviderAccountId == null)
            {
                yield return new("Account", input.Provider switch
                {
                    LocalProvider => DeskAccount.Private.Label,
                    "google" => "Google",
                    "microsoft" => "Microsoft",
                    _ => input.Provider
                });
            }

            foreach (var row in ContactAndMailFields(input))
                yield return row;

            yield return new(Operation?.TitleLabel ?? "Title", input.Title);

            if (input.Body != null)
                yield return new("Content", input.Body);

            if (input.AttachmentId != null && Document is { } document)
                yield return new("Attachment", $"{document.Name} · {document.Bytes:N0} bytes");

            if (input.ReplySubject != null)
                yield return new("Suggested email subject · private", input.ReplySubject);

            if (input.ReplyBody != null)
                yield return new("Suggested email · prepare separately", input.ReplyBody);

            if (item.Details is { Length: > 0 } details)
            {
                var label = input.Kind switch
                {
                    "summary" => "Message summary",
                    "compare" => "Text comparison",
                    _ => "Review details"
                };

                yield return new(label, string.Join(Environment.NewLine + Environment.NewLine, details));
            }

            if (!string.IsNullOrEmpty(item.Result))
                yield return new("Result", item.Result);
        }
    }

    public IEnumerable<DeskField> References => ReferenceFields(item.Input);

    public bool HasReferences => References.Any();

    private static IEnumerable<DeskField> ReferenceFields(DeskInput input)
    {
        if (input.ProviderAccountId != null)
            yield return new("Account identifier", input.ProviderAccountId);

        if (input.ResourceId != null)
            yield return new("Source", input.ResourceId);

        if (input.SourceDocumentId != null)
            yield return new("Original private document", input.SourceDocumentId);

        if (input.Version != null)
            yield return new("Source version", input.Version);

        foreach (var id in input.Ids ?? [])
            yield return new("Selected item", id);

        if (input.Id != null)
            yield return new("Editing", input.Id);

        if (input.Revision.HasValue)
            yield return new("Previous revision", input.Revision.Value.ToString(System.Globalization.CultureInfo.CurrentCulture));

        if (input.AttachmentId != null)
            yield return new("Attached document", input.AttachmentId);
    }

    private static IEnumerable<DeskField> ContactAndMailFields(DeskInput input)
    {
        if (input.DestinationId != null)
            yield return new("Destination", input.DestinationId);

        if (input.Action != null)
            yield return new("Action", DeskOperation.MailAction(input.Action));

        if (input.Format != null)
            yield return new("Format", input.Format);

        foreach (var field in ContactFields(input))
            yield return field;

        foreach (var field in RecipientFields(input, "To", input.To))
            yield return field;

        foreach (var field in RecipientFields(input, "Cc", input.Cc))
            yield return field;

        foreach (var field in RecipientFields(input, "Bcc · hidden recipient", input.Bcc))
            yield return field;
    }

    private static IEnumerable<DeskField> ContactFields(DeskInput input)
    {
        if (input.Email != null)
            yield return new("Email", input.Email);

        foreach (var email in input.OtherEmails ?? [])
            yield return new("Additional email", email);

        if (input.Relationship != null)
            yield return new("Relationship · private", input.Relationship);

        if (input.ImportantDate != null)
            yield return new("Important date · private", input.ImportantDate);

        foreach (var source in input.RecipientSources ?? [])
        {
            if (source == null)
                continue;

            var account = source.ProviderAccountId == null ? source.Provider : $"{source.Provider} · {source.ProviderAccountId}";
            yield return new(input.Kind == "contact" ? "Linked contact" : "Recipient contact",
                $"{source.Email} · {account} · ID {source.Id} · Version {source.Version}");
        }

        if (input.Alias != null)
            yield return new("Nickname", input.Alias);

        if (input.Phone != null)
            yield return new("Phone", input.Phone);
    }

    private static IEnumerable<DeskField> RecipientFields(DeskInput input, string field, string[]? addresses)
    {
        foreach (var address in addresses ?? [])
        {
            var selected = input.RecipientSources?.FirstOrDefault(source => source?.Email == address);
            var label = selected?.Provider switch
            {
                LocalProvider => $"{field} · private contact",
                "google" => $"{field} · Google contact",
                "microsoft" => $"{field} · Outlook contact",
                _ => field
            };

            yield return new(label, address);
        }
    }
}
