using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Workflows;
using System.Text.Json.Nodes;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed partial class WorkflowsPageViewModel(WorkflowsClient service) : ObservableObject
{
    private readonly Dictionary<string, string> pendingKeys = [];
    private CancellationTokenSource? poll;
    private string? historyRunId;
    private int eventCursor;
    private List<WorkflowEvent> events = [];
    private string search = "";
    private string? cursor;
    private string? capabilityProject;
    private bool capabilitiesLoaded;
    private int workflowLoad;
    [ObservableProperty] public partial bool HasMoreWorkflows { get; private set; }
    [ObservableProperty] public partial WorkflowCatalogFilter Filter { get; private set; }
    public IReadOnlyList<WorkflowCatalogFilter> Filters { get; } = Enum.GetValues<WorkflowCatalogFilter>();

    [ObservableProperty] public partial IReadOnlyList<Workflow> Items { get; private set; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExecutions), nameof(EmptyHistory))]
    public partial IReadOnlyList<WorkflowExecution> Executions { get; private set; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyHistory))]
    private partial bool HistoryLoaded { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSteps), nameof(ExecutionHeading), nameof(ExecutionSummary))]
    public partial IReadOnlyList<WorkflowStep> Steps { get; private set; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReviewStep), nameof(CanRepeatStep), nameof(StepActionLabel))]
    [NotifyPropertyChangedFor(nameof(SelectedStepRow))]
    public partial WorkflowStep? SelectedStep { get; set; }
    [ObservableProperty] public partial IReadOnlyList<string> Profiles { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<string> Targets { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<WorkflowConnection> Connections { get; private set; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWatcherSource), nameof(WatcherSourceLabel))]
    public partial IReadOnlyList<WorkflowBinding> Bindings { get; private set; } = [];
    [ObservableProperty] public partial string Template { get; set; } = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PublicationSummary), nameof(CanPublishCurrentDraft))]
    public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Draft { get; set; } = "";
    [ObservableProperty] public partial string Input { get; set; } = "{}";
    [ObservableProperty] public partial string Feedback { get; private set; } = "";
    [ObservableProperty] public partial string? Profile { get; set; }
    [ObservableProperty] public partial bool Busy { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsArchived), nameof(CanEdit), nameof(CanArchive), nameof(CanStartOrBind))]
    [NotifyPropertyChangedFor(nameof(HasSavedDraft), nameof(HasPublishedVersion), nameof(ReadOnly), nameof(EmptyHistory), nameof(CanRerun))]
    [NotifyPropertyChangedFor(nameof(PublicationSummary), nameof(PublishLabel), nameof(CanRestoreVersion), nameof(CanPublishCurrentDraft), nameof(NeedsFirstVersion))]
    [NotifyPropertyChangedFor(nameof(RevisionSummary))]
    public partial Workflow? Current { get; private set; }

    public string RevisionSummary => Current switch
    {
        null => "New draft",
        { PublishedVersion: int version } workflow => $"Draft revision {workflow.Revision} · Published v{version}",
        var workflow => $"Draft revision {workflow.Revision} · Not published"
    };

    public bool IsArchived => Current?.Status == "archived";
    public bool CanEdit => !IsArchived && !UnknownDefinition;
    public bool CanArchive => Current?.Status == "active";
    public bool CanStartOrBind => CanArchive && Current?.PublishedVersion is not null;
    public bool HasSavedDraft => Current is not null;
    public bool HasPublishedVersion => Current?.PublishedVersion is not null;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCancelExecution), nameof(CanRerun), nameof(HasParent), nameof(HasOriginal))]
    [NotifyPropertyChangedFor(nameof(HasActiveExecution), nameof(HasRelatedExecutions), nameof(CanReviewStep), nameof(CanRepeatStep), nameof(StepActionLabel))]
    [NotifyPropertyChangedFor(nameof(HasWatcherSource), nameof(WatcherSourceLabel))]
    [NotifyPropertyChangedFor(nameof(ExecutionHeading), nameof(ExecutionInput), nameof(ExecutionOutput))]
    public partial WorkflowExecution? Active { get; private set; }

    public bool HasExecutions => Executions.Count > 0;
    public bool EmptyHistory => !HasExecutions && (Current is null || HistoryLoaded);
    public bool HasActiveExecution => Active is not null;
    public WorkflowWatcherSource? WatcherSource => WorkflowWatcherSource.From(Active?.Binding, Bindings);
    public bool HasWatcherSource => WatcherSource is not null;
    public string WatcherSourceLabel => WatcherSource?.CheckId is null ? "Open originating Watcher" : "Open originating Watcher check";
    public bool HasSteps => Steps.Count > 0;
    public bool HasRelatedExecutions => HasParent || HasOriginal || Children.Count > 0;
    public bool CanReviewStep => HasActiveExecution && SelectedStep is not null;
    public bool CanRepeatStep => Active?.Status == "needs_attention"
        && SelectedStep is { Status: "needs_attention", SupersededByOccurrenceId: null };
    public string StepActionLabel => SelectedStep switch
    {
        { Kind: "agent", Reference: not null } => "Open agent conversation",
        { Status: "needs_attention" } when CanRepeatStep => "Resolve step",
        { Status: "waiting", Kind: "decision" } => "Review decision",
        { Status: "waiting", Kind: "tool" or "device" } => "Review approval",
        _ => "View step details"
    };

    public bool CanCancelExecution => Active is { Status: not ("completed" or "failed" or "cancelled") };
    public bool CanRerun => Current?.Status == "active" && Active?.Status is "completed" or "failed" or "cancelled";
    public bool HasParent => Active?.ParentExecutionId is not null;
    public bool HasOriginal => Active?.RerunOfExecutionId is not null;

    public async Task PerformAsync(Func<CancellationToken, Task> action, CancellationToken token)
    {
        if (Busy || token.IsCancellationRequested) return;
        Busy = true;
        Feedback = "";

        try
        {
            if (poll is { } refresh) await refresh.CancelAsync();
            await action(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A cancelled editor operation must not publish an error.
        }
        catch (Exception error) { Feedback = error.Message; }
        finally { Busy = false; }
    }

    public Task SearchAsync(string query, CancellationToken token) => FilterAsync(Filter, query, token);

    public async Task FilterAsync(WorkflowCatalogFilter filter, string query, CancellationToken token)
    {
        if (query.Trim().Length > 160) throw new ArgumentException("Use 160 characters or fewer to search workflows.");
        var page = await service.ListPageAsync(query, null, filter, token);
        if (filter != Filter && Current is not null && filter != WorkflowCatalogFilter.All
            && IsArchived != (filter == WorkflowCatalogFilter.Archived)) await NewAsync(token);
        Filter = filter;
        search = query.Trim();
        Items = page.Workflows;
        SetWorkflowCursor(page.NextCursor);
    }

    public async Task MoreWorkflowsAsync(CancellationToken token)
    {
        if (cursor is null) return;
        var page = await service.ListPageAsync(search, cursor, Filter, token);
        Items = Items.Concat(page.Workflows).DistinctBy(item => item.Id).ToArray();
        SetWorkflowCursor(page.NextCursor);
    }

    private void SetWorkflowCursor(string? value)
    {
        cursor = value;
        HasMoreWorkflows = value is not null;
    }

    public async Task LoadAsync(CancellationToken token)
    {
        await SearchAsync(search, token);
        await LoadCapabilitiesAsync(null, token);
    }

    private async Task LoadCapabilitiesAsync(string? projectId, CancellationToken token)
    {
        var load = workflowLoad;
        var capabilities = await service.CapabilityPageAsync(null, null, token, projectId);
        var functions = new List<WorkflowFunction>(capabilities.Functions ?? []);
        var nextPageCursor = capabilities.NextCursor;
        while (nextPageCursor is not null)
        {
            var page = await service.CapabilityPageAsync(nextPageCursor, null, token, projectId);
            functions.AddRange(page.Functions ?? []);
            if (nextPageCursor == page.NextCursor) break;
            nextPageCursor = page.NextCursor;
        }

        token.ThrowIfCancellationRequested();
        if (load != workflowLoad) return;

        Functions = functions;
        Profiles = capabilities.RuntimeProfiles.Select(item => item.Id).ToArray();
        AllowedKinds = WorkflowDraftEditor.KnownKinds.Intersect(capabilities.NodeKinds).ToArray();
        schemaVersions = capabilities.SchemaVersions ?? [1];
        if (Profile is null || !Profiles.Contains(Profile)) Profile = capabilities.DefaultProfile;
        capabilityProject = projectId;
        capabilitiesLoaded = true;
        if (Current is null && Draft.Length == 0) ResetEditor();
    }

    public async Task NewAsync(CancellationToken token)
    {
        var load = ++workflowLoad;
        if (!capabilitiesLoaded || capabilityProject is not null) await LoadCapabilitiesAsync(null, token);

        token.ThrowIfCancellationRequested();
        if (load == workflowLoad) ResetEditor();
    }

    private void ResetEditor()
    {
        Current = null;
        Conflict = null;
        UnknownDefinition = false;
        ResourceBindings = "{}";
        publishedVersions = [];
        Versions = [];
        SelectedVersion = null;
        VersionLoadError = "";
        Name = "";
        Draft = WorkflowDraftEditor.Show(WorkflowDraftEditor.NewGraph());
        ClearWorkflowContext();
    }

    private void ClearWorkflowContext()
    {
        Input = "{}";
        HistoryLoaded = false;
        LoadingVersions = false;
        Executions = [];
        ExecutionCursor = null;
        ClearExecutionDetails();
        Bindings = [];
        Template = "";
    }

    partial void OnDraftChanged(string value)
    {
        try
        {
            var graph = WorkflowDraftEditor.Parse(value);
            Targets = graph["nodes"]!.AsArray().Select(n => n!["id"]!.ToString()).ToArray();
            Connections = graph["edges"]!.AsArray().Select(edge => new WorkflowConnection(edge!["id"]!.ToString(),
                edge["from"]!.ToString(), edge["outcome"]!.ToString(), edge["to"]!.ToString())).ToArray();
        }
        catch (Exception)
        {
            Targets = [];
            Connections = [];
        }
    }

    public async Task OpenAsync(string id, CancellationToken token, bool showHistory = false)
    {
        var load = ++workflowLoad;
        var workflow = await service.GetAsync(id, token);
        token.ThrowIfCancellationRequested();

        if (load == workflowLoad) await OpenWorkflowAsync(workflow, showHistory, token);
    }

    private async Task OpenWorkflowAsync(Workflow workflow, bool showHistory, CancellationToken token)
    {
        var load = workflowLoad;
        if (!capabilitiesLoaded || capabilityProject != workflow.ProjectId)
            await LoadCapabilitiesAsync(workflow.ProjectId, token);

        if (load != workflowLoad) return;
        if (Current?.Id != workflow.Id) ClearWorkflowContext();

        Current = workflow;
        ResourceBindings = WorkflowDraftEditor.Show(workflow.ResourceBindings ?? new JsonObject());
        UnknownDefinition = !SupportsGraph(workflow.Draft);
        publishedVersions = [];
        Versions = [];
        SelectedVersion = null;
        VersionLoadError = "";
        Conflict = null;
        Name = workflow.Name;
        Draft = WorkflowDraftEditor.Show(workflow.Draft);

        await ReloadVersionsAsync(token);
        if (load != workflowLoad) return;

        if (showHistory) await OpenHistoryAsync(token);
        else await LoadExecutionPageAsync(false, token);
        if (load != workflowLoad) return;

        var bindings = await service.BindingsAsync(workflow.Id, token);
        token.ThrowIfCancellationRequested();
        if (load == workflowLoad) Bindings = bindings;
    }

    private void ClearExecutionDetails()
    {
        inspectedOccurrence = null;
        SelectedStep = null;
        Steps = [];
        Children = [];
        ChildCursor = null;
        Active = null;
        historyRunId = null;
        eventCursor = 0;
        events = [];
        StepRows = [];
        ActivityRows = [];
        ExecutionNotes = "";
    }

    public void Insert(string step, string target)
    {
        EnsureEditable();
        var graph = WorkflowDraftEditor.Parse(Draft);
        var node = WorkflowDraftEditor.Parse(step);
        if (node["kind"]?.ToString() == "output")
        {
            if (Targets.Contains(node["id"]!.ToString())) throw new FormatException("Step IDs must be unique.");
            graph["nodes"]!.AsArray().Add(node);
        }
        else WorkflowDraftEditor.InsertBefore(graph, node, target);
        Draft = WorkflowDraftEditor.Show(graph);
    }

    public void Connect(WorkflowConnection connection, string target)
    {
        EnsureEditable();
        if (!Targets.Contains(target) || connection.From == target) throw new FormatException("Choose a different destination step.");
        var graph = WorkflowDraftEditor.Parse(Draft);
        var edge = graph["edges"]!.AsArray().Single(item => item!["id"]!.ToString() == connection.Id);
        edge!["to"] = target;
        Draft = WorkflowDraftEditor.Show(graph);
    }

    public async Task SaveAsync(CancellationToken token)
    {
        EnsureEditable();
        var graph = WorkflowDraftEditor.Parse(Draft);
        if (string.IsNullOrWhiteSpace(Name)) throw new InvalidOperationException("Enter a workflow name.");
        var name = Name.Trim();
        var bindings = WorkflowDraftEditor.Parse(ResourceBindings);
        if (Current is null)
            Current = await service.CreateAsync(name, graph, token);
        else
        {
            if (name != Current.Name)
            {
                try { Current = await service.RenameAsync(Current.Id, name, Current.Revision, token); }
                catch (Exception error) when (IsRevisionConflict(error))
                {
                    Conflict = await service.GetAsync(Current.Id, token);
                    throw new InvalidOperationException("The saved workflow changed. Review both revisions before renaming.", error);
                }
            }
        }
        await PersistDraftAsync(graph, bindings, token);
        await RefreshActiveCatalogAsync(token);
        Feedback = $"Saved draft revision {Current.Revision}.";
    }

    private void EnsureEditable()
    {
        if (IsArchived) throw new InvalidOperationException("This workflow is archived.");
        if (UnknownDefinition) throw new InvalidOperationException("This workflow uses features that require a newer client.");
    }

    private Task RefreshActiveCatalogAsync(CancellationToken token) =>
        FilterAsync(Filter == WorkflowCatalogFilter.Archived ? WorkflowCatalogFilter.Active : Filter, search, token);

    public async Task ArchiveAsync(Workflow confirmed, CancellationToken token)
    {
        if (!CanArchive || Current?.Id != confirmed.Id || Current.Revision != confirmed.Revision)
            throw new InvalidOperationException("Reopen the workflow to review its current revision before archiving.");

        Current = await service.ArchiveAsync(confirmed.Id, confirmed.Revision, token);
        ResourceBindings = WorkflowDraftEditor.Show(Current.ResourceBindings ?? new JsonObject());
        Name = Current.Name;
        Draft = WorkflowDraftEditor.Show(Current.Draft);
        await FilterAsync(Filter == WorkflowCatalogFilter.Active ? WorkflowCatalogFilter.Archived : Filter, search, token);
        Bindings = await service.BindingsAsync(confirmed.Id, token);
        Feedback = $"Archived {Current.Name}.";
    }

    public async Task PublishAsync(CancellationToken token)
    {
        await SaveAsync(token);
        var item = Current!;
        var validation = await service.ValidateAsync(item.Id, item.Draft, item.ResourceBindings ?? new JsonObject(), token);
        if (!validation.Valid) throw new InvalidOperationException(string.Join(Environment.NewLine, validation.Diagnostics.Select(x => x.Path + " " + x.Message)));
        var version = await CommandAsync($"publish:{item.Id}:{item.Revision}", key => service.PublishAsync(item.Id, item.Revision, key, token));
        Current = item with { PublishedVersion = version.Version };
        SelectedVersion = version.Version;
        await ReloadVersionsAsync(token);
        await RefreshActiveCatalogAsync(token);
        Feedback = $"Published version {version.Version}.";
    }

    public Task<WorkflowPage> FindWorkflowsAsync(string query, CancellationToken token) =>
        service.ListPageAsync(query.Trim(), null, Filter, token);

    public async Task StartAsync(CancellationToken token)
    {
        EnsureEditable();
        if (Current is null || SelectedVersion is not { } version) throw new InvalidOperationException("Select a published version first.");
        var id = Current.Id;
        var input = JsonNode.Parse(Input);
        var run = await CommandAsync($"start:{id}:{version}:{Profile}:{Input}", key => service.StartAsync(id, version, input, Profile, key, token));
        await ShowAcceptedRunAsync(run, token);
    }

    private async Task ShowAcceptedRunAsync(WorkflowExecution run, CancellationToken token)
    {
        ClearExecutionDetails();
        SelectExecution(run);
        ExecutionNotes = $"Execution {run.Id} was accepted.";
        try
        {
            await InspectAsync(run, token);
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            Feedback = $"Execution {run.Id} was accepted. Choose Refresh history to reload its details. {error.Message}";
        }
    }

    public async Task InspectAsync(string id, CancellationToken token, Func<CancellationToken, Task<bool>>? canLeaveDraft = null)
    {
        var run = await service.ExecutionAsync(id, token);
        if (run.WorkflowId != Current?.Id && canLeaveDraft is not null && !await canLeaveDraft(token)) return;
        await InspectAsync(run, token);
    }

    public async Task PollAsync(CancellationToken token)
    {
        if (Busy || poll is not null || Active is not { } active || active.Status is "failed" or "cancelled" or "completed") return;
        using var refresh = CancellationTokenSource.CreateLinkedTokenSource(token);
        poll = refresh;
        try
        {
            var latest = await service.ExecutionAsync(active.Id, refresh.Token);
            refresh.Token.ThrowIfCancellationRequested();
            if (historyRunId != latest.Id || latest.Sequence != active.Sequence || latest.Status != active.Status ||
                latest.FirstAvailableSequence != active.FirstAvailableSequence) await InspectAsync(latest, refresh.Token);
        }
        catch (OperationCanceledException) when (refresh.IsCancellationRequested)
        {
            // The workflow view stopped polling this run.
        }
        catch (Exception error) { if (!refresh.IsCancellationRequested) Feedback = error.Message; }
        finally { poll = null; }
    }

    private async Task InspectAsync(WorkflowExecution run, CancellationToken token)
    {
        var id = run.Id;
        if (Current?.Id != run.WorkflowId) await OpenAsync(run.WorkflowId, token);
        if (Current?.Id != run.WorkflowId) return;

        var load = workflowLoad;
        var children = await RefreshChildrenAsync(id, token);
        var steps = await service.StepsAsync(id, token);
        var first = run.FirstAvailableSequence ?? 1;
        var sameHistory = historyRunId == id;
        var nextEventCursor = Math.Max(first - 1, sameHistory ? eventCursor : 0);
        var additions = new List<WorkflowEvent>();
        WorkflowEventPage page;
        do
        {
            page = await service.EventsAsync(id, nextEventCursor, token);
            additions.AddRange(page.Events);
            if (page.NextCursor <= nextEventCursor) break;
            nextEventCursor = page.NextCursor;
        } while (nextEventCursor < page.HighWater);
        token.ThrowIfCancellationRequested();
        if (load != workflowLoad) return;
        if (!sameHistory) events = [];
        else if (events.Count > 0 && events[0].Sequence < first) events.RemoveAll(item => item.Sequence < first);
        events.AddRange(additions);
        eventCursor = nextEventCursor;
        historyRunId = id;
        var selectedStepId = Active?.Id == id ? SelectedStep?.Id : null;
        SelectExecution(run);
        Children = children.Executions;
        ChildCursor = children.NextCursor;
        Steps = steps;
        ShowHistory(run, selectedStepId);
    }

    private void SelectExecution(WorkflowExecution run)
    {
        Active = run;
        Executions = Executions.Any(item => item.Id == run.Id)
            ? Executions.Select(item => item.Id == run.Id ? run : item).ToArray()
            : Executions.Prepend(run).ToArray();
    }

    private async Task<WorkflowExecutionPage> RefreshChildrenAsync(string id, CancellationToken token)
    {
        var page = await service.ExecutionPageAsync(null, id, null, token);
        if (Active?.Id != id || Children.Count == 0 || page.NextCursor is null) return page;
        var previousIds = Children.Select(child => child.Id).ToHashSet();
        var refreshed = page.Executions.ToList();
        while (page.NextCursor is { } next && !page.Executions.Any(child => previousIds.Contains(child.Id)))
        {
            page = await service.ExecutionPageAsync(null, id, next, token);
            refreshed.AddRange(page.Executions);
            if (page.NextCursor == next) throw new InvalidOperationException("Repeated child execution cursor.");
        }
        if (page.NextCursor is null) return new(refreshed, null);
        return new(refreshed.Concat(Children).DistinctBy(child => child.Id).ToList(), ChildCursor);
    }

    public async Task CancelAsync(CancellationToken token)
    {
        if (Active is not { } run) return;
        await CommandAsync("cancel:" + run.Id, key => service.CancelAsync(run.Id, key, token));
        await InspectAsync(run.Id, token);
    }

    public Task<WorkflowApproval> ApprovalAsync(WorkflowStep step, CancellationToken token) => service.ApprovalAsync(step.OperationId, token);

    public async Task<string> DecisionPromptAsync(WorkflowStep step, CancellationToken token)
    {
        var run = Active ?? throw new InvalidOperationException("Select an execution.");
        var version = await service.VersionAsync(run.WorkflowId, run.Version, token);
        var node = version.Definition["nodes"]?.AsArray().FirstOrDefault(x => x?["id"]?.ToString() == step.NodeId);
        return node?["prompt"]?.GetValue<string>() ?? throw new InvalidOperationException("Decision prompt unavailable.");
    }

    public async Task BindAsync(JsonObject source, JsonObject mapping, CancellationToken token)
    {
        EnsureEditable();
        if (Current is null || SelectedVersion is not { } version) throw new InvalidOperationException("Select a published version first.");
        var body = new JsonObject { ["version"] = version, ["source"] = source, ["mapping"] = mapping, ["runtimeProfile"] = Profile };
        await service.BindAsync(Current.Id, body, token);
        Bindings = await service.BindingsAsync(Current.Id, token);
    }

    public async Task ToggleBindingAsync(WorkflowBinding binding, CancellationToken token)
    {
        EnsureEditable();
        if (Current is null) return;
        await service.ChangeBindingAsync(Current.Id, binding.Id, binding.Status != "active", token);
        Bindings = await service.BindingsAsync(Current.Id, token);
    }

    public async Task ExportAsync(CancellationToken token)
    {
        if (Current is null || SelectedVersion is not { } version) throw new InvalidOperationException("Select a published version first.");
        Template = WorkflowDraftEditor.Show(await service.ExportTemplateAsync(Current.Id, version, token));
    }

    public async Task ExportDraftAsync(CancellationToken token)
    {
        if (Current is null) throw new InvalidOperationException("Save the workflow first.");
        Template = WorkflowDraftEditor.Show(await service.ExportDraftTemplateAsync(Current.Id, token));
    }

    public async Task ImportAsync(JsonObject template, JsonObject bindings, CancellationToken token, string? projectId = null)
    {
        var load = ++workflowLoad;
        var record = await service.ImportTemplateAsync(template, bindings, projectId, token);
        token.ThrowIfCancellationRequested();
        if (load != workflowLoad) return;

        // The POST already created the draft. A later read failure must never invite a duplicate import.
        Template = "";
        try
        {
            await OpenWorkflowAsync(record, false, token);
            if (load != workflowLoad) return;

            await RefreshActiveCatalogAsync(token);
            Feedback = $"Imported {record.Name} as a new draft.";
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            if (load == workflowLoad)
                Feedback = $"Imported {record.Name} as draft {record.Id}. Refresh the workflow list to reload it. No need to import again.";
        }
    }

    public async Task ResolveAsync(WorkflowStep step, string evidence, string outcome, CancellationToken token)
    {
        if (Active is not { } run || string.IsNullOrWhiteSpace(evidence)) throw new InvalidOperationException("Enter the evidence for the verified outcome.");
        await CommandAsync($"resolve:{run.Id}:{step.Id}:{outcome}:{evidence}", key => service.ResolveAsync(run.Id, step.Id, outcome, evidence, key, token));
        await InspectAsync(run.Id, token);
    }

    public async Task DecideAsync(WorkflowStep step, bool approve, WorkflowApproval? preview, CancellationToken token)
    {
        if (Active is not { } run) return;
        if (preview is not null)
            await CommandAsync($"tool:{step.OperationId}:{approve}:{preview.RequestHash}",
                key => service.DecideToolAsync(step.OperationId, approve, preview.RequestHash, key, token));
        else
            await CommandAsync($"decision:{step.Id}:{approve}", key => service.DecideAsync(run.Id, step.Id, approve, key, token));
        await InspectAsync(run.Id, token);
    }

    private async Task<T> CommandAsync<T>(string command, Func<string, Task<T>> submit)
    {
        if (!pendingKeys.TryGetValue(command, out var key)) pendingKeys[command] = key = Guid.NewGuid().ToString();
        var result = await submit(key);
        pendingKeys.Remove(command);
        return result;
    }
}
