using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed class SubagentActivityMessageViewModel : ChatMessageViewModel
{
    private readonly HashSet<SubagentWorkerViewModel> _tracked = [];
    public SubagentActivityMessageViewModel(string parentRunId)
    {
        ParentRunId = parentRunId;
        Workers.CollectionChanged += WorkersChanged;
    }
    public string ParentRunId { get; }

    public TeamParent? Team { get; private set; }

    public void SetTeam(TeamParent? team)
    {
        Team = team;
        OnPropertyChanged(nameof(Heading));
    }
    public string? ResultMessageId { get; set; }
    public string? TriggerMessageId { get; set; }
    private string _parentTitle = "Parent task";
    private string _parentStatus = "";
    private DateTimeOffset? _delegatedAt;
    public string ParentTitle => _parentTitle;
    public string ParentStatus => _parentStatus;
    public string ParentSummary => string.Join(" · ", new[] { _parentStatus, _delegatedAt?.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture) }.Where(value => !string.IsNullOrWhiteSpace(value)));
    public int ActiveCount => Workers.Count(worker => worker.TaskStatusLabel is "Working" or "Queued" or "Needs approval" or "Confirming decision" or "Closing" or "Stopping" or "Waiting");
    public int ApprovalCount => Workers.Count(worker => worker.TaskStatusLabel == "Needs approval");
    public void UpdateParent(string? title, string status, DateTimeOffset? delegatedAt)
    {
        var text = string.Join(" ", (title ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length > 100)
            _parentTitle = text[..100] + "…";
        else if (text.Length > 0)
            _parentTitle = text;
        else
            _parentTitle = $"Parent task {ParentRunId[..Math.Min(8, ParentRunId.Length)]}";
        _parentStatus = status;
        _delegatedAt = delegatedAt;
        OnPropertyChanged(nameof(ParentTitle));
        OnPropertyChanged(nameof(ParentSummary));
    }
    public string Heading
    {
        get
        {
            if (Team != null) return $"Agent team · {TeamLabels.State(Team.Status)}";
            var active = ActiveCount;
            return active > 0 ? $"Subagents · {active} active" : $"Subagents · {Workers.Count} shown";
        }
    }
    public ObservableCollection<SubagentWorkerViewModel> Workers { get; } = [];

    private void WorkersChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        foreach (var removed in _tracked.Where(worker => !Workers.Contains(worker)).ToList())
        { removed.PropertyChanged -= WorkerChanged; _tracked.Remove(removed); }
        foreach (var worker in Workers.Where(worker => !_tracked.Contains(worker)))
        { worker.PropertyChanged += WorkerChanged; _tracked.Add(worker); }
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(ApprovalCount));
    }
    private void WorkerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(SubagentWorkerViewModel.StatusLabel) or nameof(SubagentWorkerViewModel.TaskStatusLabel))) return;
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(ApprovalCount));
    }
}
