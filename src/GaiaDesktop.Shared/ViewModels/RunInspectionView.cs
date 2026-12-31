using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gaia.Sdk.Runs;

namespace GaiaDesktop.Shared.ViewModels;

public sealed record InspectionFact(string Label, string Value);

public sealed record InspectionRow(string Title, string Subtitle, string Detail, string? RunId = null)
{
    public bool CanInspect => !string.IsNullOrEmpty(RunId);

    public string InspectLabel { get; init; } = "Inspect subagent";
}

public sealed record InspectionTiming(string Title, string Subtitle, string Detail, double Leading, double Length)
{
    public double Remaining => Math.Max(0, 1 - Leading - Length);
}

/// <summary>Presentation of one saved snapshot. Never infer execution durations from adjacent records.</summary>
public sealed partial class RunInspectionView
{
    public RunInspectionView(RunInspection source)
    {
        Source = source;
        var usage = source.Usage;
        Status = Join(Label(source.Status), Label(source.StatusDetail), Label(source.Origin));
        Model = source.Model ?? "Model unavailable";
        Duration = Elapsed(source.CreatedAt, source.CompletedAt);
        Tokens = TokenPair(usage);
        Usage = Accounting(usage);
        Versions = DescribeVersions(source.Versions);
        Events = source.Timeline.Select(Describe).ToList();
        Preview = Events.Count > 8 ? [.. Events.Take(7), Events[^1]] : Events;
        Timing = Waterfall(source);
        Context = DescribeContext(source);
        Tree = Nodes(source);
        TreeUsage = source.Tree == null ? [] : Accounting(source.Tree.Usage);
        Team = source.Team is { } team ? new(source, team) : null;
        Warning = Warnings(source);

        if (source.AdmissionTraceId is { Length: 32 } trace && trace.All(char.IsAsciiHexDigit))
        {
            TraceId = trace;
            Loki = "{service_name=~\".+\"} | gaia_run_id = " + JsonSerializer.Serialize(source.RunId);
        }
    }

    public RunInspection Source { get; }
    public string Status { get; }
    public string Model { get; }
    public string Duration { get; }
    public string Tokens { get; }
    public string Warning { get; }
    public string? TraceId { get; }
    public string? Loki { get; }
    public bool CanRate => Source.FeedbackEnabled && Source.Status is "completed" or "failed" or "cancelled";
    public IReadOnlyList<InspectionFact> Usage { get; }
    public IReadOnlyList<InspectionFact> Versions { get; }
    public bool HasVersions => Versions.Count > 0;
    public IReadOnlyList<InspectionFact> Context { get; }
    public IReadOnlyList<InspectionFact> TreeUsage { get; }
    public TeamInspectionView? Team { get; }
    public IReadOnlyList<InspectionRow> Tree { get; }
    public IReadOnlyList<InspectionRow> Events { get; }
    public IReadOnlyList<InspectionRow> Preview { get; }
    public IReadOnlyList<InspectionTiming> Timing { get; }
    public bool LongHistory => Preview.Count < Events.Count;
    public bool HasTimeline => Events.Count > 0;
    public bool HasTree => Tree.Count > 1 || Source.Tree?.Partial == true;
    public bool HasTiming => Timing.Count > 0;

    private static string Warnings(RunInspection source)
    {
        var warnings = source.Gaps.Select(gap => gap switch
        {
            "snapshot_unavailable" => "Input snapshot unavailable.",
            "events_unavailable" => "Event history unavailable.",
            "records_limited" => "Only recent records are shown. Totals may be partial.",
            _ => "Some records are unavailable.",
        }).ToList();

        if (source.Diagnostics?.Truncated == true)
            warnings.Add("Some operations were omitted.");

        if (source.Tree?.Partial == true)
            warnings.Add("The execution tree is incomplete.");

        if (source.Usage.MissingTokenReports > 0)
            warnings.Add("Some token counts are missing. Totals are partial.");

        if (source.Diagnostics?.Warnings != null)
            warnings.AddRange(source.Diagnostics.Warnings.Select(Label));

        return string.Join(" ", warnings.Distinct());
    }

    private static List<InspectionFact> DescribeContext(RunInspection source)
    {
        var context = source.Context;
        List<InspectionFact> result =
        [
            new("Started", source.CreatedAt.LocalDateTime.ToString("G", CultureInfo.CurrentCulture)),
            new("Finished", source.CompletedAt?.LocalDateTime.ToString("G", CultureInfo.CurrentCulture) ?? "—"),
            new("Scope", context.Scope == null ? "—" : Label(context.Scope)),
            new("History messages", Count(context.HistoryMessages)),
            new("Available tools", Count(context.AvailableTools)),
            new("Memory claims", Count(context.MemoryClaims)),
            new("Compactions", Count(context.Compactions)),
            new("Skipped counts", Count(context.ContextCountingSkips)),
        ];

        if (source.Diagnostics?.Context is { } details)
        {
            foreach (var (name, value) in details)
                result.Add(new(Label(name), value.ToString("#,0.##", CultureInfo.CurrentCulture)));
        }

        if (source.CompletedAt is { } completed && source.Gaps.Count == 0 && ApprovalWait(source) is { } wait)
        {
            result.Add(new("Approval wait", Interval(wait.TotalMilliseconds)));
            result.Add(new("Other time", Interval((completed - source.CreatedAt - wait).TotalMilliseconds)));
        }

        return result;
    }

    private static TimeSpan? ApprovalWait(RunInspection source)
    {
        var intervals = source.Timeline.Where(e => e.Kind == "approval").OrderBy(e => e.At).ToList();
        if (intervals.Count == 0)
            return null;

        var cursor = source.CreatedAt;
        var wait = TimeSpan.Zero;
        foreach (var item in intervals)
        {
            if (item.DecidedAt is not { } end || item.At < source.CreatedAt || end > source.CompletedAt || item.At > end)
                return null;

            var start = item.At > cursor ? item.At : cursor;
            if (end > start)
            {
                wait += end - start;
                cursor = end;
            }
        }

        return wait;
    }

    private static List<InspectionFact> DescribeVersions(RunInspectionVersions? versions)
    {
        if (versions == null)
            return [];

        var facts = new List<InspectionFact>();
        void Add(string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                facts.Add(new(name, value));
        }

        Add("Release", versions.Release);
        Add("Agent", versions.Agent);
        Add("Instructions", versions.Instructions);
        Add("Tools", versions.Tools);
        Add("Settings", versions.Settings);
        return facts;
    }

    internal static List<InspectionFact> Accounting(RunInspectionUsage usage) =>
    [
        new("Reservations", Count(usage.Reservations)),
        new("Input tokens", Count(usage.InputTokens)),
        new("Output tokens", Count(usage.OutputTokens)),
        new("Cached input", Count(usage.CachedInputTokens)),
        new("Reasoning output", Count(usage.ReasoningOutputTokens)),
        new("Partial or missing reports", Count(usage.MissingTokenReports)),
        new("Reported cost", Count(usage.ReportedCostMicroUnits)),
        new("Additional estimate", Count(usage.EstimatedCostMicroUnits)),
        new("Unpriced reservations", Count(usage.Unpriced)),
    ];

    private static List<InspectionRow> Nodes(RunInspection source)
    {
        if (source.Tree?.Nodes is not { } nodes)
            return [];

        var byParent = nodes.ToLookup(x => x.ParentRunId);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<InspectionRow>();

        void Append(RunInspectionNode node, string number)
        {
            if (!seen.Add(node.RunId))
                return;

            var current = source.RunId == node.RunId;
            rows.Add(DescribeNode(node, number, current));

            var index = 0;
            foreach (var child in byParent[node.RunId])
            {
                index++;
                Append(child, current ? $"{index}" : $"{number}.{index}");
            }
        }

        var root = nodes.FirstOrDefault(x => x.RunId == source.RunId);
        if (root != null)
            Append(root, "");

        // Retain orphans even when the server had to truncate the tree.
        foreach (var node in nodes)
            Append(node, "…");

        return rows;
    }

    private static InspectionRow DescribeNode(RunInspectionNode node, string number, bool current)
    {
        var role = current ? "This run" : $"Subagent {number}";
        var cost = node.Usage.ReportedCostMicroUnits;
        var estimate = node.Usage.EstimatedCostMicroUnits;
        return new(Join(role, node.Model), Join(Label(node.Status), Elapsed(node.CreatedAt, node.CompletedAt)),
            Join(TokenPair(node.Usage), cost != null ? $"{Count(cost)} reported micro-units" : null,
                estimate != null ? $"{Count(estimate)} estimated micro-units" : null),
            current ? null : node.RunId);
    }

    private static List<InspectionTiming> Waterfall(RunInspection run)
    {
        var operations = run.Diagnostics?.Operations?.OrderBy(o => o.At).ToArray();
        if (operations is not { Length: > 0 })
            return [];

        var start = operations[0].At < run.CreatedAt ? operations[0].At : run.CreatedAt;
        double Offset(RunOperation op) => (op.At - start).TotalMilliseconds;
        var total = Math.Max(1, Math.Max(((run.CompletedAt ?? start) - start).TotalMilliseconds,
            operations.Max(op => Offset(op) + Math.Max(0, op.DurationMs ?? 0))));

        return operations.Select(op => new InspectionTiming(Join(Label(op.Kind), op.Name),
            Join("+" + Interval(Offset(op)), Interval(op.DurationMs), Label(op.Status)),
            Join(op.Provider, op.Model, op.HttpStatus != null ? $"HTTP {op.HttpStatus}" : null, Label(op.Reason),
                op.WaitMs != null ? $"Wait {Interval(op.WaitMs)}" : null,
                op.Retries != null ? $"Retries {Count(op.Retries)}" : null,
                op.InputTokens != null || op.OutputTokens != null
                ? $"{Count(op.InputTokens)} in / {Count(op.OutputTokens)} out" : null),
            Offset(op) / total, Math.Max(0, op.DurationMs ?? 0) / total)).ToList();
    }

    private static InspectionRow Describe(RunInspectionEvent item)
    {
        var title = item.Kind switch
        {
            "tool" => item.Name ?? "Tool",
            "state" => Label(item.State),
            "reservation" => "Model reservation",
            _ => Label(item.Kind),
        };

        var details = item.Kind switch
        {
            "approval" when item.DecidedAt != null => "Waited " + Elapsed(item.At, item.DecidedAt),
            "subagent" when item.CompletedAt != null => Elapsed(item.At, item.CompletedAt),
            "reservation" => Join(item.Usage == null ? "Usage unavailable" : TokenPair(item.Usage),
                item.ReservedCostMicroUnits is { } held ? $"{held:N0} micro-units held" : null),
            _ => "",
        };

        return new(title, Join(item.At.LocalDateTime.ToString("T", CultureInfo.CurrentCulture), Label(item.Status)),
            details, item.Kind == "subagent" ? item.RunId : null);
    }

    internal static string TokenPair(RunInspectionUsage usage) => $"{Count(usage.InputTokens)} in / {Count(usage.OutputTokens)} out";

    internal static string Count(long? value) => value?.ToString("N0", CultureInfo.CurrentCulture) ?? "—";

    internal static string Elapsed(DateTimeOffset start, DateTimeOffset? end) => Interval((end - start)?.TotalMilliseconds);

    internal static string Interval(double? ms) => ms switch
    {
        null or < 0 => "—",
        < 1 and > 0 => "<1 ms",
        < 1000 => $"{ms:0} ms",
        < 60000 => $"{ms / 1000:0.##} s",
        _ => $"{Math.Floor(ms.Value / 60000)} min {Math.Floor(ms.Value % 60000 / 1000)} s",
    };

    internal static string Join(params string?[] values) => string.Join(" · ", values.Where(v => !string.IsNullOrWhiteSpace(v)));

    [GeneratedRegex("([a-z0-9])([A-Z])", RegexOptions.CultureInvariant)]
    private static partial Regex WordBreak();

    internal static string Label(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return string.Empty;

        var words = WordBreak().Replace(token, "$1 $2").Replace('_', ' ').Replace('-', ' ').ToLowerInvariant();
        return char.ToUpperInvariant(words[0]) + words[1..];
    }
}
