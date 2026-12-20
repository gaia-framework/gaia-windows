using System.Collections.ObjectModel;
using System.ComponentModel;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    private readonly ObservableCollection<ChatMessageViewModel> _timelineMessages = [];
    private readonly HashSet<ChatMessageViewModel> _timelineSubscriptions = [];
    private ReadOnlyObservableCollection<ChatMessageViewModel>? _timelineView;

    public ReadOnlyObservableCollection<ChatMessageViewModel> TimelineMessages =>
        _timelineView ??= new(_timelineMessages);

    private void SynchronizeTimelineMessages()
    {
        var current = Messages.ToHashSet();
        foreach (var removed in _timelineSubscriptions.Where(message => !current.Contains(message)).ToList())
        {
            removed.PropertyChanged -= TimelineMessage_PropertyChanged;
            _timelineSubscriptions.Remove(removed);
        }
        foreach (var message in current)
        {
            if (_timelineSubscriptions.Add(message)) message.PropertyChanged += TimelineMessage_PropertyChanged;
        }

        InteractiveAnswerViewModel.Link(Messages);
        RefreshRunStatusRows();
    }

    private void UpdateVisibleTimeline()
    {
        UpdateCompanionAnchor();
        // Hidden approvals retain callback identity in Messages, but own no ListView item or layout slot.
        var visible = AddSubagentsToTimeline(Messages.Where(message => message.IsTimelineVisible).ToList());
        foreach (var row in _pendingStatusMessages.Values.Reverse())
        {
            var triggerId = row.RunStatus?.TriggerMessageId;
            var trigger = string.IsNullOrEmpty(triggerId) ? -1 : visible.FindIndex(message => message.IsUser && message.Id == triggerId);
            if (trigger < 0) visible.Add(row);
            else visible.Insert(trigger + 1, row);
        }

        foreach (var hidden in _timelineMessages.Where(message => !visible.Contains(message)).ToList())
            _timelineMessages.Remove(hidden);
        for (var index = 0; index < visible.Count; index++)
        {
            var message = visible[index];
            if (index < _timelineMessages.Count && ReferenceEquals(_timelineMessages[index], message)) continue;
            var previousIndex = _timelineMessages.IndexOf(message);
            if (previousIndex >= 0) _timelineMessages.Move(previousIndex, index);
            else _timelineMessages.Insert(index, message);
        }
    }

    private void TimelineMessage_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ChatMessageViewModel.Answers)) InteractiveAnswerViewModel.Link(Messages);
        if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName is nameof(ChatMessageViewModel.IsTimelineVisible)
            or nameof(ChatMessageViewModel.SourceRunId) or nameof(ChatMessageViewModel.Content)
            or nameof(ToolApprovalMessageViewModel.CanSubmitDecision))
            SynchronizeTimelineMessages();
    }

    private void DetachTimelineMessages()
    {
        foreach (var message in _timelineSubscriptions) message.PropertyChanged -= TimelineMessage_PropertyChanged;
        _timelineSubscriptions.Clear();
    }
}
