using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Code;

public sealed record CodeSchedule(string Id, DateTimeOffset NextAt, int Remaining, int IntervalMinutes)
{
    [JsonIgnore]
    public string Summary => $"Next {NextAt.LocalDateTime:g} · Every {IntervalMinutes:N0} min · {Remaining} remaining";

    public static bool InBounds(double intervalMinutes, double limit)
        => intervalMinutes is >= 60 and <= 10080 && double.IsInteger(intervalMinutes)
            && limit is >= 1 and <= 30 && double.IsInteger(limit);
}

public sealed record CodeRoutineRun(string Id, string State, DateTimeOffset UpdatedAt, string SavedChecks)
{
    [JsonIgnore]
    public string Heading => $"{UpdatedAt.LocalDateTime:G} · {CodeSession.FormatState(State)}";

    [JsonIgnore]
    public string CheckSummary => SavedChecks == "unknown" ? "No saved check result" : $"Saved checks {SavedChecks}";

    [JsonIgnore]
    public string Summary => $"{Heading}\n{CheckSummary}";
}

public sealed record CodeRoutine(string Id, string Name, string TargetId, string? Model, string Kind, string Prompt,
    string Revision, CodeSchedule? Schedule = null, CodeRoutineRun[]? RecentRuns = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RequiresPassing { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? PrerequisiteMet { get; init; }

    [JsonIgnore]
    public bool CanRunNow => RequiresPassing == null || PrerequisiteMet == true;

    internal bool Valid => !string.IsNullOrWhiteSpace(Id) && !string.IsNullOrWhiteSpace(Name)
        && !string.IsNullOrWhiteSpace(TargetId) && !string.IsNullOrWhiteSpace(Revision)
        && Prompt != null && (Kind == "checks" || Kind is "review" or "maintenance" &&
            !string.IsNullOrWhiteSpace(Model) && !string.IsNullOrWhiteSpace(Prompt))
        && (Schedule == null || !string.IsNullOrWhiteSpace(Schedule.Id) && Schedule.NextAt != default &&
            CodeSchedule.InBounds(Schedule.IntervalMinutes, Schedule.Remaining));

    public CodeTarget? Target(CodeCapabilities? access)
        => access?.CanRunRoutines == true && Valid ? access.Targets?.FirstOrDefault(t => t.Id == TargetId) : null;

    public string Describe(CodeCapabilities access)
    {
        var target = Target(access) ?? throw new ArgumentException("Unavailable routine target.", nameof(access));
        string model = Kind switch
        {
            "checks" => "Checks only · No model",
            "maintenance" => $"Maintenance · {Model}",
            _ => $"Review · {Model}"
        };
        var status = CanRunNow ? "Passed" : "Waiting for passing checks";
        var dependency = RequiresPassing == null ? "" :
            $"\nPrerequisite · {RequiresPassing} · {status}";
        return $"{target.Caption}\n{model}{dependency}\n\n{Prompt}" +
            (Schedule == null ? "" : $"\n\n{Schedule.Summary}");
    }
}

public sealed record CodeRoutineList(CodeRoutine[] Routines);

public sealed record CodeCiCheck(string Name, string Status);

public sealed record CodeCiReport(string Sha, string State, CodeCiCheck[] Checks, bool Truncated)
{
    [JsonIgnore]
    public string Summary => $"GitHub checks · {State}" + (Truncated ? " · Partial" : "");
}

public sealed partial class CodeSessionsClient
{
    internal bool Paired { get; init; }

    public Task<CodeRoutine[]> RoutinesAsync(CancellationToken token = default)
        => ReadRoutinesAsync(HttpMethod.Get, "/code/routines", null, token);

    public Task<CodeSession> RunRoutineAsync(CodeRoutine routine, Guid requestId, CancellationToken token = default)
    {
        if (!routine.CanRunNow) throw new InvalidOperationException("Wait for the prerequisite checks to pass.");
        if (!routine.Valid || requestId == Guid.Empty) throw new ArgumentException("Expected an approved routine and request ID.");
        return ReadSessionAsync(HttpMethod.Post, "/code/routines",
            new { routine.Id, routine.Revision, requestId }, null, token);
    }

    public Task<CodeRoutine[]> ScheduleAsync(CodeRoutine routine, Guid requestId, int intervalMinutes, int limit,
        CancellationToken token = default)
    {
        if (Paired) throw new InvalidOperationException("Manage schedules in GAIA Assistant.");
        if (!routine.Valid || requestId == Guid.Empty || routine.Schedule != null ||
            !CodeSchedule.InBounds(intervalMinutes, limit))
            throw new ArgumentException("Expected an unscheduled routine, 60–10,080 minutes and 1–30 runs.");
        return ReadRoutinesAsync(HttpMethod.Post, "/code/schedules",
            new { routine.Id, routine.Revision, requestId, intervalMinutes, limit }, token);
    }

    public Task<CodeRoutine[]> CancelScheduleAsync(CodeRoutine routine, Guid requestId, CancellationToken token = default)
    {
        if (Paired) throw new InvalidOperationException("Manage schedules in GAIA Assistant.");
        if (!routine.Valid || requestId == Guid.Empty || routine.Schedule == null)
            throw new ArgumentException("Expected an active schedule.");
        return ReadRoutinesAsync(HttpMethod.Post, "/code/schedules",
            new { routine.Id, routine.Revision, requestId, cancel = routine.Schedule.Id }, token);
    }

    private async Task<CodeRoutine[]> ReadRoutinesAsync(HttpMethod method, string path, object? body, CancellationToken token)
    {
        var list = await SendScopedAsync<CodeRoutineList>(method, path, body, token);
        if (list.Routines == null || list.Routines.Any(item => item?.Valid != true || !ValidRuns(item.RecentRuns)) ||
            list.Routines.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != list.Routines.Length)
            throw new JsonException("Invalid Code routine list.");
        return list.Routines;
    }

    private static bool ValidRuns(CodeRoutineRun[]? runs) => runs == null || runs.Length <= 5
        && runs.All(run => run != null && ValidId(run.Id) && !string.IsNullOrWhiteSpace(run.State)
            && run.UpdatedAt != default && run.SavedChecks is "passed" or "failed" or "unknown")
        && runs.DistinctBy(run => run.Id).Count() == runs.Length;

    public async Task<CodeCiReport> HostedChecksAsync(CodeSession session, CancellationToken token = default)
    {
        if (session.Github != true || string.IsNullOrWhiteSpace(session.Pushed))
            throw new ArgumentException("Choose a session with a pushed GitHub commit.", nameof(session));
        var report = await SendScopedAsync<CodeCiReport>(HttpMethod.Get, Path(session.Id) + "/ci", null, token);
        if (report.Sha != session.Pushed || report.State is not ("pending" or "passed" or "failed" or "unknown")
            || report.Checks == null || report.Checks.Any(item => string.IsNullOrWhiteSpace(item?.Name)
                || item.Status is not ("pending" or "passed" or "failed" or "skipped" or "unknown")))
            throw new JsonException("Hosted checks don't match the pushed commit. Refresh the session.");
        return report;
    }
}
