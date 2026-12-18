using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed class InsightOutlookCard
{
    public InsightOutlookCard(InsightOutlook data, IReadOnlyList<InsightSituationConnection> links, TimeZoneInfo zone)
    {
        Data = data;
        Status = StatusLabel(data.Status);
        Target = data.TargetAt is { } target ? $"Target · {TimeZoneInfo.ConvertTime(target, zone):g} ({zone.Id})" : "";
        var includesStart = data.Summary.StartsWith("Start by ", StringComparison.OrdinalIgnoreCase) ||
            data.Summary.StartsWith("Estimated latest start ", StringComparison.OrdinalIgnoreCase);
        Start = data.StartBy is { } start && !includesStart
            ? $"Start by {TimeZoneInfo.ConvertTime(start, zone):g} ({zone.Id})" : "";
        ScheduleNote = $"Times in {zone.Id}. No calendar time is reserved.";
        Schedule = data.Milestones.Select(step => new InsightMilestoneWindow(step, zone)).ToList();
        Sources = links.Where(link => link.Data.Relationship is "verified" or "confirmed"
                && data.EvidenceIds.Contains(link.Data.ItemId))
            .Select(link => new InsightRelatedItem(link.Data.ItemId, link.Data.Title, $"Open evidence for {link.Data.Title}"))
            .ToList();
    }

    internal static string StatusLabel(string status) => status switch
    {
        "on_track" => "On track",
        "at_risk" => "At risk",
        "behind" => "Behind schedule",
        _ => "Uncertain"
    };

    public string EvidenceLabel { get; init; } = "Plan and supporting evidence";

    public InsightOutlook Data { get; }

    public string Status { get; }

    public string Start { get; }

    public string Target { get; }

    public string ScheduleNote { get; }

    public IReadOnlyList<InsightMilestoneWindow> Schedule { get; }

    public bool HasSchedule => Schedule.Count > 0;

    public bool HasRisks => Data.Risks.Count > 0;

    public bool HasFacts => Data.Facts.Count > 0;

    public IReadOnlyList<InsightRelatedItem> Sources { get; }

    public bool HasSources => Sources.Count > 0;
}

public sealed record InsightMilestoneWindow(InsightPlannedMilestone Step, TimeZoneInfo Zone)
{
    public string Window
    {
        get
        {
            var duration = Step.Minutes % 60 == 0 ? $"{Step.Minutes / 60:N0} hr" : $"{Step.Minutes:N0} min";
            if (Step.StartAt == null || Step.FinishAt == null)
                return $"No time window available · {duration} estimated";

            var start = TimeZoneInfo.ConvertTime(Step.StartAt.Value, Zone);
            var finish = TimeZoneInfo.ConvertTime(Step.FinishAt.Value, Zone);
            var end = start.Date == finish.Date ? $"{finish:t}" : $"{finish:g}";
            if (start.Offset != finish.Offset || Zone.IsAmbiguousTime(start) || Zone.IsAmbiguousTime(finish))
                return $"{start:g} (UTC{start:zzz}) – {end} (UTC{finish:zzz}) · {duration}";

            return $"{start:g} – {end} · {duration}";
        }
    }
}

public sealed record InsightEvaluationCard(InsightEvaluation Data)
{
    public string Label => $"Feedback over {Data.Days} days";

    public string Current => Data.Rated == 0 ? "No ratings in this period." : $"{Data.Helpful} of {Data.Rated} rated helpful";

    public string Previous => Data.PreviousRated == 0 ? ""
        : $"Previous {Data.Days} days · {Data.PreviousHelpful} of {Data.PreviousRated} rated helpful";

    public string Reports => $"Incorrect {Data.Inaccurate}  ·  Poor timing {Data.Mistimed}  ·  Missed {Data.Missed}  ·  Dismissed {Data.Dismissed}";
}
