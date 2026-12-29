using System.Globalization;
using System.Text.Json;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed record InsightFilter(string Label, string? Id = null);

public sealed record InsightAction(string Id)
{
    public string Label => Id switch
    {
        "allow_checklist_refresh" => "Review automatic checklist",
        "revoke_checklist_refresh" => "Stop automatic checklist",
        "review_checklist" => "View checklist",
        "delegate_checklist" => "Review a model-assisted draft",
        "allow_report_refresh" => "Review automatic report",
        "revoke_report_refresh" => "Stop automatic report",
        "review_report" => "Read evidence report",
        "create_reminder" => "Review a reminder",
        "create_watcher" => "Review a Watcher",
        "create_workflow_draft" => "Review a workflow draft",
        "investigate" => "Review investigation",
        "draft" => "Prepare a draft",
        _ => "Review " + Id.Replace('_', ' ')
    };

    public (string Description, string? Parameters) ApprovalDetails(string description)
    {
        if (Id is not ("create_reminder" or "create_watcher" or "create_workflow_draft"))
            return (description, null);

        var lf = description.LastIndexOf("\n\n{", StringComparison.Ordinal);
        var crlf = description.LastIndexOf("\r\n\r\n{", StringComparison.Ordinal);
        var boundary = Math.Max(lf, crlf);
        if (boundary < 1 || string.IsNullOrWhiteSpace(description[..boundary]))
            return (description, null);

        // Only separate a complete, recognizable linked plan. Never reserialize approval data.
        var parameters = description[(boundary + (boundary == lf ? 2 : 4))..];
        try
        {
            using var document = JsonDocument.Parse(parameters);
            var key = Id == "create_workflow_draft" ? "procedureMemoryId" : "commitmentMemoryId";
            return document.RootElement.TryGetProperty(key, out var source) && source.ValueKind == JsonValueKind.String
                ? (description[..boundary], parameters) : (description, null);
        }
        catch (JsonException)
        {
            return (description, null);
        }
    }
}

public sealed record InsightActivityRow(InsightActivity Data)
{
    public string Action => Data.Action switch
    {
        "allow_checklist_refresh" or "revoke_checklist_refresh" => "Automatic checklist permission",
        "refresh_checklist" => "Checklist refresh",
        "review_checklist" => "Private checklist",
        "delegate_checklist" => "Model-assisted draft",
        "allow_report_refresh" or "revoke_report_refresh" => "Automatic report permission",
        "refresh_report" => "Evidence report refresh",
        "review_report" => "Private evidence report",
        _ => Data.Action.Replace('_', ' ')
    };

    public string Status => $"{Data.Status.Replace('_', ' ')} · {Data.At.ToLocalTime():g}";

    public bool IsLinkedAutomation => Data.Action is "create_reminder" or "create_watcher" or "create_workflow_draft";

    public bool HasConversation => (IsLinkedAutomation || Data.Action == "delegate_checklist")
        && !string.IsNullOrWhiteSpace(Data.ConversationId);
}

public sealed record InsightCitation(InsightEvidence Data)
{
    public string Source => $"{Data.Label} · {Data.ObservedAt.ToLocalTime():g}";

    public bool CanOpenMessage => !string.IsNullOrWhiteSpace(Data.ConversationId) && !string.IsNullOrWhiteSpace(Data.MessageId);

    public Uri? WebSource => Uri.TryCreate(Data.Url, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(uri.Host) && string.IsNullOrEmpty(uri.UserInfo)
        ? uri : null;

    public bool CanOpenWebsite => WebSource != null;

    public string Website => $"Review link to {WebSource?.IdnHost}";
}

public sealed partial record InsightRow(Insight Data)
{
    public string GroupHeading { get; init; } = "";

    public string Title => Data.Title;

    public string Summary => Data.Summary;

    public string Why => Data.Why;

    public string Investigation => Data.Investigation?.Trim() ?? "";

    public string Status => string.Join(" · ", Labels());

    public string PriorityLabel
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Data.Priority))
                return Humanize(Data.Priority);

            if (Data.Urgent && Active)
                return "Time sensitive";

            return "";
        }
    }

    public bool IsCritical => Data.Priority == "critical";

    public string ContextLabel => string.Join(" · ", ContextLabels());

    public string Checked => $"Checked {Data.VerifiedAt.ToLocalTime():g}";

    public string Provenance => Data.Evidence is [var evidence, ..]
        ? $"{evidence.Label} · {Checked}" : Checked;

    public string Lifetime => Data.SnoozedUntil is { } until
        ? $"Snoozed until {until.ToLocalTime():g}" : $"Expires {Data.ExpiresAt.ToLocalTime():g}";

    public string AccessibleName => $"{GroupHeading} {Status}. {Title}. {Summary}. {Why} {Provenance}".TrimStart();

    public string EvidenceNote => Data switch
    {
        { Kind: "commitment" } => "Your statement is the source. GAIA hasn’t verified whether you completed it.",
        { Classification: "suggestion" } => "This is a suggestion based on the sources below. You decide whether to act.",
        { Classification: "verified" } => "GAIA checked the records below. Other records may have changed.",
        _ => "These sources support the update. GAIA hasn’t verified anything beyond them."
    };

    public bool Active => Data.State == "active";

    public bool CanDelegateMeeting => Data is
        { Kind: "meeting", State: "active", Classification: "verified", ProjectId: null, AssistantId: null } &&
        Data.Evidence.Any(e => e.Source.StartsWith("calendar:", StringComparison.Ordinal));

    public bool Unread => Active && !Data.Read && Data.Delivery?.Acknowledged != true;

    public bool CanUndo => Data.State is "snoozed" or "dismissed" or "resolved";

    public IReadOnlyList<InsightCitation> Citations => Data.Evidence.Select(item => new InsightCitation(item)).ToList();

    public InsightAction? PrimaryAction => Data.Actions.Count > 0 ? new(Data.Actions[0]) : null;

    public bool HasPrimaryAction => Data.Actions.Count > 0;

    public IReadOnlyList<InsightAction> AdditionalActions => Data.Actions.Skip(1).Select(key => new InsightAction(key)).ToList();

    public IReadOnlyList<InsightActivityRow> Activity => Data.Activity.Select(item => new InsightActivityRow(item)).ToList();

    public bool HasActivity => Data.Activity.Count > 0;

    public bool HasRevisions => Data.Revisions.Count > 0;

    public IReadOnlyList<string> Revisions => Data.Revisions.Select(entry =>
        $"Version {entry.Revision} · {Humanize(entry.Reason)} · {entry.At.ToLocalTime():g}").ToList();

    private IEnumerable<string> Labels()
    {
        if (Investigation.Length > 0)
            yield return "Investigated";
        if (Unread)
            yield return "Unread";

        if (PriorityLabel.Length > 0)
            yield return PriorityLabel;

        yield return ContextLabel;
    }

    private IEnumerable<string> ContextLabels()
    {
        if (!Active)
            yield return Humanize(Data.State);

        yield return Humanize(Data.Kind);
        yield return Data.Classification switch
        {
            "verified" => "Verified",
            "supported" => "Supported by evidence",
            _ => "Suggestion"
        };
    }

    private static string Humanize(string text) =>
        CultureInfo.CurrentCulture.TextInfo.ToTitleCase(text.Replace('_', ' '));
}
