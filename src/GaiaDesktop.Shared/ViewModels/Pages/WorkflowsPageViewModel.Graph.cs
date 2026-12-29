using System.Net;
using System.Text.Json.Nodes;
using Gaia.Sdk.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Workflows;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed partial class WorkflowsPageViewModel
{
    private const string NodesKey = "nodes";

    private IReadOnlyList<int> schemaVersions = [1];

    [ObservableProperty]
    public partial IReadOnlyList<string> AllowedKinds { get; private set; } = WorkflowDraftEditor.KnownKinds;

    [ObservableProperty]
    public partial IReadOnlyList<WorkflowFunction> Functions { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<int> Versions { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVersionSelection), nameof(CanRestoreVersion))]
    public partial int? SelectedVersion { get; set; }

    [ObservableProperty]
    public partial string VersionLoadError { get; private set; } = "";

    [ObservableProperty]
    public partial bool LoadingVersions { get; private set; }

    public bool HasVersionSelection => SelectedVersion.HasValue;
    public bool NeedsFirstVersion => !HasPublishedVersion;
    public bool CanRestoreVersion => CanEdit && HasVersionSelection;
    public bool CanPublishCurrentDraft => CanEdit && (HasSavedDraft || !string.IsNullOrWhiteSpace(Name));
    public string PublicationSummary => Current switch
    {
        null when !string.IsNullOrWhiteSpace(Name) => "This draft is ready to save. Publish its first version to run it or attach a trigger.",
        null => "Name a new draft in the designer or open a saved workflow to publish its first version.",
        { PublishedVersion: null, Status: "archived" } => "This archived workflow has a saved draft and no published versions.",
        { PublishedVersion: null } => "This workflow has a saved draft. Publish its first version to run it or attach a trigger.",
        { PublishedVersion: var latest } => $"Version {latest} is the latest published version. Edits stay in the draft until you publish again."
    };
    public string PublishLabel => HasPublishedVersion ? "Publish draft changes" : "Publish first version";

    public async Task ReloadVersionsAsync(CancellationToken token)
    {
        VersionLoadError = "";
        if (Current is not { PublishedVersion: { } latest } workflow)
        {
            Versions = [];
            SelectedVersion = null;
            return;
        }
        var load = workflowLoad;
        LoadingVersions = true;
        try
        {
            var versions = await service.VersionsAsync(workflow.Id, token);
            token.ThrowIfCancellationRequested();
            if (load != workflowLoad) return;

            publishedVersions = versions;
            var pin = SelectedVersion;
            Versions = versions.Select(item => item.Version).Distinct().OrderDescending().ToArray();
            if (Versions.Count == 0)
            {
                SelectedVersion = null;
                VersionLoadError = "Published versions are temporarily unavailable.";
                return;
            }
            var preferred = pin ?? latest;
            SelectedVersion = Versions.Contains(preferred) ? preferred : Versions[0];
            OnPropertyChanged(nameof(SelectedVersion));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is GaiaApiException or HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            if (load == workflowLoad) VersionLoadError = "Could not load published versions. " + error.Message;
        }
        finally
        {
            if (load == workflowLoad) LoadingVersions = false;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(ReadOnly), nameof(CanRestoreVersion), nameof(CanPublishCurrentDraft))]
    public partial bool UnknownDefinition { get; private set; }

    public bool ReadOnly => !CanEdit;

    public bool HasUnsavedChanges()
    {
        if (Name.Trim() != (Current?.Name ?? "")) return true;
        try
        {
            if (!JsonNode.DeepEquals(WorkflowDraftEditor.Parse(ResourceBindings), Current?.ResourceBindings ?? new JsonObject()))
                return true;

            if (Current is null && Draft.Length == 0) return false;
            return !JsonNode.DeepEquals(WorkflowDraftEditor.Parse(Draft), Current?.Draft ?? WorkflowDraftEditor.NewGraph());
        }
        catch (System.Text.Json.JsonException) { return true; }
        catch (FormatException) { return true; }
    }

    public bool HasConflict => Conflict is not null;

    [ObservableProperty]
    public partial string ResourceBindings { get; set; } = "{}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoreExecutions))]
    public partial string? ExecutionCursor { get; private set; }
    public bool MoreExecutions => ExecutionCursor is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRelatedExecutions), nameof(HasChildren))]
    public partial IReadOnlyList<WorkflowExecution> Children { get; private set; } = [];
    public bool HasChildren => Children.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoreChildren))]
    public partial string? ChildCursor { get; private set; }
    public bool MoreChildren => ChildCursor is not null;

    public async Task LoadExecutionPageAsync(bool append, CancellationToken token)
    {
        if (Current is null || (append && ExecutionCursor is null)) return;
        var load = workflowLoad;
        var page = await service.ExecutionPageAsync(Current.Id, null, append ? ExecutionCursor : null, token);
        token.ThrowIfCancellationRequested();
        if (load != workflowLoad) return;

        Executions = append ? Executions.Concat(page.Executions).DistinctBy(run => run.Id).ToArray() : page.Executions;
        HistoryLoaded = true;
        ExecutionCursor = page.NextCursor;
    }

    public async Task LoadChildPageAsync(bool append, CancellationToken token)
    {
        if (Active is null || (append && ChildCursor is null)) return;
        var page = await service.ExecutionPageAsync(null, Active.Id, append ? ChildCursor : null, token);
        Children = append ? Children.Concat(page.Executions).DistinctBy(run => run.Id).ToArray() : page.Executions;
        ChildCursor = page.NextCursor;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConflict))]
    public partial Workflow? Conflict { get; private set; }

    public void MoveStep(string id, double x, double y)
    {
        EnsureEditable();
        var graph = WorkflowDraftEditor.Parse(Draft);
        if (WorkflowGraphProjection.Move(graph, id, x, y)) Draft = WorkflowDraftEditor.Show(graph);
    }

    public void Route(string from, string outcome, string to)
    {
        EnsureEditable();
        var graph = WorkflowDraftEditor.Parse(Draft);
        WorkflowGraphProjection.Route(graph, from, outcome, to);
        Draft = WorkflowDraftEditor.Show(graph);
    }

    public JsonObject Node(string id) => WorkflowDraftEditor.Parse(Draft)[NodesKey]!.AsArray()
        .OfType<JsonObject>().Single(node => node["id"]?.ToString() == id);

    public void UpdateNode(string id, JsonObject updated)
    {
        EnsureEditable();
        var graph = WorkflowDraftEditor.Parse(Draft);
        var nodes = graph[NodesKey]!.AsArray();
        var previous = nodes.OfType<JsonObject>().Single(node => node["id"]?.ToString() == id);
        if (updated["id"]?.ToString() != id || !JsonNode.DeepEquals(updated["kind"], previous["kind"]))
            throw new FormatException("Keep the selected step's ID and type.");

        nodes[nodes.IndexOf(previous)] = updated.DeepClone();
        Draft = WorkflowDraftEditor.Show(graph);
    }

    public void SetEntry(string id)
    {
        EnsureEditable();
        if (!Targets.Contains(id)) return;
        var graph = WorkflowDraftEditor.Parse(Draft);
        graph["entry"] = id;
        Draft = WorkflowDraftEditor.Show(graph);
    }

    public void RemoveStep(string id)
    {
        EnsureEditable();
        var graph = WorkflowDraftEditor.Parse(Draft);
        var nodes = graph[NodesKey]!.AsArray();
        if (nodes.Count == 1) throw new InvalidOperationException("Add another step before removing the last step.");
        var edges = graph["edges"]!.AsArray();
        foreach (var edge in edges.OfType<JsonObject>().Where(edge => edge["from"]?.ToString() == id || edge["to"]?.ToString() == id).ToList())
            edges.Remove(edge);
        nodes.Remove(nodes.OfType<JsonObject>().Single(node => node["id"]?.ToString() == id));
        foreach (var group in WorkflowStepGroups.Read(graph))
        {
            if (group["nodeIds"] is not JsonArray members) continue;
            foreach (var member in members.Where(value => value?.ToString() == id).ToArray())
                members.Remove(member);
        }
        (graph["layout"] as JsonObject)?.Remove(id);
        if (graph["entry"]?.ToString() == id) graph["entry"] = nodes.FirstOrDefault()?["id"]?.ToString() ?? "";
        Draft = WorkflowDraftEditor.Show(graph);
    }

    private bool SupportsGraph(JsonObject graph) =>
        int.TryParse(graph["schemaVersion"]?.ToString(), out var version) && version == 1 && schemaVersions.Contains(version) &&
        graph[NodesKey] is JsonArray nodes && nodes.All(item => item is JsonObject node && node["kind"]?.ToString() is { } kind && AllowedKinds.Contains(kind));

    public async Task ValidateDraftAsync(CancellationToken token)
    {
        if (Current is null) throw new InvalidOperationException("Save the workflow before validating.");
        var validation = await service.ValidateAsync(Current.Id, WorkflowDraftEditor.Parse(Draft), WorkflowDraftEditor.Parse(ResourceBindings), token);
        Feedback = validation.Valid ? "Workflow is valid." : string.Join(Environment.NewLine, validation.Diagnostics.Select(x => x.Path + " · " + x.Message));
    }

    public async Task<WorkflowVersion> PinnedVersionAsync(CancellationToken token)
    {
        if (Current is null || SelectedVersion is not { } version) throw new InvalidOperationException("Choose a published version.");
        return await service.VersionAsync(Current.Id, version, token);
    }

    public void RestoreVersion(WorkflowVersion version)
    {
        EnsureEditable();
        if (!SupportsGraph(version.Definition)) throw new InvalidOperationException("This version requires a newer client.");
        Draft = WorkflowDraftEditor.Show(version.Definition);
        ResourceBindings = WorkflowDraftEditor.Show(version.ResourceBindings ?? new JsonObject());
        Feedback = $"Version {version.Version} loaded as an unsaved draft.";
    }

    public string VersionChanges(WorkflowVersion version, bool restoring = false)
    {
        var draft = WorkflowDraftEditor.Parse(Draft);
        var changes = restoring ? Changes(draft, version.Definition) : Changes(version.Definition, draft);
        return JsonNode.DeepEquals(version.ResourceBindings ?? new JsonObject(), WorkflowDraftEditor.Parse(ResourceBindings))
            ? changes : changes + Environment.NewLine + "Resource slots changed.";
    }

    public static string Changes(JsonObject older, JsonObject newer)
    {
        var result = new List<string>();
        var before = NodesById(older);
        var after = NodesById(newer);
        foreach (var id in before.Keys.Union(after.Keys))
        {
            if (!before.TryGetValue(id, out var a)) result.Add("Added step " + id);
            else if (!after.TryGetValue(id, out var b)) result.Add("Removed step " + id);
            else if (!JsonNode.DeepEquals(a, b)) result.Add("Edited " + id + ": " + string.Join(", ", a.Select(p => p.Key).Union(b.Select(p => p.Key)).Where(key => !JsonNode.DeepEquals(a[key], b[key]))));
        }

        var changedKeys = older.Select(p => p.Key).Union(newer.Select(p => p.Key))
            .Where(key => key != NodesKey && !JsonNode.DeepEquals(older[key], newer[key]));
        foreach (var key in changedKeys)
            result.Add("Changed " + key);

        return result.Count == 0 ? "The definitions match." : string.Join(Environment.NewLine, result);
    }

    private static Dictionary<string, JsonObject> NodesById(JsonObject graph) =>
        (graph[NodesKey] as JsonArray ?? []).OfType<JsonObject>().Where(node => node["id"] is not null)
            .DistinctBy(node => node["id"]!.ToString()).ToDictionary(node => node["id"]!.ToString());

    public string ConflictChanges(Workflow saved)
    {
        var changes = new List<string>();
        if (saved.Name != Name)
            changes.Add($"Saved name: {saved.Name}{Environment.NewLine}Draft name: {Name}");

        var savedBindings = saved.ResourceBindings ?? new JsonObject();
        try
        {
            var local = WorkflowDraftEditor.Parse(ResourceBindings);
            var keys = savedBindings.Select(p => p.Key).Union(local.Select(p => p.Key)).Order();
            foreach (var key in keys.Where(key => savedBindings.ContainsKey(key) != local.ContainsKey(key)
                || !JsonNode.DeepEquals(savedBindings[key], local[key])))
            {
                changes.Add("Resource binding changed: " + key);
            }
        }
        catch (Exception error) when (error is System.Text.Json.JsonException or FormatException)
        {
            changes.Add("Draft resource bindings contain invalid JSON.");
        }

        try
        {
            var graph = WorkflowDraftEditor.Parse(Draft);
            if (!JsonNode.DeepEquals(saved.Draft, graph)) changes.Add(Changes(saved.Draft, graph));
        }
        catch (Exception error) when (error is System.Text.Json.JsonException or FormatException)
        {
            changes.Add("Draft definition contains invalid JSON.");
        }

        return changes.Count == 0 ? "The saved revision matches your draft." : string.Join(Environment.NewLine, changes);
    }

    public void UseRevision(bool keepLocalDraft)
    {
        if (Conflict is not { } latest) return;
        Current = latest;
        Conflict = null;
        UnknownDefinition = !SupportsGraph(latest.Draft);
        if (keepLocalDraft)
        {
            if (!CanEdit) Feedback = "Your local changes are preserved. This saved revision is read-only.";
            return;
        }
        Name = latest.Name;
        Draft = WorkflowDraftEditor.Show(latest.Draft);
        ResourceBindings = WorkflowDraftEditor.Show(latest.ResourceBindings ?? new JsonObject());
    }

    private async Task PersistDraftAsync(JsonObject graph, JsonObject bindings, CancellationToken token)
    {
        if (Current is null) return;
        try
        {
            var priorBindings = Current.ResourceBindings ?? new JsonObject();
            if (!JsonNode.DeepEquals(bindings, priorBindings))
                Current = await service.SaveDraftAsync(Current.Id, graph, bindings, Current.Revision, token);
            else if (!JsonNode.DeepEquals(graph, Current.Draft))
                Current = await service.SaveDraftAsync(Current.Id, graph, Current.Revision, token);
        }
        catch (Exception error) when (IsRevisionConflict(error))
        {
            Conflict = await service.GetAsync(Current.Id, token);
            throw new InvalidOperationException("The saved workflow changed. Review both revisions before saving.", error);
        }
    }

    private static bool IsRevisionConflict(Exception error) => error is
        GaiaApiException { StatusCode: HttpStatusCode.PreconditionFailed } or
        HttpRequestException { StatusCode: HttpStatusCode.PreconditionFailed };

    public async Task RetireAsync(WorkflowBinding binding, CancellationToken token)
    {
        EnsureEditable();
        if (Current is null) return;
        await service.RetireBindingAsync(Current.Id, binding.Id, token);
        Bindings = await service.BindingsAsync(Current.Id, token);
    }

    public async Task RerunAsync(CancellationToken token)
    {
        if (Active is not { } run) return;
        var rerun = await CommandAsync("rerun:" + run.Id, key => service.RerunAsync(run.Id, key, token));
        await ShowAcceptedRunAsync(rerun, token);
    }

    public async Task RepeatAsync(WorkflowStep step, string evidence, CancellationToken token)
    {
        if (Active is not { } run || string.IsNullOrWhiteSpace(evidence)) throw new InvalidOperationException("Enter evidence before repeating an operation.");
        await CommandAsync($"repeat:{run.Id}:{step.Id}:{evidence}", key => service.RepeatAsync(run.Id, step.Id, evidence, key, token));
        await InspectAsync(run.Id, token);
    }
}
