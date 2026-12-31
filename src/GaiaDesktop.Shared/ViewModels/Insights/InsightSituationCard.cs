using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

/// <summary>Separate evidence and proposals from records that are only available to link.</summary>
public sealed class InsightSituationCard
{
    public InsightSituationCard(InsightSituation data, TimeZoneInfo? planningZone = null)
    {
        Data = data;
        var links = data.Links
            .Where(link => Guid.TryParseExact(link.ItemId, "D", out _))
            .Select(link => new InsightSituationConnection(data, link))
            .ToList();
        Evidence = links.Where(link => link.Data.Relationship is "verified" or "confirmed" or "suggested")
            .OrderBy(link => link.Data.Relationship == "suggested").ToList();
        Options = links.Where(link => link.Data.Relationship is "available" or "excluded")
            .OrderByDescending(link => link.CanRestore).ToList();
        History = data.History.OrderByDescending(entry => entry.At).Select(entry => new InsightHistoryRow(entry)).ToList();
        if (data.Outlook != null)
            Outlook = new(data.Outlook, Evidence, planningZone ?? TimeZoneInfo.Utc);
    }

    public InsightOutlookCard? Outlook { get; }

    public bool HasOutlook => Outlook != null;

    public string LegacyPlan => HasOutlook ? "" : Data.Plan ?? "";

    public InsightSituation Data { get; }

    public string Updated => $"Updated {Data.UpdatedAt.ToLocalTime():g}";

    public IReadOnlyList<InsightSituationConnection> Evidence { get; }

    public IReadOnlyList<InsightSituationConnection> Options { get; }

    public IReadOnlyList<InsightHistoryRow> History { get; }

    public bool HasEvidence => Evidence.Count > 0;

    public bool HasOptions => Options.Count > 0;

    public bool HasHistory => History.Count > 0;

    public string EvidenceLabel => $"Evidence and suggestions ({Evidence.Count})";

    public string OptionsLabel => $"Manage links ({Options.Count})";

    public string HistoryLabel => $"History ({History.Count})";

    public bool Includes(InsightSituationConnection link) =>
        Evidence.Concat(Options).Any(row => ReferenceEquals(row, link));

    public bool Contains(string id) => Evidence.Concat(Options).Any(link => link.Data.ItemId == id);
}

public sealed record InsightHistoryRow(InsightSituationEvent Data)
{
    public string When => $"{Data.At.ToLocalTime():g}";
}

public sealed record InsightRelation(string Value, string Label);

public sealed record InsightSituationConnection(InsightSituation Situation, InsightSituationLink Data)
{
    private const string ConfirmedState = "confirmed";
    private const string SuggestedState = "suggested";
    private const string VerifiedState = "verified";

    public InsightRelatedItem Link { get; } = new(Data.ItemId, "Open insight", $"Open {Data.Title} for {Situation.Title}");

    private static readonly InsightRelation[] Choices =
    [
        new("relatesTo", "Related to this goal"),
        new("dependsOn", "Goal depends on this insight"),
        new("blocks", "Blocks this goal"),
        new("supports", "Supports this goal"),
        new("verifies", "Verifies a result"),
        new("supersedes", "Replaces a result"),
        new("fulfills", "Fulfills a commitment")
    ];

    public IReadOnlyList<InsightRelation> Relations { get; } = Choices;

    public InsightRelation Selection { get; set; } = Choices.FirstOrDefault(option => option.Value == Data.Relation) ?? Choices[0];

    public bool CanChoose => Data.ItemRevision is >= 0 && Data.Relationship is SuggestedState or "available" or VerifiedState or ConfirmedState;

    public bool CanConfirm => CanChoose ||
        (!Data.NeedsReview && Data.ItemRevision == null && Data.Relationship is SuggestedState or "available");

    public string ReviewNotice => Data.NeedsReview ? "Evidence changed. Review the insight before confirming this link again." : "";

    public bool CanExclude => Data.Relationship is VerifiedState or ConfirmedState or SuggestedState;

    public bool CanRestore => Data.Relationship == "excluded";

    public string ConfirmLabel => Data.Relationship switch
    {
        _ when Data.NeedsReview => "Confirm again",
        ConfirmedState or VerifiedState => "Save relationship",
        SuggestedState => "Confirm link",
        _ => "Link"
    };

    public string ExcludeLabel => Data.Relationship == SuggestedState ? "Not related" : "Unlink";

    public string Reason => string.Equals(Data.Reason.TrimEnd('.', ' '), Status, StringComparison.OrdinalIgnoreCase)
        ? "" : Data.Reason;

    public string Status => Data.Relationship switch
    {
        VerifiedState => "Verified",
        ConfirmedState => "Linked by you",
        SuggestedState => "Possible connection",
        "excluded" => "Excluded",
        _ => "Available"
    };

    public bool Allows(string decision) => decision switch
    {
        "confirm" => CanConfirm,
        "exclude" => CanExclude,
        "restore" => CanRestore,
        _ => false
    };
}

public sealed partial class InsightInvestigationBudget : ObservableObject
{
    private readonly int original;

    public InsightInvestigationBudget(int saved)
    {
        original = saved;
        Limit = saved;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    public partial double Limit { get; set; }

    public bool CanSave => Limit is >= 0 and <= 12 && double.IsInteger(Limit) && (int)Limit != original;
}
