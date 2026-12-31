using System.Text.Json;

namespace Gaia.Sdk.Activity;

public sealed record ActivityAdviceExample(string AssignmentId, string Title);

public sealed record ActivityAdvice(string Id, string Title, string Detail, IReadOnlyList<ActivityAdviceExample> Examples,
    string? Check = null);

public sealed record ActivityAdviceResult(int Revision, ActivityAdvice? Advice);

public sealed partial class ActivityClient
{
    /// <summary>Review one assignment, saved routine or editable plan. No changes are applied.</summary>
    public async Task<ActivityAdviceResult> GetAdviceAsync(int revision, ActivityScope? scope = null,
        string? assignmentId = null, string? routineId = null, IReadOnlyList<string>? steps = null,
        string? planId = null, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(revision);
        ValidateAdviceSubject(assignmentId, routineId, steps, planId);

        var response = await SendScopedAsync<ActivityAdviceResult>(HttpMethod.Post, Delegations + "/advice", new
        {
            revision,
            projectId = scope?.ProjectId is { } project ? ActivityChange.Id(project) : null,
            assistantId = scope?.AssistantId is { } assistant ? ActivityChange.Id(assistant) : null,
            assignmentId = assignmentId == null ? null : ActivityChange.Id(assignmentId),
            routineId = routineId == null ? null : ActivityChange.Id(routineId),
            planId = planId == null ? null : ActivityChange.Id(planId),
            steps = steps == null ? null : ActivityChange.Lines(steps, 16, 300)
        }, token);

        if (response.Revision != revision || response.Advice is { } item && !IsCompleteAdvice(item))
            throw new JsonException("The advice is incomplete or out of date.");

        return response;
    }

    private static void ValidateAdviceSubject(string? assignmentId, string? routineId,
        IReadOnlyList<string>? steps, string? planId)
    {
        if ((assignmentId == null ? 0 : 1) + (routineId == null ? 0 : 1) + (steps == null ? 0 : 1) != 1)
            throw new ArgumentException("Choose exactly one assignment, routine or draft.");

        if (planId != null && steps == null)
            throw new ArgumentException("A saved plan needs its reviewed steps.", nameof(planId));
    }

    private static bool IsCompleteAdvice(ActivityAdvice item) =>
        Guid.TryParseExact(item.Id, "D", out _) &&
        !string.IsNullOrWhiteSpace(item.Title) &&
        !string.IsNullOrWhiteSpace(item.Detail) &&
        item.Examples is { Count: > 0 } &&
        item.Examples.All(example => example != null && !string.IsNullOrWhiteSpace(example.Title) &&
            Guid.TryParseExact(example.AssignmentId, "D", out _));
}
