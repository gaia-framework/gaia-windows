using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Subagents;
using GaiaDesktop.Shared.Services.Media;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed partial class TeamDependency(TeamTask task) : ObservableObject
{
    public TeamTask Task { get; } = task;
    public string Label => $"{Task.Key} · {TeamLabels.State(Task.State)}";

    [ObservableProperty]
    public partial bool Include { get; set; }
}

public sealed record TeamRoleChoice(TeamRole? Role, string Label)
{
    public static TeamRoleChoice New { get; } = new(null, "New role · fresh worker");
}

public sealed record TeamWorkerChoice(SubagentWorkerViewModel? Worker, string Label)
{
    public static TeamWorkerChoice New { get; } = new(null, "Start with a fresh worker");
}

public sealed partial class TeamMediaChoice(string id, string label) : ObservableObject
{
    public string Id { get; } = id;
    public string Label { get; } = label;

    [ObservableProperty]
    public partial bool Include { get; set; }
}

public sealed partial class TeamFindingEditor(IMediaService? media, CancellationToken lifetime) : ObservableObject
{
    private string? cursor;

    [ObservableProperty]
    public partial string Key { get; set; } = "";

    [ObservableProperty]
    public partial string Text { get; set; } = "";

    [ObservableProperty]
    public partial bool CanBrowse { get; private set; } = media != null;

    [ObservableProperty]
    public partial string BrowseLabel { get; private set; } = "Attach from Media Library";

    [ObservableProperty]
    public partial string MediaNotice { get; private set; } = "";

    public ObservableCollection<TeamMediaChoice> Media { get; } = [];

    public ObservableCollection<TeamMediaChoice> Artifacts { get; } = [];

    public bool HasArtifacts => Artifacts.Count > 0;

    internal string[]? SelectedArtifacts()
    {
        var keys = Artifacts.Where(option => option.Include).Select(option => option.Id).ToArray();
        if (keys.Length > 4) throw new InvalidOperationException("Choose up to four artifacts per finding.");
        return keys.Length == 0 ? null : keys;
    }

    [RelayCommand]
    private async Task BrowseMediaAsync()
    {
        if (media == null || !CanBrowse || lifetime.IsCancellationRequested) return;
        try
        {
            var page = await media.ListAsync(new() { Cursor = cursor, Limit = 24 }, lifetime);
            lifetime.ThrowIfCancellationRequested();
            foreach (var item in page.Items)
            {
                if (item.Status != "ready" || string.IsNullOrWhiteSpace(item.Id) || Media.Any(option => option.Id == item.Id))
                    continue;
                var name = string.IsNullOrWhiteSpace(item.FileName) ? item.Type : item.FileName;
                Media.Add(new(item.Id, $"{name} · {item.FileSizeLabel} · {item.CreatedAt.LocalDateTime:g}"));
            }
            cursor = page.NextCursor;
            CanBrowse = !string.IsNullOrEmpty(cursor);
            BrowseLabel = "Show more files";
            MediaNotice = Media.Count == 0 ? "No ready files found." : "Select up to four files to share with this finding.";
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // The board no longer needs the media list after disposal.
        }
        catch (Exception)
        {
            MediaNotice = "Couldn’t load your Media Library. Try again or publish without files.";
        }
    }

    internal string[]? SelectedFiles()
    {
        var ids = Media.Where(option => option.Include).Select(option => option.Id).ToArray();
        if (ids.Length > 4) throw new InvalidOperationException("Choose up to four files per finding.");
        return ids.Length == 0 ? null : ids;
    }
}

public sealed partial class AgentTeamBoardViewModel
{
    private TeamLimits? limits;
    private bool messagingAvailable;
    private string freshKey = FreshKey();

    public ObservableCollection<TeamFindingEditor> AdditionalFindings { get; } = [];

    [ObservableProperty]
    public partial TeamFindingEditor? SummaryFinding { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<TeamAssistantOption> Assistants { get; private set; } = [TeamAssistantOption.Default];

    [ObservableProperty]
    public partial TeamAssistantOption? Assistant { get; set; } = TeamAssistantOption.Default;

    [ObservableProperty]
    public partial IReadOnlyList<TeamDependency> Dependencies { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<TeamWorkerChoice> WorkerOptions { get; private set; } = [TeamWorkerChoice.New];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChooseAssistant))]
    public partial TeamWorkerChoice? Assignment { get; set; } = TeamWorkerChoice.New;

    [ObservableProperty]
    public partial IReadOnlyList<TeamRoleChoice> RoleOptions { get; private set; } = [TeamRoleChoice.New];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewRole))]
    public partial TeamRoleChoice? Role { get; set; } = TeamRoleChoice.New;

    public bool NewRole => Role?.Role == null;

    public bool CanChooseAssistant => Assignment?.Worker == null;

    public bool Adding => editing == null;

    public bool CanAdd => Active && (EffectiveLimits == null || Tasks.Count < EffectiveLimits.MaxTasks);

    private TeamLimits? EffectiveLimits => board?.Limits ?? limits;

    public string LimitSummary => EffectiveLimits is { } cap
        ? $"{Tasks.Count} of {cap.MaxTasks} tasks · {Tasks.Sum(item => item.DependsOn.Count)} of {cap.MaxDependencies} dependencies · {cap.MaxAttempts} attempts per task"
        : "";

    public string EditorLabel
    {
        get
        {
            if (!Adding)
                return $"Edit {TaskKey}";

            if (CanPlan)
                return "Start a plan";

            return "New task";
        }
    }

    private static string FreshKey() => $"fresh_{Guid.NewGuid():N}";

    private void UpdateOptions()
    {
        var roleKey = Role?.Role?.Key;
        var chosen = Dependencies.Where(item => item.Include).Select(item => item.Task.Key).ToHashSet();
        var assigned = Assignment?.Worker;
        var available = (board?.Roles ?? []).Select(role => new TeamRoleChoice(role,
            $"{role.Name} · {(role.SubagentId == null ? "new worker" : WorkerName(role.SubagentId))}"));
        RoleOptions = board?.StrictRoles == true ? [.. available] : [TeamRoleChoice.New, .. available];
        Role = RoleOptions.FirstOrDefault(item => item.Role?.Key == roleKey) ?? (RoleOptions.Count == 0 ? null : RoleOptions[0]);
        WorkerOptions = [TeamWorkerChoice.New, .. Workers.Where(worker => worker.CanAcceptInstructions && !worker.HasCurrentWork)
            .Select(worker => new TeamWorkerChoice(worker, $"{worker.DisplayName} · {worker.ProviderModelLabel}"))];
        Assignment = WorkerOptions.FirstOrDefault(item => item.Worker == assigned) ?? TeamWorkerChoice.New;
        OnPropertyChanged(nameof(Role));
        OnPropertyChanged(nameof(Assignment));
        OnPropertyChanged(nameof(Assistant));
        Dependencies = Tasks.Where(item => item.Key != editing?.Key).Select(task =>
            new TeamDependency(task) { Include = chosen.Contains(task.Key) }).ToArray();
        Messaging = EffectiveLimits?.Messaging ?? messagingAvailable;
        foreach (var name in new[] { nameof(Adding), nameof(EditorLabel), nameof(CanAdd), nameof(LimitSummary) })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private void EditTask()
    {
        if (!CanEdit || SelectedTask is not { } task) return;
        ClearEditor();
        editing = (board!.Revision, task.Key);
        TaskKey = task.Key;
        Instructions = task.Instructions;
        Acceptance = task.Acceptance;
        AllowMessages = task.AllowMessages;
        Rules = TeamTaskRules.From(new(task.Key, task.Role, task.Instructions, task.Acceptance, task.DependsOn)
        {
            ExpectedResult = task.ExpectedResult,
            ResultSchema = task.ResultSchema,
            MaxRequests = task.MaxRequests,
            RequiredFindings = task.RequiredFindings,
            RequiredArtifacts = task.RequiredArtifacts,
            Resources = task.Resources,
            ReadResources = task.ReadResources,
            MaxAttempts = task.MaxAttempts,
            IndependentReview = task.IndependentReview
        }, task.Attempts.Count > 0, SupportsSharedReads);
        UpdateOptions();
        Role = RoleOptions.Single(item => item.Role?.Key == task.Role);
        foreach (var item in Dependencies) item.Include = task.DependsOn.Contains(item.Task.Key);
    }

    [RelayCommand]
    private void FollowUp()
    {
        if (!CanAdd || SelectedTask is not { } task) return;
        ClearEditor();
        Role = RoleOptions.Single(item => item.Role?.Key == task.Role);
        if (task.State == "accepted")
            Dependencies.Single(item => item.Task.Key == task.Key).Include = true;
        Notice = "Follow-ups reuse this role and its worker’s history. Choose a new role for an independent review.";
    }

    [RelayCommand]
    private void ClearEditor()
    {
        editing = null;
        freshKey = FreshKey();
        TaskKey = RoleName = Instructions = Acceptance = "";
        AllowMessages = false;
        Rules = new() { SupportsSharedReads = SupportsSharedReads };
        Assignment = TeamWorkerChoice.New;
        Role = TeamRoleChoice.New;
        Assistant = TeamAssistantOption.Default;
        Dependencies = [];
        if (board == null) Objective = "";
        UpdateOptions();
    }

    private string[] ReadDependencies(string key)
    {
        var selected = Dependencies.Where(item => item.Include).Select(item => item.Task.Key).ToArray();
        var count = selected.Length + Tasks.Where(item => item.Key != key).Sum(item => item.DependsOn.Count);
        if (EffectiveLimits != null && count > EffectiveLimits.MaxDependencies)
            throw new InvalidOperationException($"This plan allows up to {EffectiveLimits.MaxDependencies} dependencies.");
        var seen = new HashSet<string>();
        var pendingKeys = new Stack<string>(selected);
        while (pendingKeys.TryPop(out var next))
        {
            if (key == next) throw new InvalidOperationException("These prerequisites would create a cycle. Choose another task.");
            if (seen.Add(next))
                foreach (var dependency in Tasks.Single(task => task.Key == next).DependsOn) pendingKeys.Push(dependency);
        }
        return selected;
    }

    [RelayCommand]
    private Task SaveTaskAsync() => ExecuteAsync(async (id, token) =>
    {
        var key = ValidateTaskKey();
        var existing = Role?.Role;
        var binding = ResolveTaskRole(existing, key);
        var task = BuildTask(key, binding);
        if (board == null)
        {
            var plan = new TeamPlan(Objective.Trim(), [binding], [task]) { Strategy = Coordination ? Strategy?.Key : null };
            await SendAsync(id, key, "plan", plan, (request, ct) => client.PlanAsync(id, plan, request, ct), token);
        }
        else
        {
            var edit = new TeamEdit(board.Revision, existing == null ? [binding] : null, [task]);
            await SendAsync(id, key, "edit", edit, (request, ct) => client.EditAsync(id, edit, request, ct), token);
        }
        ClearEditor();
        await ReadAsync(id, token, key);
    });

    private TeamRole ResolveTaskRole(TeamRole? existing, string key)
    {
        if (board?.StrictRoles == true && existing == null)
            throw new InvalidOperationException("Choose a role from the saved team.");
        return existing ?? new TeamRole(freshKey, string.IsNullOrWhiteSpace(RoleName) ? key : RoleName.Trim(),
            CanChooseAssistant ? Assistant?.Id : null, Assignment?.Worker?.Id);
    }

    private TeamTaskSpec BuildTask(string key, TeamRole binding)
    {
        var task = new TeamTaskSpec(key, binding.Key, Instructions.Trim(), Acceptance.Trim(),
            ReadDependencies(key), AllowMessages && Messaging);
        if (Coordination) task = Rules.Apply(task, EffectiveLimits);
        if (task.IndependentReview == true && Tasks.Any(item => task.DependsOn.Contains(item.Key) && item.Role == task.Role))
            throw new InvalidOperationException("Choose a different role from the prerequisites for independent review.");

        return task;
    }

    private string ValidateTaskKey()
    {
        if (!Active || string.IsNullOrWhiteSpace(Objective) || string.IsNullOrWhiteSpace(Instructions)
            || string.IsNullOrWhiteSpace(Acceptance))
            throw new InvalidOperationException("Enter an objective, instructions and acceptance criteria.");
        var key = TaskKey.Trim();
        if (!TeamRoleEditor.ValidKey(key)) throw new InvalidOperationException(
            "Start the task key with a letter. Use letters, numbers, underscores or hyphens.");
        if (editing is { } draft && (draft.Key != key || draft.Revision != board?.Revision))
            throw new InvalidOperationException("The plan changed. Reopen the task before editing it.");
        if (Adding && !CanAdd) throw new InvalidOperationException("This plan reached the task limit.");
        if (Adding && Tasks.Any(item => item.Key == key))
            throw new InvalidOperationException("That key is in use. Choose another key or select Edit task.");

        return key;
    }

    [RelayCommand]
    private void AddFinding()
    {
        if (!CanAccept) return;
        if (AdditionalFindings.Count >= 4)
        {
            Notice = "Share up to four findings per task.";
            return;
        }
        AdditionalFindings.Add(FindingEditor());
    }

    private List<TeamFinding>? ReadFindings()
    {
        var findings = new List<TeamFinding>();
        var files = SummaryFinding?.SelectedFiles();
        var artifacts = SummaryFinding?.SelectedArtifacts();
        if (!string.IsNullOrWhiteSpace(Finding))
            findings.Add(new("summary", Finding.Trim(), files) { ArtifactKeys = artifacts });
        else if (files != null || artifacts != null)
            throw new InvalidOperationException("Add a finding to describe the files or artifacts you selected.");
        foreach (var item in AdditionalFindings)
        {
            var key = item.Key.Trim();
            if (string.IsNullOrWhiteSpace(item.Text) && SelectedTask?.RequiredFindings?.Contains(key) == true)
                throw new InvalidOperationException($"Describe the required finding ‘{key}’ before accepting.");
            if (!TeamRoleEditor.ValidKey(key) || string.IsNullOrWhiteSpace(item.Text))
                throw new InvalidOperationException("Give each finding a short key starting with a letter and a description.");
            if (findings.Any(entry => string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Use a different key for each finding. The first finding uses ‘summary’.");
            findings.Add(new(key, item.Text.Trim(), item.SelectedFiles()) { ArtifactKeys = item.SelectedArtifacts() });
        }
        if (findings.Count > 4) throw new InvalidOperationException("Share up to four findings per task.");
        ValidateEvidence(findings);
        return findings.Count == 0 ? null : findings;
    }
}
