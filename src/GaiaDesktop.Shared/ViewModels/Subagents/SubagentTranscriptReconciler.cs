using System.Collections.ObjectModel;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Factories.Interfaces;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Services.Subagents;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

/// <summary>Preserves transcript controls while applying newer canonical content.</summary>
internal sealed class SubagentTranscriptReconciler
{
    private const string ToolInvocationType = "tool_invocation";

    private readonly ToolInvocationReconciler _tools = new();

    public void Apply(ObservableCollection<ChatMessageViewModel> messages, SubagentDetail detail,
        IChatMessageViewModelFactory factory, Action<IEnumerable<ChatMessageViewModel>>? configure)
    {
        var incoming = detail.Messages.Select(ChatMessageDto.FromChatMessage).ToList();
        var recovery = detail.Recovery;
        var partialMessageId = MergePartialTranscript(incoming, detail);

        incoming = SubagentChatHistory.WithProgress(incoming, detail);
        var desired = new List<ChatMessageViewModel>();
        foreach (var dto in incoming)
        {
            var current = messages.FirstOrDefault(message => message is not ToolApprovalMessageViewModel && message.Id == dto.Id);
            if (current == null)
            {
                current = CreateTranscriptRow(dto, factory, configure);
            }
            else MergeContent(current.Content, dto.Content,
                partialMessageId == dto.Id ? recovery?.RunId : null,
                partialMessageId == dto.Id ? recovery?.LatestSequence : null);
            if (partialMessageId == dto.Id)
                TrackPartialTools(current, recovery!);
            current.SourceRunId = dto.RunId ?? current.SourceRunId;
            desired.Add(current);
        }
        foreach (var card in messages.OfType<ToolApprovalMessageViewModel>()) desired.Add(card);
        Reconcile(messages, desired);
    }

    private static ChatMessageViewModel CreateTranscriptRow(ChatMessageDto dto, IChatMessageViewModelFactory factory,
        Action<IEnumerable<ChatMessageViewModel>>? configure)
    {
        foreach (var item in dto.Content.Where(item => item.Type == ToolInvocationType)) item.UsesSeparateApprovalCard = true;
        var current = factory.CreateViewModelFromDto(dto);
        configure?.Invoke([current]);
        return current;
    }

    private string? MergePartialTranscript(List<ChatMessageDto> incoming, SubagentDetail detail)
    {
        var recovery = detail.Recovery;
        string? partialMessageId = null;
        if (recovery?.PartialMessage?.ContentItems is { Count: > 0 } partial)
        {
            var id = recovery.PartialMessage.MessageId;
            if (string.IsNullOrWhiteSpace(id))
                id = !string.IsNullOrWhiteSpace(recovery.ResultMessageId) ? recovery.ResultMessageId : $"worker:{detail.Worker.Id}:run:{recovery.RunId}";

            partialMessageId = id;
            var saved = incoming.FirstOrDefault(message => message.Id == id);
            if (saved == null) incoming.Add(new() { Id = id, ConversationId = detail.Worker.ConversationId, Role = "assistant", RunId = recovery.RunId, Content = partial });
            else
            {
                var merged = new ObservableCollection<MessageContentItem>(saved.Content);
                MergeContent(merged, partial, recovery.RunId, recovery.LatestSequence, removeMissing: false);
                saved.Content = merged.ToList();
            }
        }

        return partialMessageId;
    }

    private void TrackPartialTools(ChatMessageViewModel current, RunRecoveryResponseDto recovery)
    {
        foreach (var tool in current.Content.Where(item => item.Type == ToolInvocationType))
            _tools.Track(tool, recovery.RunId, recovery.LatestSequence);
    }

    // The pending recovery snapshot binds these canonical invocation identities to this
    // Run's approval batch. Provider call IDs are a different namespace.
    public IReadOnlyList<MessageContentItem> CaptureApprovalTools(IEnumerable<ChatMessageViewModel> messages, string runId, string requestId) =>
        messages.SelectMany(message => message.Content).Where(item => item.Type == ToolInvocationType && item.Status == "requires_approval"
            && _tools.IsTrackedInRun(item, runId) && (!string.IsNullOrWhiteSpace(item.ToolInvocationId) || !string.IsNullOrWhiteSpace(item.ContentItemId))
            && (item.PendingApproval == null || item.PendingApproval.ApprovalRequestId == requestId))
            .Select(item => new MessageContentItem { Type = ToolInvocationType, ToolInvocationId = item.ToolInvocationId, ContentItemId = item.ContentItemId }).ToList();

    public void ApplyApprovalDecision(IEnumerable<ChatMessageViewModel> messages, string runId, IReadOnlyList<MessageContentItem> tools, string status)
    {
        foreach (var tool in messages.SelectMany(message => message.Content).Where(item => item.Type == ToolInvocationType
            && item.Status == "requires_approval" && _tools.IsTrackedInRun(item, runId)
            && tools.Any(saved => _tools.Matches(item, saved, runId))))
            _tools.Merge(tool, new() { Type = ToolInvocationType, ToolInvocationId = tool.ToolInvocationId, ContentItemId = tool.ContentItemId, Status = status }, runId, null);
    }

    private void MergeContent(ObservableCollection<MessageContentItem> destination, List<MessageContentItem> incoming,
        string? runId, int? sequence, bool removeMissing = true)
    {
        var desired = removeMissing ? new List<MessageContentItem>() : destination.ToList();
        for (var index = 0; index < incoming.Count; index++)
        {
            var update = incoming[index];
            var current = FindContent(destination, update, index, runId);
            if (current == null) current = update;
            else if (!ReferenceEquals(current, update))
            {
                if (update.Type == ToolInvocationType) _tools.Merge(current, update, runId, sequence);
                else
                {
                    UpdateContent(current, update);
                }
            }
            if (current.Type == ToolInvocationType) current.UsesSeparateApprovalCard = true;
            if (removeMissing || !desired.Contains(current)) desired.Add(current);
        }
        Reconcile(destination, desired);
    }

    private MessageContentItem? FindContent(ObservableCollection<MessageContentItem> destination, MessageContentItem update, int index, string? runId)
    {
        var key = Identity(update, index);
        var current = destination.Select((item, position) => (item, position))
            .FirstOrDefault(candidate => update.Type == ToolInvocationType
                ? _tools.Matches(candidate.item, update, runId)
                : ((Identity(candidate.item, candidate.position) == key && (!IsMediaType(update.Type) || (candidate.item.Type == update.Type
                    && CompatibleIdentity(candidate.item.MediaId, update.MediaId))))
                    || SharesMediaIdentity(candidate.item, update))).item;
        return current ?? UnidentifiedMediaAt(destination, update, index);
    }

    private static void UpdateContent(MessageContentItem current, MessageContentItem update)
    {
        current.Text = update.Text;
        current.ContentItemId = update.ContentItemId ?? current.ContentItemId;
        current.MediaId = update.MediaId ?? current.MediaId;
        current.FileName = update.FileName ?? current.FileName;
        current.MimeType = update.MimeType ?? current.MimeType;
        current.FileSize = update.FileSize ?? current.FileSize;
        // Keep an unexpired playing media source stable across activity refreshes.
        if (string.IsNullOrWhiteSpace(current.Url) || !current.UrlExpiresAt.HasValue || current.UrlExpiresAt <= DateTimeOffset.UtcNow.AddSeconds(30)
            || current.Url == update.Url)
        {
            current.Url = update.Url ?? current.Url;
            current.UrlExpiresAt = update.UrlExpiresAt ?? current.UrlExpiresAt;
        }
        current.IsComplete |= update.IsComplete;
    }

    private static string Identity(MessageContentItem item, int index)
    {
        if (!string.IsNullOrWhiteSpace(item.ToolInvocationId))
            return $"tool:{item.ToolInvocationId}";

        if (!string.IsNullOrWhiteSpace(item.ContentItemId))
            return $"content:{item.ContentItemId}";

        if (!string.IsNullOrWhiteSpace(item.MediaId))
            return $"media:{item.MediaId}";

        return $"{item.Type}:{index}";
    }

    private static bool SharesMediaIdentity(MessageContentItem saved, MessageContentItem update) =>
        IsMediaType(update.Type) && saved.Type == update.Type
        && !string.IsNullOrWhiteSpace(saved.MediaId) && saved.MediaId == update.MediaId
        && CompatibleIdentity(saved.ContentItemId, update.ContentItemId);

    private static bool CompatibleIdentity(string? saved, string? update) =>
        string.IsNullOrWhiteSpace(saved) || string.IsNullOrWhiteSpace(update) || saved == update;

    private static bool IsMediaType(string type) => type is "image" or "audio" or "video" or "document" or "file";

    private static MessageContentItem? UnidentifiedMediaAt(ObservableCollection<MessageContentItem> items, MessageContentItem update, int index)
    {
        if (!IsMediaType(update.Type) || !HasIdentity(update)) return null;
        var candidate = items.ElementAtOrDefault(index);
        return candidate != null && candidate.Type == update.Type && !HasIdentity(candidate) ? candidate : null;
    }

    private static bool HasIdentity(MessageContentItem item) => !string.IsNullOrWhiteSpace(item.ToolInvocationId)
        || !string.IsNullOrWhiteSpace(item.ContentItemId) || !string.IsNullOrWhiteSpace(item.MediaId);

    public static void Reconcile<T>(ObservableCollection<T> destination, IReadOnlyList<T> desired)
    {
        for (var index = 0; index < desired.Count; index++)
        {
            var existingIndex = destination.IndexOf(desired[index]);
            if (existingIndex < 0) destination.Insert(index, desired[index]);
            else if (existingIndex != index) destination.Move(existingIndex, index);
        }
        while (destination.Count > desired.Count) destination.RemoveAt(destination.Count - 1);
    }
}
