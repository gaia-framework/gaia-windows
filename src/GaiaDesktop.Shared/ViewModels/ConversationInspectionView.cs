using System.Globalization;
using Gaia.Sdk.Runs;
using static GaiaDesktop.Shared.ViewModels.RunInspectionView;

namespace GaiaDesktop.Shared.ViewModels;

public sealed record ConversationTurnRow(string RunId, string Timestamp, string Status, string Model,
    string Usage, string Cost, string Context, string Activity, bool Failed)
{
    public string? Team { get; init; }

    public string AccessibleName => Join($"Inspect run. {Timestamp}. {Status}. {Model}. {Usage}. {Cost}. {Context}. {Activity}", Team);
}

/// <summary>A single page of root turns. All totals come from the server and already include owned children.</summary>
public sealed class ConversationInspectionView
{
    public ConversationInspectionView(ConversationInspection source, int page)
    {
        Page = $"Page {page:N0}";
        NextBefore = source.NextBefore;
        Turns = source.Turns.Select(DescribeTurn).ToArray();
        var total = source.Usage;
        Tokens = $"Tokens · {TokenPair(total)}";
        Costs = DescribeCosts(total);
        Summary = Turns.Count switch
        {
            0 => "No recorded turns",
            1 => "1 turn on this page",
            _ => $"{Turns.Count:N0} turns on this page",
        };
        Details = $"{Reservations(total.Reservations)} · " +
            (source.ModelSwitches == 1 ? "1 model switch" : $"{source.ModelSwitches:N0} model switches");
        Activity = DescribeActivity(source.ToolCalls, source.ChildRuns);
        Warning = DescribeWarning(source);
        Usage = Accounting(total);
        ChildUsage = source.ChildRuns > 0 ? Accounting(source.ChildUsage) : [];
        Models = source.Models.Select(model => new InspectionRow(model.Model ?? "Model unavailable",
            $"{Reservations(model.Usage.Reservations)} · {TokenPair(model.Usage)}", DescribeCosts(model.Usage))).ToArray();
    }

    public string Page { get; }
    public string? NextBefore { get; }
    public string Summary { get; }
    public string Tokens { get; }
    public string Costs { get; }
    public string Activity { get; }
    public string Details { get; }
    public string Warning { get; }
    public IReadOnlyList<ConversationTurnRow> Turns { get; }
    public IReadOnlyList<InspectionFact> Usage { get; }
    public IReadOnlyList<InspectionFact> ChildUsage { get; }
    public IReadOnlyList<InspectionRow> Models { get; }
    public bool HasTurns => Turns.Count > 0;
    public bool HasChildren => ChildUsage.Count > 0;
    public bool HasModels => Models.Count > 0;

    private static ConversationTurnRow DescribeTurn(ConversationInspectionTurn turn)
    {
        var status = Label(turn.Status);
        if (turn.CompletedAt != null)
            status += $" · {Elapsed(turn.CreatedAt, turn.CompletedAt)}";

        var context = Join(
            turn.InputContextTokens == null ? null : Quantity(turn.InputContextTokens, "context token"),
            turn.HistoryMessages == null ? null : $"{Quantity(turn.HistoryMessages, "message")} in history");
        var activity = Join(Quantity(turn.Usage.Reservations, "reservation"), DescribeActivity(turn.ToolCalls, turn.ChildRuns));

        return new(turn.RunId, turn.CreatedAt.LocalDateTime.ToString("G", CultureInfo.CurrentCulture),
            status, turn.Model ?? "Model unavailable", $"Tokens · {TokenPair(turn.Usage)}", DescribeCosts(turn.Usage),
            context, activity, turn.Status == "failed")
        {
            Team = turn.Team is { } team ? "Agent team · " + TeamInspectionView.Describe(team) : null,
        };
    }

    private static string DescribeActivity(int calls, int children) =>
        $"{Quantity(calls, "tool request")} · {Quantity(children, "child run")}";

    private static string Reservations(int? reservations) => Quantity(reservations, "model reservation");

    private static string Quantity(long? count, string unit) => count == 1 ? $"1 {unit}" : $"{Count(count)} {unit}s";

    private static string DescribeCosts(RunInspectionUsage usage)
    {
        if (usage.ReportedCostMicroUnits == null && usage.EstimatedCostMicroUnits == null)
            return "Cost unavailable";

        return $"{Count(usage.ReportedCostMicroUnits)} reported · {Count(usage.EstimatedCostMicroUnits)} estimated";
    }

    private static string DescribeWarning(ConversationInspection source)
    {
        List<string> notices = [];
        if (source.Partial)
            notices.Add("Some run records are missing. Totals may be partial.");

        if (source.Usage.MissingTokenReports > 0)
            notices.Add("Some token counts are missing.");

        if (source.Usage.Unpriced > 0)
            notices.Add("Some requests have no price.");

        return string.Join(" ", notices);
    }
}
