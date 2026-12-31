using System.Globalization;
using Gaia.Sdk.Runs;
using GaiaDesktop.Shared.ViewModels.Subagents;
using static GaiaDesktop.Shared.ViewModels.RunInspectionView;

namespace GaiaDesktop.Shared.ViewModels;

public sealed record InspectionAssignment(string Title, string State, string Prerequisites, string Usage,
    IReadOnlyList<InspectionRow> Attempts, IReadOnlyList<InspectionRow> Reviews, bool Incomplete)
{
    public string AccessibleName => Join(Title, State, Prerequisites);

    public bool HasReviews => Reviews.Count > 0;

    public string Summary => Attempts.Count switch
    {
        _ when Incomplete => "Conflicting attempt records omitted.",
        0 => "No recorded attempts",
        1 => "",
        _ => Join("Task total", Usage),
    };
}

/// <summary>Metadata for a single plan. Only the execution tree supplies combined usage and child links.</summary>
public sealed class TeamInspectionView
{
    private sealed record Work(TeamInspectionAssignment Task, TeamInspectionAttempt Attempt, RunInspectionNode? Node)
    {
        public string Label => $"{Task.Key} · Attempt {Attempt.Attempt:N0}";

        public string? Worker => Attempt.Worker is > 0 ? $"Worker {Count(Attempt.Worker)}" : null;

        public string AssignedTo => Join(Worker, Attempt.Role);
    }

    public TeamInspectionView(RunInspection run, TeamInspection team)
    {
        Duration = Interval((team.FinishedAt - team.StartedAt)?.TotalMilliseconds);
        Peak = Count(team.PeakConcurrentAttempts);

        var nodes = (run.Tree?.Nodes ?? []).GroupBy(node => node.RunId)
            .Where(group => group.Count() == 1).Select(group => group.Single())
            .Where(node => node.RunId != run.RunId && node.ParentRunId == run.RunId)
            .ToDictionary(node => node.RunId);
        // Neither the child ID nor the (task, attempt) pair may refer to more than one assignment.
        var all = team.Assignments.SelectMany(task => task.Attempts, (task, attempt) => (task.Key, Attempt: attempt)).ToArray();
        var byId = all.ToLookup(row => row.Attempt.ChildRunId);
        var byNumber = all.ToLookup(row => (row.Key, row.Attempt.Attempt));
        var work = new List<Work>();
        var assignments = new List<InspectionAssignment>();
        foreach (var task in team.Assignments)
        {
            var attempts = task.Attempts
                .Where(attempt => !string.IsNullOrWhiteSpace(attempt.ChildRunId) && attempt.Attempt > 0 &&
                    byId[attempt.ChildRunId].Count() == 1 && byNumber[(task.Key, attempt.Attempt)].Count() == 1)
                .Select(attempt => new Work(task, attempt, nodes.GetValueOrDefault(attempt.ChildRunId))).ToArray();
            work.AddRange(attempts);
            var dependencies = Join(task.DependsOn.Count == 0 ? "No prerequisites" : "Depends on " + string.Join(", ", task.DependsOn),
                task.DependsOn.Count > 0 || task.DependencyWaitMs != null ? $"Wait {Interval(task.DependencyWaitMs)}" : null);
            var incomplete = attempts.Length != task.Attempts.Count;
            assignments.Add(new(Join(task.Key, task.Role), Join(TeamLabels.State(task.State), incomplete ? null : AttemptCount(attempts.Length)),
                dependencies, UsageSummary(attempts), attempts.Select(DescribeAttempt).ToArray(),
                (task.Reviews ?? []).Select(DescribeReview).ToArray(), incomplete));
        }

        Assignments = assignments;
        Summary = Describe(team, work.Count != all.Length);
        Timeline = WorkerTimeline(team, work);
        Usage = run.Tree == null ? [] : Accounting(run.Tree.Usage);
        Totals = run.Tree == null ? "" : UsageSummary([run.Tree.Usage], includeCoverage: false);
        Workers = WorkerUsage(run, work);
        Warning = Coverage(run, team, work, work.Count != all.Length);
        Allowances = team.Allowances.Select(DescribeAllowance).ToArray();
        var messages = team.Messages.Select(message => MessageStatus(message, team.Status)).ToArray();
        Messages = MessageHistory(messages, work);
        MessageSummary = DescribeMessages(messages);
    }

    public string Summary { get; }
    public string Duration { get; }
    public string Peak { get; }
    public string Warning { get; }
    public string Totals { get; }
    public string MessageSummary { get; }
    public IReadOnlyList<InspectionAssignment> Assignments { get; }
    public IReadOnlyList<InspectionTiming> Timeline { get; }
    public IReadOnlyList<InspectionFact> Usage { get; }
    public IReadOnlyList<InspectionRow> Workers { get; }
    public IReadOnlyList<InspectionRow> Allowances { get; }
    public IReadOnlyList<InspectionRow> Messages { get; }
    public bool HasTimeline => Timeline.Count > 0;
    public bool HasAllowances => Allowances.Count > 0;
    public bool HasMessages => Messages.Count > 0;

    internal static string Describe(TeamTurnSummary team, bool conflictingAttempts = false) => Join(TeamLabels.State(team.Status),
        $"{Count(team.Accepted)} of {Count(team.Tasks)} accepted", conflictingAttempts ? null : AttemptCount(team.Attempts));

    private static string AttemptCount(int count) => count == 1 ? "1 attempt" : $"{Count(count)} attempts";

    private static string Time(DateTimeOffset? at) =>
        at?.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.CurrentCulture) ?? "—";

    private static string Coverage(RunInspection run, TeamInspection team, List<Work> work, bool conflictingAttempts)
    {
        var usage = run.Tree?.Usage;
        var incomplete = team.Partial || run.Tree?.Partial == true || team.Assignments.Count != team.Tasks || work.Count != team.Attempts ||
            work.Any(row => row.Node == null) || conflictingAttempts;
        return Join(team.Status is "active" or "sealed" ? "Usage can change while work is in progress." : null,
            incomplete ? "Partial team records. Only retained usage is shown." : null,
            usage == null ? "Combined usage unavailable." : null,
            usage?.MissingTokenReports > 0 ? "Some token reports are incomplete." : null,
            usage?.Unpriced > 0 ? "Some requests have no price." : null);
    }

    private static InspectionRow DescribeReview(TeamInspectionReview review) =>
        new(TeamLabels.Activity(review.Decision),
            Join(TeamLabels.Actor(review.Actor), review.Attempt is > 0 ? $"Attempt {Count(review.Attempt)}" : "Task review"),
            Time(review.DecidedAt));

    private static InspectionRow DescribeAttempt(Work work)
    {
        var attempt = work.Attempt;
        var recorded = work.Task.Reviews?.Any(review => review.Attempt == attempt.Attempt && review.Decision == attempt.Decision) == true;
        string? decision;
        if (recorded || attempt.Decision == null)
            decision = null;
        else
            decision = Join(TeamLabels.Activity(attempt.Decision), attempt.DecidedAt == null ? null : Time(attempt.DecidedAt));
        var elapsed = Interval((attempt.CompletedAt - attempt.AdmittedAt)?.TotalMilliseconds);
        var waits = Join($"Approval wait {Interval(attempt.ApprovalWaitMs)}",
            attempt.PendingApproval == true ? "Approval pending" : null,
            $"First review wait {Interval(attempt.ReviewWaitMs)}");
        return new(Join($"Attempt {Count(attempt.Attempt)}", attempt.RevisionRequested ? "Revision" : null,
                TeamLabels.State(attempt.Status)),
            Join(work.Node?.Model ?? "Model unavailable", elapsed),
            string.Join("\n", new[]
            {
                work.AssignedTo,
                UsageSummary([work]),
                $"Admitted {Time(attempt.AdmittedAt)}",
                $"Finished {Time(attempt.CompletedAt)}",
                waits,
                decision ?? "",
            }.Where(line => line.Length > 0)), work.Node?.RunId)
        {
            InspectLabel = Join("Inspect child run", work.Label, work.AssignedTo),
        };
    }

    private static InspectionRow DescribeAllowance(TeamInspectionAllowance allowance)
    {
        var resource = allowance.Resource switch
        {
            "costMicroUnits" => "Cost (micro-units)",
            "admissions" => "Worker admissions",
            _ => Label(allowance.Resource),
        };
        return new(resource, $"{Count(allowance.Used)} of {Count(allowance.Limit)} used",
            $"{Count(allowance.Remaining)} remaining");
    }

    private static List<InspectionRow> WorkerUsage(RunInspection run, List<Work> work)
    {
        var lead = run.Tree?.Nodes.FirstOrDefault(node => node.RunId == run.RunId);
        List<InspectionRow> rows = [new("Lead", lead?.Model ?? run.Model ?? "Model unavailable",
            UsageSummary([lead?.Usage ?? run.Usage]))];
        // The current task role can change after a blocker. Without an ordinal, keep the usage under
        // its task instead of treating the current role as evidence of who did the work.
        foreach (var group in work.GroupBy(item => item.Worker ?? $"Task {item.Task.Key}"))
        {
            var roles = group.Select(item => item.Attempt.Role).Where(role => !string.IsNullOrWhiteSpace(role)).Distinct();
            rows.Add(new(Join(group.Key, string.Join(", ", roles)), AttemptCount(group.Count()), UsageSummary(group)));
        }

        var revisions = work.Where(item => item.Attempt.RevisionRequested).ToList();
        if (revisions.Count > 0)
            rows.Add(new("Requested revisions", Join(AttemptCount(revisions.Count), "Included above"), UsageSummary(revisions)));

        return rows;
    }

    private static string UsageSummary(IEnumerable<Work> work) =>
        UsageSummary(work.Select(row => row.Node?.Usage).ToArray());

    // As in the server's usage summary, sum only known values for each field. Estimates cover different
    // requests than reported costs. Preserve a reported zero and flag any missing coverage.
    private static string UsageSummary(RunInspectionUsage?[] usages, bool includeCoverage = true)
    {
        var records = usages.OfType<RunInspectionUsage>().ToArray();
        if (records.Length == 0)
            return "Usage unavailable";

        string Total(Func<RunInspectionUsage, long?> read)
        {
            var values = records.Select(read).OfType<long>().ToArray();
            return values.Length == 0 ? "—" : values.Sum(value => (decimal)value).ToString("N0", CultureInfo.CurrentCulture);
        }

        var tokens = $"{Total(u => u.InputTokens)} in / {Total(u => u.OutputTokens)} out";
        var cost = Join($"{Total(u => u.ReportedCostMicroUnits)} reported", $"{Total(u => u.EstimatedCostMicroUnits)} estimated");
        if (!includeCoverage)
            return Join(tokens, cost);

        return Join(tokens, cost, records.Length != usages.Length ? "Partial records" : null,
            records.Any(u => u.MissingTokenReports > 0) ? "Missing token reports" : null,
            records.Any(u => u.Unpriced > 0) ? "Unpriced requests" : null);
    }

    private static List<InspectionTiming> WorkerTimeline(TeamInspection team, List<Work> work)
    {
        var start = work.Select(item => item.Attempt.AdmittedAt).Append(team.StartedAt).Min();
        var end = work.Select(item => item.Attempt.CompletedAt).Append(team.FinishedAt).Max();
        var span = Math.Max(1, (end - start)?.TotalMilliseconds ?? 0);
        var timeline = new List<InspectionTiming>();
        foreach (var item in work.OrderBy(row => row.Attempt.AdmittedAt ?? DateTimeOffset.MaxValue))
        {
            var attempt = item.Attempt;
            var offset = (attempt.AdmittedAt - start)?.TotalMilliseconds;
            var duration = (attempt.CompletedAt - attempt.AdmittedAt)?.TotalMilliseconds;
            var subtitle = Join(offset >= 0 ? "+" + Interval(offset) : "—", Interval(duration), TeamLabels.State(attempt.Status));
            timeline.Add(new(item.Label, subtitle, item.AssignedTo,
                Math.Max(0, offset ?? 0) / span, Math.Max(0, duration ?? 0) / span));
        }

        return timeline;
    }

    private static TeamInspectionMessage MessageStatus(TeamInspectionMessage message, string status)
    {
        if (message.RetrievedAt.HasValue) return message with { Status = "retrieved" };
        if (message.Status == "pending" && TeamLabels.IsClosed(status)) return message with { Status = "unretrieved" };
        return message;
    }

    private static string DescribeMessages(TeamInspectionMessage[] messages)
    {
        var retrieved = messages.Count(message => message.Status == "retrieved");
        var pending = messages.Count(message => message.Status == "pending");
        var unretrieved = messages.Count(message => message.Status == "unretrieved");
        var unknown = messages.Length - retrieved - pending - unretrieved;
        return Join($"{Count(messages.Length)} queued", $"{Count(retrieved)} retrieved",
            pending > 0 ? $"{Count(pending)} pending" : null,
            unretrieved > 0 ? $"{Count(unretrieved)} unretrieved" : null,
            unknown > 0 ? $"{Count(unknown)} unknown" : null);
    }

    private static InspectionRow[] MessageHistory(TeamInspectionMessage[] messages, List<Work> work)
    {
        var labels = work.ToLookup(item => item.Attempt.ChildRunId, item => item.Label);
        string Participant(string id) => labels[id].FirstOrDefault() ?? "Unknown attempt";
        return messages.OrderBy(message => message.QueuedAt).Select(message =>
        {
            var status = message.Status switch
            {
                "retrieved" => Join("Retrieved", Time(message.RetrievedAt), Elapsed(message.QueuedAt, message.RetrievedAt)),
                "pending" => "Pending retrieval",
                "unretrieved" => "Assignment ended without retrieval",
                _ => "Retrieval unknown",
            };
            return new InspectionRow($"{Participant(message.SenderRunId)} → {Participant(message.RecipientRunId)}",
                "Queued " + Time(message.QueuedAt), status);
        }).ToArray();
    }
}
