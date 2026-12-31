using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Models.Settings;
using System.Net;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    // The cursors belong to their page edges. Dropping a page restores the cursor
    // from its remaining neighbor, even when the byte budget shortened the page.
    private sealed record Slice(string[] Ids, string? Older, string? Newer, bool AtLatest, long? Latest);

    private readonly List<Slice> _slices = [];
    private int _historyVersion;
    private bool _historicalAnchor;
    private long? _legacyBoundary;
    private bool _newMessages;

    public bool LoadingHistory
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
                OnPropertyChanged(nameof(HistoryAvailable));
        }
    }

    public bool HistoryAvailable => !LoadingHistory;
    public bool HasOlderMessages => _slices.FirstOrDefault()?.Older != null;
    public bool HasNewerMessages => _slices.LastOrDefault()?.Newer != null;
    public bool ShowJumpToLatest => _historicalAnchor || _newMessages || _slices.LastOrDefault()?.AtLatest == false;
    public string JumpLabel => _newMessages ? "New messages · Jump to latest" : "Jump to latest to reply";

    private bool ReadyToReply()
    {
        if (LoadingHistory)
        {
            _inAppNotificationService.Display("Wait for the messages to load, then try again.");
            return false;
        }

        if (!ShowJumpToLatest)
            return true;

        _inAppNotificationService.Display("Jump to latest before replying or starting a call. Your draft is still here.");
        return false;
    }

    public async Task RefreshVisibleMediaAsync(ChatMessageViewModel row, CancellationToken token)
    {
        var context = _approvalContextVersion;
        foreach (var item in row.Content.ToArray())
        {
            if (token.IsCancellationRequested || _isDisposed || context != _approvalContextVersion)
                return;

            if (string.IsNullOrWhiteSpace(item.MediaId) ||
                (item.DeliveryUri != null && item.UrlExpiresAt > DateTimeOffset.UtcNow.AddSeconds(30)))
                continue;

            try
            {
                var media = await _mediaService.GetAsync(item.MediaId, token);
                if (token.IsCancellationRequested || context != _approvalContextVersion || _isDisposed)
                    return;

                item.Url = media.SignedUrl;
                item.UrlExpiresAt = media.SignedUrlExpiresAt;
            }
            catch (Exception)
            {
                // Recycled rows are cancelled. Visible controls retain delivery retry.
            }
        }
    }

    private void ResetHistory()
    {
        _historyVersion++;
        _slices.Clear();
        _historicalAnchor = false;
        _legacyBoundary = null;
        _newMessages = false;
        LoadingHistory = false;
        NotifyHistory();
    }

    private void NotifyHistory()
    {
        OnPropertyChanged(nameof(HasOlderMessages));
        OnPropertyChanged(nameof(HasNewerMessages));
        OnPropertyChanged(nameof(ShowJumpToLatest));
        OnPropertyChanged(nameof(JumpLabel));
    }

    private void ObserveSummary()
    {
        var pending = HasUnloadedMessages();
        if (_newMessages == pending)
            return;

        _newMessages = pending;
        NotifyHistory();
    }

    // A summary can arrive before the saved live reply or while a page is loading.
    // At the tail, an already-rendered reply should not require another full refresh.
    private bool HasUnloadedMessages() => _slices.LastOrDefault() is { } last &&
        CurrentConversation.LatestMessageSequence is long latest && latest > (last.Latest ?? 0) &&
        (!last.AtLatest || !Messages.Any(row => row.PersistedSequence == latest && !row.IsTransientRunMessage));

    private bool CurrentScope(int context, int version, string id, long? generation, string? endpoint) =>
        !_isDisposed && context == _approvalContextVersion && version == _historyVersion && CurrentConversation.Id == id &&
        generation == _chatAuthorization?.AuthorizationGeneration && endpoint == _chatEndpoint?.ApiBaseUrl;

    private async Task<List<ChatMessage>> ReadLatestAsync(string id)
    {
        if (CurrentConversation.MessagePagingSupported == true)
            return (await _conversationService.GetMessagePageAsync(id, new(IncludeIntermediate: true), _approvalContextCts.Token)).Messages;

        return await _conversationService.GetMessagesByConversationIdAsync(id, true);
    }

    private async Task<bool> LoadHistoryAsync(string? anchor)
    {
        ResetHistory();
        _historicalAnchor = anchor != null;
        if (CurrentConversation.MessagePagingSupported == true)
        {
            try
            {
                return await LoadWindowAsync(new(AroundMessageId: anchor, IncludeIntermediate: true), null);
            }
            catch (GaiaApiException error) when (anchor == null &&
                (error.StatusCode == HttpStatusCode.MethodNotAllowed ||
                error.StatusCode == HttpStatusCode.NotFound && error.Code is "route_not_found" or "message_paging_unsupported"))
            {
                // Only a verified missing route permits an unbounded compatibility read.
                CurrentConversation.UpdateFromDto(new() { MessagePagingSupported = false });
            }
        }

        if (CurrentConversation.Id is not { Length: > 0 } id)
            return false;

        var context = _approvalContextVersion;
        var version = _historyVersion;
        var generation = _chatAuthorization?.AuthorizationGeneration;
        var endpoint = _chatEndpoint?.ApiBaseUrl;
        var latest = CurrentConversation.LatestMessageSequence;
        var messages = await _conversationService.GetMessagesByConversationIdAsync(id, true);
        if (!CurrentScope(context, version, id, generation, endpoint))
            return false;

        _legacyBoundary = latest;
        Messages = new(messages.Select(BuildHistoryRow));
        NotifyHistory();
        return true;
    }

    private ChatMessageViewModel BuildHistoryRow(ChatMessage message)
    {
        var dto = ChatMessageDto.FromChatMessage(message);
        if (!_userSettingsService.Get<bool>(UserSettings.ShowIntermediateMessages))
            dto.Content = dto.Content.Where(item => item.Type != "intermediate_text" || item.IsSubagentProgressUpdate).ToList();
        dto.ConversationSources = VisibleSources(dto.ConversationSources);
        return _chatMessageViewModelFactory.CreateViewModelFromDto(dto);
    }

    public Task<bool> LoadOlderAsync(string? visibleId = null) =>
        _slices.FirstOrDefault()?.Older is { } cursor
            ? ChangeWindowAsync(new(Before: cursor, IncludeIntermediate: true), visibleId)
            : Task.FromResult(false);

    public Task<bool> LoadNewerAsync(string? visibleId = null) =>
        _slices.LastOrDefault()?.Newer is { } cursor
            ? ChangeWindowAsync(new(After: cursor, IncludeIntermediate: true), visibleId)
            : Task.FromResult(false);

    public async Task<bool> JumpToLatestAsync()
    {
        if (CurrentConversation.MessagePagingSupported != true)
        {
            _historicalAnchor = false;
            NotifyHistory();
            return true;
        }

        return await ChangeWindowAsync(new(IncludeIntermediate: true), null);
    }

    private async Task<bool> ChangeWindowAsync(MessagePageRequest request, string? visibleId)
    {
        try
        {
            if (!await LoadWindowAsync(request, visibleId))
                return false;

            ReconcileLoadedToolInvocations();
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception)
        {
            if (!_isDisposed)
                _inAppNotificationService.Display("Couldn’t load messages. Try again.");
            return false;
        }
    }

    private async Task<bool> LoadWindowAsync(MessagePageRequest request, string? visibleId)
    {
        if (LoadingHistory || CurrentConversation.Id is not { Length: > 0 } id)
            return false;

        var context = _approvalContextVersion;
        var version = ++_historyVersion;
        var generation = _chatAuthorization?.AuthorizationGeneration;
        var endpoint = _chatEndpoint?.ApiBaseUrl;
        var token = _approvalContextCts.Token;
        bool Current() => CurrentScope(context, version, id, generation, endpoint);

        LoadingHistory = true;
        try
        {
            MessagePage page;
            try
            {
                page = await _conversationService.GetMessagePageAsync(id, request, token);
            }
            catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict &&
                (request.Before != null || request.After != null) && Current())
            {
                // A late voice turn or deletion changed ordering. Re-anchor once by ID.
                var fallback = request.Before != null ? _slices[0].Ids.FirstOrDefault() : _slices[^1].Ids.LastOrDefault();
                request = new(AroundMessageId: visibleId ?? fallback, IncludeIntermediate: true);
                page = await _conversationService.GetMessagePageAsync(id, request, token);
            }

            if (!Current())
                return false;

            MergeWindow(page, request);
            return true;
        }
        catch (Exception) when (!Current())
        {
            return false;
        }
        catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            ResetHistory();
            Messages.Clear();
            throw;
        }
        finally
        {
            if (version == _historyVersion)
                LoadingHistory = false;
        }
    }

    private void MergeWindow(MessagePage page, MessagePageRequest request)
    {
        var first = _slices.Count == 0;
        var reset = request.Before == null && request.After == null;
        var incoming = page.Messages.DistinctBy(m => m.Id).ToDictionary(m => m.Id);
        var next = new Slice(incoming.Keys.ToArray(), page.OlderCursor, page.NewerCursor, page.AtLatest, page.LatestMessageSequence);
        InsertHistorySlice(request, reset, next);

        var active = first ? null : Messages.ElementAtOrDefault(newMessageIndex);
        var existing = HistoryRowsById(first);
        var visible = new List<ChatMessageViewModel>();
        var included = new HashSet<string>();
        foreach (var key in _slices.SelectMany(slice => slice.Ids))
        {
            if (!included.Add(key))
                continue;

            if (existing.TryGetValue(key, out var row) && (!incoming.ContainsKey(key) || IsProtectedHistoryRow(row)))
                visible.Add(row);
            else if (incoming.TryGetValue(key, out var message))
                visible.Add(BuildHistoryRow(message));
        }

        if (!first)
        {
            // Retain command identities, captured audio and in-flight local placeholders.
            foreach (var row in Messages.Where(row => !included.Contains(row.Id) && IsProtectedHistoryRow(row)))
            {
                visible.Add(row);
            }
        }

        Messages = new(visible);
        if (active != null)
            newMessageIndex = visible.IndexOf(active);
        _newMessages = HasUnloadedMessages();
        NotifyHistory();
    }

    private Dictionary<string, ChatMessageViewModel> HistoryRowsById(bool first)
    {
        return first ? [] : Messages.Where(row => !string.IsNullOrEmpty(row.Id)).DistinctBy(row => row.Id)
            .ToDictionary(row => row.Id);
    }

    private bool IsProtectedHistoryRow(ChatMessageViewModel row) => row.IsTransientRunMessage || row.IsStreamingText || row.IsAwaitingResponse ||
        row is ToolApprovalMessageViewModel || row.Content.Any(item => item.HasPendingApprovalPending) ||
        (row == _activeRunAssistantMessage && HasActiveRun) ||
        (HasActiveRun && row.IsUser && row.Id.Length == 0) || (IsRealtimeCallActive && liveMessagePositions.ContainsKey(row.Id));

    private void InsertHistorySlice(MessagePageRequest request, bool reset, Slice next)
    {
        if (reset)
        {
            _slices.Clear();
            _historicalAnchor = request.AroundMessageId != null;
            _newMessages = false;
        }

        var older = request.Before != null;
        _slices.Insert(older ? 0 : _slices.Count, next);
        if (_slices.Count > 4)
            _slices.RemoveAt(older ? _slices.Count - 1 : 0);
    }

    public Task ObserveVisibleMessageAsync(ChatMessageViewModel row)
    {
        if (!IsRunStatusViewVisible || LoadingHistory || ShowJumpToLatest || row.ConversationId != CurrentConversation.Id ||
            string.IsNullOrEmpty(row.Id) || !Messages.Contains(row) || row.IsTransientRunMessage)
            return Task.CompletedTask;

        var boundary = row.PersistedSequence;
        if (boundary == null && _slices.Count == 0 && row == Messages.LastOrDefault())
            boundary = _legacyBoundary;

        if (boundary == null || boundary <= (CurrentConversation.LastReadMessageSequence ?? 0))
            return Task.CompletedTask;
        return MarkConversationReadIfNeededAsync(boundary.Value);
    }

    // A page or voice result may have left the server before a local privacy change.
    // Recheck the display boundary when the result reaches this view.
    private bool _recallDisabled;
    private readonly Dictionary<string, SourceRestriction> _unavailableSources = [];

    private readonly record struct SourceRestriction(long? SummaryVersion, bool Deleted = false);

    private void UpdateSourcePrivacy(string id, bool fresh, long? version)
    {
        // A stale or unversioned summary cannot override a known restriction.
        if (_unavailableSources.TryGetValue(id, out var restriction)
            && (restriction.Deleted || restriction.SummaryVersion is long blockedAt && !(version > blockedAt)))
            return;

        if (fresh)
        {
            _unavailableSources[id] = new(version);
            ForgetSources(id);
        }
        else
        {
            _unavailableSources.Remove(id);
        }
    }

    private bool CanShowSources => !_recallDisabled && CurrentConversation.Fresh != true;

    private ConversationSource[]? VisibleSources(ConversationSource[]? sources)
    {
        if (!CanShowSources || sources == null)
            return null;

        return _unavailableSources.Count == 0
            ? sources
            : sources.Where(source => !_unavailableSources.ContainsKey(source.ConversationId)).ToArray();
    }

    private void OnRecallAvailabilityChanged(object? sender, bool enabled)
    {
        _recallDisabled = !enabled;
        if (_recallDisabled)
            ForgetSources();
    }

    private void ForgetSources(string? conversationId = null, string? messageId = null)
    {
        bool Match(ConversationSource source) => source.ConversationId == conversationId &&
            (messageId == null || source.MessageId == messageId);

        foreach (var row in Messages)
        {
            if (row.ConversationSources is not { Length: > 0 } references)
                continue;

            if (conversationId == null)
                row.ConversationSources = null;
            else if (references.Any(Match))
                row.ConversationSources = references.Where(source => !Match(source)).ToArray();
        }
    }

    public async Task<MessagePage?> PreviewSourceAsync(ChatMessageViewModel answer, ConversationSource source, int limit = 5)
    {
        if (CurrentConversation.Id is not { Length: > 0 } id || !MayPreview())
            return null;

        var context = _approvalContextVersion;
        var version = _historyVersion;
        var generation = _chatAuthorization?.AuthorizationGeneration;
        var endpoint = _chatEndpoint?.ApiBaseUrl;

        try
        {
            var page = await _conversationService.GetMessagePageAsync(source.ConversationId, new(Limit: limit,
                AroundMessageId: source.MessageId, SourceConversationId: id, AnswerMessageId: answer.Id), _approvalContextCts.Token);
            if (CurrentScope(context, version, id, generation, endpoint) && MayPreview() &&
                page.Messages.Any(m => m.Id == source.MessageId && m.ConversationId == source.ConversationId))
                return page;
        }
        catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            if (CurrentScope(context, version, id, generation, endpoint))
                ForgetSources(source.ConversationId, error.StatusCode == HttpStatusCode.NotFound ? source.MessageId : null);
        }
        catch (Exception)
        {
            // Never substitute an unscoped read or a cached excerpt.
        }

        return null;

        bool MayPreview() => !_isDisposed && CanShowSources && CurrentConversation.MessagePagingSupported == true &&
            !string.IsNullOrEmpty(answer.Id) && answer.ConversationId == CurrentConversation.Id && Messages.Contains(answer) &&
            answer.HasConversationSources && answer.ConversationSources!.Contains(source);
    }
}
