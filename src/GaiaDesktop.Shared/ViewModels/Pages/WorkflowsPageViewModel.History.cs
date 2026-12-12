using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Workflows;
using System.Globalization;
using System.Text.Json.Nodes;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed record WorkflowStepRow(WorkflowStep Step, string Title, string Kind, string State)
{
    // ListView automation may use the item's string when no explicit name is available.
    public override string ToString() => $"{Title}, {Kind}, {State}";
}

public sealed record WorkflowActivityRow(int Sequence, string Title, string Time, string EventType)
{
    public string EventReference => $"#{Sequence} · {EventType}";
}

public sealed partial class WorkflowsPageViewModel
{
    private string? inspectedOccurrence;
    private IReadOnlyList<WorkflowVersion> publishedVersions = [];

    [ObservableProperty]
    public partial IReadOnlyList<WorkflowStepRow> StepRows { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<WorkflowActivityRow> ActivityRows { get; private set; } = [];

    [ObservableProperty]
    public partial string ExecutionNotes { get; private set; } = "";

    public async Task OpenHistoryAsync(CancellationToken token)
    {
        if (Current is null) return;

        var load = workflowLoad;
        await LoadExecutionPageAsync(false, token);
        if (load != workflowLoad) return;

        var run = Active ?? (Executions.Count > 0 ? Executions[0] : null);
        if (run is null || run.WorkflowId != Current?.Id) return;

        var latest = await service.ExecutionAsync(run.Id, token);
        token.ThrowIfCancellationRequested();
        if (load == workflowLoad && latest.WorkflowId == Current?.Id)
            await InspectAsync(latest, token);
    }

    public WorkflowStepRow? SelectedStepRow
    {
        get => StepRows.FirstOrDefault(row => row.Step.Id == SelectedStep?.Id);
        set
        {
            // Rebinding the list while polling can transiently clear selection.
            if (value is null || value.Step.Id == SelectedStep?.Id || !StepRows.Contains(value)) return;

            inspectedOccurrence = value.Step.Id;
            SelectedStep = value.Step;
        }
    }

    public string ExecutionHeading => Active?.Status switch
    {
        "waiting" when Steps.Any(step => step is { Status: "waiting", Kind: "decision" }) => "Waiting for your decision",
        "completed" => "Run completed",
        "cancelled" => "Run cancelled",
        "failed" => "Run failed",
        { } status => Readable(status),
        _ => ""
    };

    public string ExecutionSummary
    {
        get
        {
            if (Steps.Count == 0) return "No steps recorded yet.";

            if (Steps.Count == 1) return "1 recorded step";
            var completed = Steps.Count(step => step.Status == "completed");
            return $"{completed} of {Steps.Count} recorded steps completed";
        }
    }

    public string ExecutionInput => WorkflowDraftEditor.Show(Active?.Input);
    public string ExecutionOutput => Active is { Output: null, Status: not ("completed" or "failed" or "cancelled") }
        ? "No output yet."
        : WorkflowDraftEditor.Show(Active?.Output);

    public static string RuntimeName(string profile) => profile switch
    {
        "native" => "Native",
        "temporal-cloud" => "Temporal Cloud",
        "temporal-self-hosted" => "Temporal self-hosted",
        _ => profile
    };

    public static string Readable(string value)
    {
        var words = value.Replace('.', ' ').Replace('_', ' ').Trim();
        return words.Length == 0 ? "" : char.ToUpperInvariant(words[0]) + words[1..];
    }

    private void ShowHistory(WorkflowExecution run, string? previousStepId)
    {
        // An edited draft may no longer have the labels that were executed.
        var definition = publishedVersions.FirstOrDefault(item => item.Version == run.Version)?.Definition;
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        if (definition?["nodes"] is JsonArray nodes)
        {
            foreach (var node in nodes.OfType<JsonObject>())
            {
                if (node["id"]?.ToString() is { } id && !string.IsNullOrWhiteSpace(node["label"]?.ToString()))
                    labels[id] = node["label"]!.ToString();
            }
        }

        StepRows = Steps.Select(step => ToRow(step, labels.GetValueOrDefault(step.NodeId))).ToArray();
        var previous = Steps.FirstOrDefault(step => step.Id == previousStepId);
        var pending = Steps.FirstOrDefault(step => step is { Status: "waiting", Kind: "decision" or "tool" or "device" });
        if (previous is null) inspectedOccurrence = null;
        var inspected = previous?.Id == inspectedOccurrence ? previous : null;
        SelectedStep = inspected ?? pending ?? previous ?? Steps.FirstOrDefault(step => step.Status != "needs_attention");
        OnPropertyChanged(nameof(SelectedStepRow));

        ActivityRows = events.Select(item => new WorkflowActivityRow(item.Sequence, DescribeEvent(item),
            item.CreatedAt.ToLocalTime().ToString("G", CultureInfo.CurrentCulture), item.Type)).ToArray();
        ExecutionNotes = DescribeRun(run);
    }

    private static WorkflowStepRow ToRow(WorkflowStep step, string? label)
    {
        var kind = Readable(step.Kind);
        var state = step.SupersededByOccurrenceId is null ? Readable(step.Status) : "Superseded";

        return new WorkflowStepRow(step, label ?? kind, label is null ? step.NodeId : kind, state);
    }

    private static string DescribeRun(WorkflowExecution run)
    {
        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(run.Reason)) notes.Add(run.Reason);
        if (run.Binding is { } source)
            notes.Add($"Trigger {source.SourceId} · delivery {source.EventId} · generation {source.Generation}");
        if (run.RerunOfExecutionId is { } original) notes.Add($"Rerun of {original}");
        if (run.HistoryPrunedAt.HasValue) notes.Add("Earlier history expired.");

        return string.Join(Environment.NewLine, notes);
    }

    private static string DescribeEvent(WorkflowEvent item) => item.Type switch
    {
        "execution.admitted" => "Run started",
        "step.wait" => "Step paused",
        "command.signal" => "Response received",
        "step.advance" when item.Payload is JsonObject data => data["outcome"]?.ToString() switch
        {
            "approve" => "Approved",
            "reject" => "Rejected",
            _ => "Step completed"
        },
        "step.advance" => "Step completed",
        "execution.completed" => "Run completed",
        "execution.failed" => "Run failed",
        "execution.cancelled" => "Run cancelled",
        _ => Readable(item.Type)
    };
}
