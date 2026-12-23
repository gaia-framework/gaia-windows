using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Workflows;

public sealed record Workflow(string Id, string Name, int Revision, int? PublishedVersion, string Status, JsonObject Draft, JsonObject? ResourceBindings = null, string? ProjectId = null);
public sealed record WorkflowPage(IReadOnlyList<Workflow> Workflows, string? NextCursor);
public enum WorkflowCatalogFilter { Active, Archived, All }
public sealed record WorkflowVersion(int Version, JsonObject Definition, JsonObject? ResourceBindings = null);
public sealed record WorkflowOrigin(string Id, int Generation, string SourceId, string EventId, string? WatcherCheckId = null);
public sealed record WorkflowExecution(string Id, string WorkflowId, int Version, string Status, string RuntimeProfile,
    string? Reason, JsonNode? Output, DateTimeOffset CreatedAt, int Sequence, JsonNode? Input = null, WorkflowOrigin? Binding = null,
    string? ParentExecutionId = null, string? RerunOfExecutionId = null, DateTimeOffset? HistoryPrunedAt = null, int? FirstAvailableSequence = null);
public sealed record WorkflowStep(string Id, string NodeId, string Kind, string Status, string OperationId, string? Reference, JsonNode? Output,
    int Attempts = 0, JsonNode? MappedInput = null, string? SupersedesOccurrenceId = null, string? SupersededByOccurrenceId = null);
public sealed record WorkflowEvent(int Sequence, string Type, DateTimeOffset CreatedAt, JsonNode? Payload);
public sealed record WorkflowEventPage(List<WorkflowEvent> Events, int NextCursor, int HighWater);
public sealed record WorkflowExecutionPage(List<WorkflowExecution> Executions, string? NextCursor);
public sealed record WorkflowDiagnostic(string Path, string Message);
public sealed record WorkflowValidation(bool Valid, List<WorkflowDiagnostic> Diagnostics);
public sealed record WorkflowProfile(string Id, string Engine);
public sealed record WorkflowFunction(string Name, string? Description, JsonObject? Parameters, JsonObject? OutputSchema, string? ApprovalMode, string? RegistrationId = null, string? AccountSource = null);
public sealed record WorkflowCapabilities(List<WorkflowProfile> RuntimeProfiles, string DefaultProfile, List<string> NodeKinds,
    List<int>? SchemaVersions = null, List<WorkflowFunction>? Functions = null, string? NextCursor = null);
public sealed record WorkflowApproval(string Id, string Name, string Status, JsonNode? ArgumentsPreview, string RequestHash,
    DateTimeOffset? ExpiresAt = null, string? DecisionReceiptId = null, JsonObject? Target = null);
public sealed record WorkflowBinding(string Id, string Status, int Version, JsonObject Source);

public sealed class WorkflowsClient(HttpClient http, IGaiaEndpointProvider endpoint,
    IGaiaTokenProvider tokens, IGaiaAuthRefreshHandler refresh) : GaiaApiClient(http, endpoint, tokens, refresh)
{
    private sealed record Definition(Workflow Workflow);
    private sealed record VersionResponse(WorkflowVersion Version);
    private sealed record VersionList(List<WorkflowVersion> Versions);
    private sealed record ExecutionResponse(WorkflowExecution Execution);
    private sealed record StartRequest(
        int Version,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] JsonNode? Input,
        string? RuntimeProfile);
    private sealed record ExecutionList(List<WorkflowExecution> Executions);
    private sealed record StepList(List<WorkflowStep> Steps);
    private sealed record ApprovalResponse(WorkflowApproval Approval);
    private sealed record BindingsResponse(List<WorkflowBinding> Bindings);
    private sealed record BindingResponse(WorkflowBinding Binding);
    private sealed record TemplateResponse(JsonObject Template);

    private static string WorkflowPath(string id) => "/workflows/" + Uri.EscapeDataString(id);
    private static string RunPath(string id) => "/workflow-executions/" + Uri.EscapeDataString(id);
    private static string ApprovalPath(string id) => "/tool-operations/" + Uri.EscapeDataString(id) + "/approval";

    public async Task<IReadOnlyList<Workflow>> ListAsync(CancellationToken token) =>
        (await ListPageAsync(null, null, token)).Workflows;

    public Task<WorkflowPage> ListPageAsync(string? search, string? cursor, CancellationToken token) =>
        ListPageAsync(search, cursor, WorkflowCatalogFilter.All, token);

    public Task<WorkflowPage> ListPageAsync(string? search, string? cursor, WorkflowCatalogFilter filter, CancellationToken token)
    {
        List<string> parameters = [];
        switch (filter)
        {
            case WorkflowCatalogFilter.Active: parameters.Add("status=active"); break;
            case WorkflowCatalogFilter.Archived: parameters.Add("status=archived"); break;
            case WorkflowCatalogFilter.All: break;
            default: throw new ArgumentOutOfRangeException(nameof(filter));
        }
        if (!string.IsNullOrWhiteSpace(search)) parameters.Add("search=" + Uri.EscapeDataString(search.Trim()));
        if (!string.IsNullOrEmpty(cursor)) parameters.Add("cursor=" + Uri.EscapeDataString(cursor));
        var route = parameters.Count > 0 ? "/workflows?" + string.Join("&", parameters) : "/workflows";
        return GetJsonAsync<WorkflowPage>(route, token);
    }

    public Task<WorkflowCapabilities> CapabilitiesAsync(CancellationToken token) =>
        GetJsonAsync<WorkflowCapabilities>("/workflow-capabilities", token);

    public Task<WorkflowCapabilities> CapabilityPageAsync(string? cursor, string? search, CancellationToken token, string? projectId = null, string? conversationId = null)
    {
        var query = new List<string>();
        if (!string.IsNullOrEmpty(cursor)) query.Add("cursor=" + Uri.EscapeDataString(cursor));
        if (!string.IsNullOrWhiteSpace(search)) query.Add("search=" + Uri.EscapeDataString(search.Trim()));
        if (!string.IsNullOrEmpty(projectId)) query.Add("projectId=" + Uri.EscapeDataString(projectId));
        if (!string.IsNullOrEmpty(conversationId)) query.Add("conversationId=" + Uri.EscapeDataString(conversationId));
        return GetJsonAsync<WorkflowCapabilities>("/workflow-capabilities" + (query.Count == 0 ? "" : "?" + string.Join("&", query)), token);
    }

    public async Task<Workflow> GetAsync(string id, CancellationToken token) =>
        (await GetJsonAsync<Definition>(WorkflowPath(id), token)).Workflow;

    public async Task<Workflow> CreateAsync(string name, JsonObject draft, CancellationToken token) =>
        (await SendJsonAsync<Definition>(HttpMethod.Post, "/workflows", new { name, draft }, token)).Workflow;

    public async Task<Workflow> SaveDraftAsync(string id, JsonObject draft, int revision, CancellationToken token) =>
        (await MutateAsync<Definition>(HttpMethod.Put, WorkflowPath(id) + "/draft", draft, token, revision: revision)).Workflow;

    public async Task<Workflow> SaveDraftAsync(string id, JsonObject definition, JsonObject resourceBindings, int revision, CancellationToken token) =>
        (await MutateAsync<Definition>(HttpMethod.Put, WorkflowPath(id) + "/draft", new { definition, resourceBindings }, token, revision: revision)).Workflow;

    public async Task<Workflow> RenameAsync(string id, string name, int revision, CancellationToken token) =>
        (await MutateAsync<Definition>(HttpMethod.Patch, WorkflowPath(id), new { name }, token, revision: revision)).Workflow;

    public async Task<Workflow> ArchiveAsync(string id, int revision, CancellationToken token) =>
        (await MutateAsync<Definition>(HttpMethod.Patch, WorkflowPath(id), new { status = "archived" }, token, revision: revision)).Workflow;

    public Task<WorkflowValidation> ValidateAsync(string id, JsonObject draft, CancellationToken token) =>
        SendJsonAsync<WorkflowValidation>(HttpMethod.Post, WorkflowPath(id) + "/validations", new { draft }, token);

    public Task<WorkflowValidation> ValidateAsync(string id, JsonObject draft, JsonObject resourceBindings, CancellationToken token) =>
        SendJsonAsync<WorkflowValidation>(HttpMethod.Post, WorkflowPath(id) + "/validations", new { draft, resourceBindings }, token);

    public async Task<WorkflowVersion> PublishAsync(string id, int revision, string key, CancellationToken token) =>
        (await MutateAsync<VersionResponse>(HttpMethod.Post, WorkflowPath(id) + "/versions", new { revision }, token, key)).Version;

    public async Task<WorkflowVersion> VersionAsync(string id, int version, CancellationToken token) =>
        (await GetJsonAsync<VersionResponse>(WorkflowPath(id) + "/versions/" + version, token)).Version;

    public async Task<IReadOnlyList<WorkflowVersion>> VersionsAsync(string id, CancellationToken token) =>
        (await GetJsonAsync<VersionList>(WorkflowPath(id) + "/versions", token)).Versions;

    public async Task<WorkflowExecution> StartAsync(string id, int version, JsonNode? input, string? runtimeProfile, string key, CancellationToken token) =>
        (await MutateAsync<ExecutionResponse>(HttpMethod.Post, WorkflowPath(id) + "/executions", new StartRequest(version, input, runtimeProfile), token, key)).Execution;

    public async Task<IReadOnlyList<WorkflowExecution>> ExecutionsAsync(string id, CancellationToken token) =>
        (await GetJsonAsync<ExecutionList>(WorkflowPath(id) + "/executions", token)).Executions;

    public Task<WorkflowExecutionPage> ExecutionPageAsync(string? workflowId, string? parentExecutionId, string? cursor, CancellationToken token)
    {
        var query = new List<string> { "limit=25" };
        if (workflowId is not null) query.Add("workflowId=" + Uri.EscapeDataString(workflowId));
        if (parentExecutionId is not null) query.Add("parentExecutionId=" + Uri.EscapeDataString(parentExecutionId));
        if (cursor is not null) query.Add("cursor=" + Uri.EscapeDataString(cursor));
        return GetJsonAsync<WorkflowExecutionPage>("/workflow-executions?" + string.Join("&", query), token);
    }

    public async Task<WorkflowExecution> ExecutionAsync(string id, CancellationToken token) =>
        (await GetJsonAsync<ExecutionResponse>(RunPath(id), token)).Execution;

    public async Task<IReadOnlyList<WorkflowStep>> StepsAsync(string id, CancellationToken token) =>
        (await GetJsonAsync<StepList>(RunPath(id) + "/steps", token)).Steps;

    public Task<WorkflowEventPage> EventsAsync(string id, int after, CancellationToken token) =>
        GetJsonAsync<WorkflowEventPage>(RunPath(id) + "/events?after=" + after, token);

    public async Task<WorkflowExecution> CancelAsync(string id, string key, CancellationToken token) =>
        (await MutateAsync<ExecutionResponse>(HttpMethod.Post, RunPath(id) + "/cancellations", new { }, token, key)).Execution;

    public async Task<WorkflowExecution> DecideAsync(string id, string stepId, bool approve, string key, CancellationToken token) =>
        (await MutateAsync<ExecutionResponse>(HttpMethod.Post, RunPath(id) + "/signals",
            new { stepId, decision = approve ? "approve" : "reject" }, token, key)).Execution;

    public async Task<WorkflowExecution> ResolveAsync(string id, string stepId, string outcome, string evidence, string key, CancellationToken token) =>
        (await MutateAsync<ExecutionResponse>(HttpMethod.Post, RunPath(id) + "/resolutions", new { stepId, outcome, evidence }, token, key)).Execution;

    public async Task<WorkflowExecution> RepeatAsync(string id, string stepId, string evidence, string key, CancellationToken token) =>
        (await MutateAsync<ExecutionResponse>(HttpMethod.Post, RunPath(id) + "/resolutions",
            new { stepId, outcome = "repeat", evidence, acknowledgeDuplicateRisk = true }, token, key)).Execution;

    public async Task<WorkflowExecution> RerunAsync(string id, string key, CancellationToken token) =>
        (await MutateAsync<ExecutionResponse>(HttpMethod.Post, RunPath(id) + "/reruns", new { }, token, key)).Execution;

    public async Task<WorkflowApproval> ApprovalAsync(string operationId, CancellationToken token) =>
        (await GetJsonAsync<ApprovalResponse>(ApprovalPath(operationId), token)).Approval;

    public async Task<WorkflowApproval> DecideToolAsync(string id, bool approve, string requestHash, string key, CancellationToken token) =>
        (await MutateAsync<ApprovalResponse>(HttpMethod.Post, ApprovalPath(id) + "/decisions",
            new { decision = approve ? "approve" : "reject", requestHash }, token, key)).Approval;

    public async Task<IReadOnlyList<WorkflowBinding>> BindingsAsync(string id, CancellationToken token) =>
        (await GetJsonAsync<BindingsResponse>(WorkflowPath(id) + "/bindings", token)).Bindings;

    public async Task<WorkflowBinding> BindAsync(string id, JsonObject input, CancellationToken token) =>
        (await SendJsonAsync<BindingResponse>(HttpMethod.Post, WorkflowPath(id) + "/bindings", input, token)).Binding;

    public async Task<WorkflowBinding> ChangeBindingAsync(string id, string bindingId, bool active, CancellationToken token) =>
        (await SendJsonAsync<BindingResponse>(HttpMethod.Patch, WorkflowPath(id) + "/bindings/" + Uri.EscapeDataString(bindingId),
            new { status = active ? "active" : "paused" }, token)).Binding;

    public Task RetireBindingAsync(string id, string bindingId, CancellationToken token) =>
        SendForSuccessAsync(HttpMethod.Delete, WorkflowPath(id) + "/bindings/" + Uri.EscapeDataString(bindingId), cancellationToken: token);

    public async Task<JsonObject> ExportTemplateAsync(string id, int version, CancellationToken token) =>
        (await GetJsonAsync<TemplateResponse>(WorkflowPath(id) + "/template?version=" + version, token)).Template;

    public async Task<JsonObject> ExportDraftTemplateAsync(string id, CancellationToken token) =>
        (await GetJsonAsync<TemplateResponse>(WorkflowPath(id) + "/template", token)).Template;

    public Task<Workflow> ImportTemplateAsync(JsonObject template, JsonObject bindings, CancellationToken token) =>
        ImportTemplateAsync(template, bindings, null, token);

    public async Task<Workflow> ImportTemplateAsync(JsonObject template, JsonObject bindings, string? projectId, CancellationToken token) =>
        (await SendJsonAsync<Definition>(HttpMethod.Post, "/workflows/imports", new { template, bindings, projectId }, token)).Workflow;

    private async Task<T> MutateAsync<T>(HttpMethod method, string path, object body, CancellationToken token, string? key = null, int? revision = null)
    {
        using var response = await SendAsync(bearer =>
        {
            var request = CreateJsonRequest(method, path, body, bearer);
            if (key is not null) request.Headers.Add("Idempotency-Key", key);
            if (revision.HasValue) request.Headers.IfMatch.ParseAdd($"\"{revision}\"");
            return request;
        }, token);

        return await response.Content.ReadFromJsonAsync<T>(GaiaJson.Options, token)
            ?? throw new InvalidDataException("Missing GAIA workflow response.");
    }
}
