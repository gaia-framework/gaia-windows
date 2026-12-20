using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Integrations.Desk;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public sealed record DeskField(string Label, string Value);

/// <summary>Only an exact, complete and supported server preview can enable a decision.</summary>
public sealed class DeskReview(DeskItem item)
{
    public DeskItem Item => item;

    public string Title => item.Input.Title;

    public string Description => $"{Operation?.Label ?? "Unknown action"} · {Status} · {item.CreatedAt.LocalDateTime:g}";

    public string Status => item.Status switch
    {
        "pending" => "Awaiting review",
        "dispatching" => "Checking progress",
        "unknown" => "Outcome unknown",
        "failed" => "Failed",
        "completed" => "Completed",
        "cancelled" => "Cancelled",
        _ => "Unsupported status"
    };

    public string Notice => item.Status switch
    {
        "unknown" or "dispatching" => "Check the provider before taking further action. Do not repeat this request.",
        "pending" => $"Review {item.Revision} · Expires {item.ExpiresAt.LocalDateTime:g}",
        _ => $"Review {item.Revision}"
    };

    public DeskOperation? Operation => DeskOperation.Find(item.Input.Kind);

    public string ActionLabel => Operation?.ActionLabel(item.Input) ?? "Update required";

    public bool IsPending => item.Status == "pending";

    public bool CanExport => item is { Status: "completed", Input: { Kind: "document", Provider: "local", Format: null or "text" or "markdown" or "docx" } };

    internal string? DocumentHash
    {
        get
        {
            const string marker = " bytes · SHA-256 ";
            var index = (item.Input.Provider == "local" ? 1 : 0) + (item.Input.RecipientSources is { Length: > 0 } ? 1 : 0);
            var line = item.Details?.ElementAtOrDefault(index);
            if (string.IsNullOrEmpty(line))
                return null;

            var offset = line.LastIndexOf(marker, StringComparison.Ordinal);
            if (offset <= 0)
                return null;

            var hash = line[(offset + marker.Length)..];
            return hash.Length == 64 && hash.All(char.IsAsciiHexDigitLower) ? hash : null;
        }
    }

    public bool IsDraft => item is { Status: "completed", Input.Kind: "draft" }
        && item.Input.UnrecognizedFields is not { Count: > 0 };

    public bool CanDecide(DateTimeOffset now) => IsPending && item.ExpiresAt > now
        && item.Revision > 0 && Guid.TryParseExact(item.Id, "D", out _) && item.Digest is { Length: 64 } && item.Digest.All(char.IsAsciiHexDigitLower);

    public string? ApprovalError(DateTimeOffset now)
    {
        var input = item.Input;

        if (!CanDecide(now))
            return "This review is no longer available. Refresh Desk before continuing.";

        if (input.Kind is "summary" or "compare")
            return "This request should only display a result. Refresh Desk to check its status.";

        if (Operation == null || input.UnrecognizedFields is { Count: > 0 })
            return "This action requires an updated version of GAIA.";

        if (item.Details is not { Length: > 0 } || item.Details.Any(string.IsNullOrWhiteSpace))
            return "The complete preview is missing. Cancel and request a new review.";

        if ((input.Kind == "document" || input.AttachmentId != null) && DocumentHash == null)
            return "Document verification is missing. Request a new review.";

        return DeskValidation.Error(input);
    }

    public bool Matches(DeskItem current)
        => JsonSerializer.Serialize(item, GaiaJson.Options) == JsonSerializer.Serialize(current, GaiaJson.Options);

    public IEnumerable<DeskField> Fields
    {
        get
        {
            var input = item.Input;
            yield return new("Account", input.Provider == "local" ? "Private · GAIA" : input.Provider);
            foreach (var row in ReferenceFields(input))
                yield return row;

            yield return new(Operation?.TitleLabel ?? "Title", input.Title);
            foreach (var row in ContactAndMailFields(input))
                yield return row;

            if (input.Body != null)
                yield return new("Content", input.Body);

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

    private static IEnumerable<DeskField> ReferenceFields(DeskInput input)
    {
        if (input.ProviderAccountId != null)
            yield return new("Account identifier", input.ProviderAccountId);

        if (input.ResourceId != null)
            yield return new("Source", input.ResourceId);

        if (input.Version != null)
            yield return new("Source version", input.Version);

        if (input.DestinationId != null)
            yield return new("Destination", input.DestinationId);

        if (input.Action != null)
            yield return new("Action", DeskOperation.MailAction(input.Action));

        if (input.Format != null)
            yield return new("Format", input.Format);

        foreach (var id in input.Ids ?? [])
            yield return new("Selected item", id);

        if (input.Id != null)
            yield return new("Editing", input.Id);

        if (input.Revision.HasValue)
            yield return new("Previous revision", input.Revision.Value.ToString(System.Globalization.CultureInfo.CurrentCulture));
    }

    private static IEnumerable<DeskField> ContactAndMailFields(DeskInput input)
    {
        if (input.Email != null)
            yield return new("Email", input.Email);

        if (input.Alias != null)
            yield return new("Nickname", input.Alias);

        if (input.Phone != null)
            yield return new("Phone", input.Phone);

        foreach (var address in input.To ?? [])
        {
            var selected = input.RecipientSources?.FirstOrDefault(source => source.Email == address);
            var label = selected?.Provider switch
            {
                "local" => "To · private contact",
                "google" => "To · Google contact",
                "microsoft" => "To · Outlook contact",
                _ => "To"
            };

            yield return new(label, address);
        }

        foreach (var address in input.Cc ?? [])
            yield return new("Cc", address);

        foreach (var address in input.Bcc ?? [])
            yield return new("Bcc · hidden recipient", address);

        if (input.AttachmentId != null)
            yield return new("Attached document", input.AttachmentId);
    }
}
