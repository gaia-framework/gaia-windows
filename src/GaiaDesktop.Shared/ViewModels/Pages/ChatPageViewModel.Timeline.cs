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
        InsertPendingStatusRows(visible);

        // Preserve realized rows on ordinary appends and prepends. Only search
        // for a move when two retained rows actually changed relative order.
        var retained = visible.ToHashSet();
        if (!retained.Overlaps(_timelineMessages) && _timelineMessages.Count > 0)
            _timelineMessages.Clear();

        for (var i = _timelineMessages.Count - 1; i >= 0; i--)
        {
            if (!retained.Contains(_timelineMessages[i]))
                _timelineMessages.RemoveAt(i);
        }

        var mounted = _timelineMessages.ToHashSet();
        for (var index = 0; index < visible.Count; index++)
        {
            var message = visible[index];
            if (index < _timelineMessages.Count && ReferenceEquals(_timelineMessages[index], message))
                continue;

            if (mounted.Add(message))
                _timelineMessages.Insert(index, message);
            else
                _timelineMessages.Move(_timelineMessages.IndexOf(message), index);
        }
    }

    private void InsertPendingStatusRows(List<ChatMessageViewModel> visible)
    {
        foreach (var row in _pendingStatusMessages.Values.Reverse())
        {
            var triggerId = row.RunStatus?.TriggerMessageId;
            var trigger = string.IsNullOrEmpty(triggerId) ? -1 : visible.FindIndex(message => message.IsUser && message.Id == triggerId);
            if (trigger < 0) visible.Add(row);
            else visible.Insert(trigger + 1, row);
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
