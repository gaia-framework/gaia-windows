using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Subagents;
using GaiaDesktop.Shared.Services.Media;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed record TeamKnowledgeItem(TeamKnowledge Finding)
{
    public string Title => $"{Finding.TaskKey} · {Finding.Key}";
    public string Source => $"Source run · {Finding.RootRunId}";
}

public sealed record TeamGraphNode(TeamTask Task, string Label, string Detail);

public sealed record TeamGraphLayer(string Name, IReadOnlyList<TeamGraphNode> Nodes);

public sealed partial class TeamWorkspaceItem(TeamArtifact artifact, string details, TeamAttempt? attempt,
    TeamArtifact? prior, IMediaService? media, CancellationToken token) : ObservableObject
{
    public TeamArtifact Artifact { get; } = artifact;
    public TeamAttempt? Attempt { get; } = attempt;
    public string Label => Attempt == null ? "" : $"Open attempt {Attempt.Attempt}";
    public string Details { get; } = details;
    public bool CanOpen => Attempt != null;
    public TeamArtifact? Prior { get; } = prior;
    public bool CanCompare => Prior != null;
    public bool CanReadFiles => media != null && Artifact.MediaIds is { Count: > 0 };

    [ObservableProperty]
    public partial string FileDetails { get; private set; } = "";

    [RelayCommand]
    private async Task ReadFilesAsync()
    {
        if (media == null || !CanReadFiles || token.IsCancellationRequested) return;
        List<string> files = [];
        foreach (var id in Artifact.MediaIds)
        {
            try
            {
                var file = await media.GetAsync(id, token);
                token.ThrowIfCancellationRequested();
                files.Add(file.Id == id && file.Status == "ready"
                    ? $"{file.FileName} · {file.MimeType} · {file.FileSize:N0} bytes" : "File unavailable");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception)
            {
                files.Add("File unavailable");
            }
        }
        FileDetails = string.Join(Environment.NewLine, files);
    }
}

public sealed partial class AgentTeamBoardViewModel
{
    [ObservableProperty]
    public partial bool Coordination { get; private set; }

    [ObservableProperty]
    public partial TeamTaskRules Rules { get; private set; } = new();

    public IReadOnlyList<TeamStrategy> Strategies { get; } = TeamStrategy.Choices;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeStrategy))]
    public partial TeamStrategy? Strategy { get; set; } = TeamStrategy.Choices[0];

    public bool CanChangeStrategy => Coordination && board?.Status == "active" && Strategy != null
        && Strategy.Key != (board.Strategy ?? "lead");

    public string StrategyHint
    {
        get
        {
            if (board == null || !Coordination) return "";
            var chosen = TeamStrategy.From(board.Strategy);
            return $"{chosen.Name} · {chosen.Description}";
        }
    }

    [RelayCommand]
    private Task ChangeStrategyAsync() => ExecuteAsync(async (id, token) =>
    {
        if (!CanChangeStrategy) return;
        var edit = new TeamEdit(board!.Revision) { Strategy = Strategy!.Key };
        await SendAsync(id, "team", "strategy", edit, (request, ct) => client.EditAsync(id, edit, request, ct), token);
        await ReadAsync(id, token);
    });

    private bool Pending(TeamTask task) => task.State is "review" or "blocked"
        || board?.Strategy == "supervised" && task.State == "ready";

    public IReadOnlyList<TeamGraphNode> PendingReviews => Tasks.Where(Pending).Select(task =>
        new TeamGraphNode(task, $"{task.Key} · {TeamLabels.State(task.State)}", task.Reason ?? task.Acceptance)).ToArray();

    public bool NeedsReview => Active && Tasks.Any(Pending);

    private bool modernDeployment;
    private bool SupportsSharedReads => modernDeployment && (board == null || board.CoordinationVersion >= 2);

    public bool HasKnowledge => board?.Knowledge is { Count: > 0 };

    public IReadOnlyList<TeamKnowledgeItem> Knowledge => board?.Knowledge?.Select(item => new TeamKnowledgeItem(item)).ToArray() ?? [];

    public bool HasSharedFindings => Tasks.Any(task => task.Findings is { Count: > 0 });

    public IReadOnlyList<TeamGraphNode> SharedFindings => Tasks.SelectMany(task =>
        (task.Findings ?? []).Select(finding => new TeamGraphNode(task,
            $"{task.Key} · {finding.Key}{ArtifactLabel(finding)}", finding.Text))).ToArray();

    public bool NoArtifacts => board?.Artifacts is not { Count: > 0 };

    public IReadOnlyList<TeamWorkspaceItem> Workspace => board?.Artifacts?
        .OrderByDescending(item => item.CreatedAt)
        .Select(item =>
        {
            var attempt = NoteAttempt(item.TaskKey, item.ChildRunId);
            var files = item.MediaIds is { Count: > 0 } ? $" · {item.MediaIds.Count} attached" : "";
            var prior = board.Artifacts.FirstOrDefault(row => row.Key == item.Key && row.TaskKey == item.TaskKey && row.Version == item.Version - 1);
            var source = attempt == null ? item.TaskKey : $"{item.TaskKey} · {WorkerName(attempt.SubagentId)} · Attempt {attempt.Attempt}";
            return new TeamWorkspaceItem(item, $"{item.Key} · v{item.Version} · {source} · {item.CreatedAt.LocalDateTime:g}{files}",
                attempt, prior, media, lifetime.Token);
        }).ToArray() ?? [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskGroups))]
    public partial bool GroupByStatus { get; set; }

    public IReadOnlyList<TeamGraphLayer> TaskGroups => GroupByStatus
        ? Tasks.GroupBy(task => task.State).Select(group =>
            new TeamGraphLayer($"{TeamLabels.State(group.Key)} ({group.Count()})",
                group.Select(ToNode).ToArray())).ToArray()
        : Graph;

    private TeamGraphNode ToNode(TeamTask task)
    {
        var role = RoleNameFor(task.Role);
        var description = task.DependsOn.Count == 0 ? role : $"After {string.Join(", ", task.DependsOn)} → {role}";
        if (AssignmentBlocker(task) is { } reason) description += Environment.NewLine + reason;
        return new(task, $"{task.Key} · {TeamLabels.State(task.State)}", description);
    }

    public IReadOnlyList<TeamGraphLayer> Graph
    {
        get
        {
            var result = new List<TeamGraphLayer>();
            var remaining = Tasks.ToDictionary(task => task.Key, StringComparer.Ordinal);
            while (remaining.Count > 0)
            {
                var current = remaining.Values.Where(task => !task.DependsOn.Any(remaining.ContainsKey)).ToArray();
                if (current.Length == 0) break;
                var nodes = current.Select(ToNode).ToArray();
                result.Add(new(result.Count == 0 ? "Starting tasks" : $"↓  Stage {result.Count + 1}", nodes));
                foreach (var task in current) remaining.Remove(task.Key);
            }
            return result;
        }
    }

    private string? AssignmentBlocker(TeamTask task)
    {
        if (task.State != "ready") return null;
        var worker = board?.Roles.FirstOrDefault(role => role.Key == task.Role)?.SubagentId;
        foreach (var other in Tasks)
        {
            if (task.IndependentReview == true && worker != null && task.DependsOn.Contains(other.Key)
                && other.Attempts.Any(attempt => attempt.SubagentId == worker))
                return $"Choose another role. This worker already worked on {other.Key}.";
            if (other.State == "assigned" && ResourceConflict(task, other) is { } resource)
                return $"Waiting for {other.Key} to release {resource}.";
        }
        return null;
    }

    // Local guidance only. The server grants and renews actual leases across runtimes.
    private static string? ResourceConflict(TeamTask task, TeamTask other)
    {
        var exclusive = other.Resources ?? [];
        var shared = other.ReadResources ?? [];
        return task.Resources?.FirstOrDefault(key => exclusive.Contains(key) || shared.Contains(key))
            ?? task.ReadResources?.FirstOrDefault(exclusive.Contains);
    }

    public string Requirements => SelectedTask is { } task ? DescribeRequirements(task) : "";

    private string DescribeRequirements(TeamTask task)
    {
        List<string> lines = [];
        AppendTaskRequirements(task, lines);

        if (task.MaxAttempts != null)
            lines.Add($"{task.Attempts.Count} of {task.MaxAttempts} attempts used");
        if (AssignmentBlocker(task) is { } blocker)
            lines.Add(blocker);
        if (!AttemptsRemaining && task.State is "blocked" or "ready")
            lines.Add("Attempt limit reached. This task cannot be reassigned.");

        return string.Join(Environment.NewLine, lines);
    }

    private static void AppendTaskRequirements(TeamTask task, List<string> lines)
    {
        if (task.ExpectedResult != null)
            lines.Add("Expected result · " + task.ExpectedResult);
        if (task.MaxRequests != null)
            lines.Add($"Model request limit · {task.MaxRequests}");
        if (task.ResultSchema is { } schema)
        {
            lines.Add("Structured result · " + string.Join(", ", schema.Properties.Select(pair =>
                $"{pair.Key} ({pair.Value.Type}{(schema.Required.Contains(pair.Key) ? ", required" : "")})")));
        }
        if (task.RequiredFindings is { Count: > 0 })
            lines.Add("Required findings · " + string.Join(", ", task.RequiredFindings));
        if (task.RequiredArtifacts is { Count: > 0 })
            lines.Add("Required artifacts · " + string.Join(", ", task.RequiredArtifacts));
        if (task.ReadResources is { Count: > 0 })
            lines.Add("Read-only resources · " + string.Join(", ", task.ReadResources));
        if (task.Resources is { Count: > 0 })
            lines.Add("Exclusive resources · " + string.Join(", ", task.Resources));
        if (task.IndependentReview == true)
            lines.Add("Requires a worker independent of the prerequisite tasks.");
    }

    private IEnumerable<TeamArtifact> AssignmentArtifacts() =>
        (board?.Artifacts ?? []).Where(item => item.TaskKey == SelectedTask?.Key && item.ChildRunId == LatestAttempt?.ChildRunId)
            .OrderByDescending(item => item.Version).DistinctBy(item => item.Key);

    private TeamFindingEditor FindingEditor()
    {
        var editor = new TeamFindingEditor(media, lifetime.Token);
        foreach (var item in AssignmentArtifacts())
            editor.Artifacts.Add(new(item.Key, $"{item.Title} · {item.Key} · v{item.Version}"));
        return editor;
    }

    private void ValidateEvidence(IReadOnlyList<TeamFinding> findings)
    {
        if (SelectedTask == null) return;
        var missingFindings = (SelectedTask.RequiredFindings ?? []).Except(findings.Select(item => item.Key)).ToArray();
        if (missingFindings.Length > 0)
            throw new InvalidOperationException("Add the required findings · " + string.Join(", ", missingFindings));
        var keys = findings.SelectMany(item => item.ArtifactKeys ?? []).ToArray();
        if (keys.Except(AssignmentArtifacts().Select(item => item.Key)).Any())
            throw new InvalidOperationException("Select only artifacts from the current attempt.");
        var missingArtifacts = (SelectedTask.RequiredArtifacts ?? []).Except(keys).ToArray();
        if (missingArtifacts.Length > 0)
            throw new InvalidOperationException("Attach the required artifacts · " + string.Join(", ", missingArtifacts));
    }

    private static string? OriginalRequirements(TeamAttempt attempt)
    {
        if (attempt.Requirements is not { } rules) return null;
        List<string> items = [];
        if (rules.ExpectedResult != null) items.Add("exact result " + rules.ExpectedResult);
        if (rules.ResultSchema is { } schema)
            items.Add("fields " + string.Join(", ", schema.Properties.Select(pair =>
                $"{pair.Key} ({pair.Value.Type}{(schema.Required.Contains(pair.Key) ? ", required" : "")})")));
        if (rules.RequiredFindings is { Count: > 0 }) items.Add("findings " + string.Join(", ", rules.RequiredFindings));
        if (rules.RequiredArtifacts is { Count: > 0 }) items.Add("artifacts " + string.Join(", ", rules.RequiredArtifacts));
        if (rules.ReadResources is { Count: > 0 }) items.Add("read-only resources " + string.Join(", ", rules.ReadResources));
        if (rules.Resources is { Count: > 0 }) items.Add("resources " + string.Join(", ", rules.Resources));
        if (rules.IndependentReview == true) items.Add("independent review");
        if (rules.MaxAttempts != null) items.Add($"attempt limit {rules.MaxAttempts}");
        if (rules.MaxRequests != null) items.Add($"request limit {rules.MaxRequests}");
        return items.Count == 0 ? null : "At assignment · " + string.Join(" · ", items);
    }

    private static string ArtifactLabel(TeamFinding finding)
    {
        if (finding.ArtifactVersions is { Count: > 0 } versions)
            return " · Artifacts: " + string.Join(", ", versions.Select(item => $"{item.Key} v{item.Version}"));
        return finding.ArtifactKeys is { Count: > 0 } keys ? " · Artifacts: " + string.Join(", ", keys) : "";
    }

    private static string ReplyContext(TeamNote note, TeamNote? original)
    {
        if (note.ReplyTo == null) return "";
        if (original == null) return "Earlier message unavailable";
        var preview = original.Text.Length <= 180 ? original.Text : original.Text[..179] + "…";
        return $"Reply to {original.From} · {preview}";
    }
}
