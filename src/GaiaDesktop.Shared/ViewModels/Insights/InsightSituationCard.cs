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
            .OrderBy(link => link.CanConfirm).ToList();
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

public sealed record InsightSituationConnection(InsightSituation Situation, InsightSituationLink Data)
{
    public InsightRelatedItem Link { get; } = new(Data.ItemId, "Open insight", $"Open {Data.Title} for {Situation.Title}");

    public bool CanConfirm => Data.Relationship is "suggested" or "available";

    public bool CanExclude => Data.Relationship is "verified" or "confirmed" or "suggested";

    public bool CanRestore => Data.Relationship == "excluded";

    public string ConfirmLabel => Data.Relationship == "suggested" ? "Confirm link" : "Link";

    public string ExcludeLabel => Data.Relationship == "suggested" ? "Not related" : "Unlink";

    public string Reason => string.Equals(Data.Reason.TrimEnd('.', ' '), Status, StringComparison.OrdinalIgnoreCase)
        ? "" : Data.Reason;

    public string Status => Data.Relationship switch
    {
        "verified" => "Verified",
        "confirmed" => "Linked by you",
        "suggested" => "Possible connection",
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
