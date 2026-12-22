using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GaiaDesktop.Shared.ViewModels;

public sealed partial class RunInspectorViewModel
{
    private enum PageChange { Refresh, Older, Newer }

    private readonly Stack<string?> _previousPages = new();
    private string? _conversationId;
    private string? _before;

    [ObservableProperty]
    public partial bool ConversationAvailable { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial bool IsConversation { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOlder))]
    [NotifyPropertyChangedFor(nameof(HasNewer))]
    [NotifyPropertyChangedFor(nameof(HasPaging))]
    [NotifyPropertyChangedFor(nameof(CanPageOlder))]
    [NotifyPropertyChangedFor(nameof(CanPageNewer))]
    public partial ConversationInspectionView? Conversation { get; private set; }

    public string Title => IsConversation ? "Inspect conversation" : "Inspect run";

    public bool HasOlder => !string.IsNullOrWhiteSpace(Conversation?.NextBefore);

    public bool HasNewer => _previousPages.Count != 0;

    public bool HasPaging => HasOlder || HasNewer;

    public bool CanPageOlder => !IsBusy && HasOlder;

    public bool CanPageNewer => !IsBusy && HasNewer;

    public Task OpenConversationAsync(string id)
    {
        if (!Valid || !ConversationAvailable || string.IsNullOrWhiteSpace(id))
            return Task.CompletedTask;

        CancelPending();
        _previousPages.Clear();
        _history.Clear();
        Conversation = null;
        _conversationId = id;
        _before = null;
        ShowConversation();
        return LoadConversationAsync(null, PageChange.Refresh);
    }

    public Task InspectTurnAsync(string runId)
    {
        if (!Valid || !IsOpen || !IsConversation || IsBusy || string.IsNullOrWhiteSpace(runId) ||
            Conversation?.Turns.Any(turn => turn.RunId == runId) != true)
            return Task.CompletedTask;

        return NavigateAsync(runId);
    }

    private void ShowConversation()
    {
        _runId = null;
        CanGoBack = false;
        Snapshot = null;
        Notice = null;
        Error = null;
        IsConversation = true;
        IsOpen = true;
    }

    private void ClearConversation()
    {
        _conversationId = null;
        _before = null;
        _previousPages.Clear();
        Conversation = null;
        IsConversation = false;
    }

    [RelayCommand]
    private Task OlderAsync() => HasOlder ? LoadConversationAsync(Conversation!.NextBefore, PageChange.Older) : Task.CompletedTask;

    [RelayCommand]
    private Task NewerAsync() => _previousPages.TryPeek(out var cursor)
        ? LoadConversationAsync(cursor, PageChange.Newer) : Task.CompletedTask;

    private async Task LoadConversationAsync(string? cursor, PageChange change)
    {
        if (!Valid || !IsOpen || !IsConversation || IsBusy || _conversationId is not { } id)
            return;

        using var pending = BeginRequest();
        try
        {
            var data = await runs.GetConversationInspectionAsync(id, cursor, pending.Token);
            if (!IsCurrent(pending))
                return;

            if (data.ConversationId != id || data.Turns is not { Count: <= 100 } ||
                data.NextBefore != null && data.NextBefore == cursor)
                throw new InvalidDataException("Invalid conversation inspection.");

            var page = change switch
            {
                PageChange.Older => _previousPages.Count + 2,
                PageChange.Newer => _previousPages.Count,
                _ => _previousPages.Count + 1,
            };
            var snapshot = new ConversationInspectionView(data, page);

            if (change == PageChange.Older)
                _previousPages.Push(_before);
            else if (change == PageChange.Newer)
                _previousPages.Pop();

            _before = cursor;
            Conversation = snapshot;
        }
        catch (Exception)
        {
            if (IsCurrent(pending))
                Error = Conversation == null
                    ? "Conversation details are unavailable. Refresh to try again."
                    : "Couldn’t load the requested page. Your previous page is still here.";
        }
        finally
        {
            EndRequest(pending);
        }
    }
}
