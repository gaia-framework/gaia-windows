using System.Text.Json;

namespace Gaia.Sdk.Code;

public sealed record CodeWorkflowChoice(CodeRoutine Routine, string[] After);

public sealed record CodeWorkflowStep(string Id, string Revision, string State, string[] After, string? TaskId = null);

public sealed record CodeWorkflow(string Id, string State, CodeWorkflowStep[] Steps);

public sealed partial class CodeSessionsClient
{
    private const string WorkflowPath = "/code/workflow";
    private sealed record WorkflowResponse(CodeWorkflow? Workflow);
    private sealed record PlannedStep(string Id, string Revision, string[] After);

    public async Task<CodeWorkflow?> WorkflowAsync(CancellationToken token = default)
    {
        RequireWorkflowPairing();
        return await ExchangeWorkflowAsync(null, token);
    }

    public async Task<CodeWorkflow> StartWorkflowAsync(Guid requestId, IReadOnlyList<CodeWorkflowChoice> plan,
        CancellationToken token = default)
    {
        RequireWorkflowPairing();
        ArgumentNullException.ThrowIfNull(plan);
        if (requestId == Guid.Empty || plan.Count is < 2 or > 8)
            throw new ArgumentException("Choose two to eight approved routines and a request ID.");

        var earlier = new HashSet<string>(StringComparer.Ordinal);
        var steps = new List<PlannedStep>();
        foreach (var choice in plan)
        {
            if (choice is not { Routine.Valid: true, After: not null })
                throw new ArgumentException("Select an approved routine.", nameof(plan));
            var routine = choice.Routine;
            var dependencies = choice.After.ToArray();
            if (!ValidId(routine.Id) || dependencies.Any(id => !earlier.Contains(id)) ||
                dependencies.Distinct().Count() != dependencies.Length ||
                routine.RequiresPassing is { } required && !dependencies.Contains(required) ||
                !earlier.Add(routine.Id))
                throw new ArgumentException("Select distinct routines after their prerequisites.", nameof(plan));
            steps.Add(new(routine.Id, routine.Revision, dependencies));
        }
        var result = await ExchangeWorkflowAsync(new { requestId, steps }, token);
        if (result == null || result.Steps.Length != steps.Count ||
            !steps.Zip(result.Steps).All(row => row.First.Id == row.Second.Id &&
                row.First.Revision == row.Second.Revision && row.First.After.SequenceEqual(row.Second.After)))
            throw new JsonException("The workflow does not match the reviewed plan.");
        return result;
    }

    public async Task<CodeWorkflow> CancelWorkflowAsync(string id, CancellationToken token = default)
    {
        RequireWorkflowPairing();
        if (!ValidId(id)) throw new ArgumentException("A workflow ID is required.", nameof(id));
        var result = await ExchangeWorkflowAsync(new { cancel = id }, token);
        if (result?.Id != id || result.State == "running")
            throw new JsonException("The workflow cancellation could not be confirmed.");
        return result;
    }

    private void RequireWorkflowPairing()
    {
        if (!Paired) throw new InvalidOperationException("Workflows require a paired Code client.");
    }

    private async Task<CodeWorkflow?> ExchangeWorkflowAsync(object? body, CancellationToken token)
    {
        var response = await SendScopedAsync<WorkflowResponse>(body == null ? HttpMethod.Get : HttpMethod.Post,
            WorkflowPath, body, token);
        if (response.Workflow is not { } workflow) return null;
        if (!ValidId(workflow.Id) || workflow.State is not ("running" or "complete" or "cancelled" or "blocked") ||
            workflow.Steps is not { Length: >= 2 and <= 8 })
            throw new JsonException("Invalid routine workflow.");

        var earlier = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in workflow.Steps)
        {
            if (step == null || !ValidId(step.Id) || string.IsNullOrWhiteSpace(step.Revision) ||
                step.TaskId != null && !ValidId(step.TaskId) ||
                step.State is not ("waiting" or "running" or "passed" or "failed" or "blocked") ||
                step.After is not { Length: <= 7 } || step.After.Any(id => !earlier.Contains(id)) ||
                step.After.Distinct().Count() != step.After.Length || !earlier.Add(step.Id))
                throw new JsonException("Invalid workflow step.");
        }
        return workflow;
    }
}
