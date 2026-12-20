using GaiaDesktop.Shared.Models.Chat.Interactive;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    public InteractiveSession? Interactive { get; }
    private bool available;
    private bool requested;

    public bool InteractiveRequested
    {
        get => requested;
        set => SetProperty(ref requested, value && ShowInteractiveRequest);
    }

    private bool SupportsInteractive => available && Interactive?.Current == true &&
        !IsAssistantChat && !IsRealtimeCallActive &&
        _modelManagerService.FindModel(CurrentConversation?.Model ?? SelectedModel) is
            { SupportsTools: true, SupportsConversationalImageEditing: not true };

    public bool ShowInteractiveRequest => SupportsInteractive && Interactive?.Mode == 1;

    private bool UseInteractive => SupportsInteractive && (Interactive?.Mode == 2 || ShowInteractiveRequest && requested);

    public async Task DiscoverInteractiveAsync()
    {
        if (Interactive == null) return;
        available = await Interactive.DiscoverAsync(false);
        if (!_isDisposed) OnPropertyChanged(nameof(ShowInteractiveRequest));
    }

    public bool AddSuggestedMessage(InteractiveAnswerViewModel answer, string text)
    {
        if (!CanOpenAnswer(answer) || string.IsNullOrWhiteSpace(text) || !ComposerAvailable || IsTyping ||
            IsRealtimeCallActive || !string.IsNullOrEmpty(UserInput) || AttachedImages.Count != 0 ||
            HasSavedImageReferences || HasPaintedArea || IsRecording) return false;
        UserInput = text;
        return true;
    }

    public bool CanOpenAnswer(InteractiveAnswerViewModel answer) =>
        !_isDisposed && IsActiveViewModel && Interactive?.Current == true && !IsAssistantChat &&
        !string.IsNullOrEmpty(answer.Conversation) && answer.Conversation == CurrentConversation?.Id &&
        Messages.Any(message => message.Answers.Contains(answer));

    // Streamed tool results arrive before a durable message id. Match the server's
    // assistant message by conversation, run and invocation, preserving local edits.
    private async Task AttachSavedAnswerAsync(ChatMessageViewModel message)
    {
        if (message.Id.Length != 0 || message.ConversationId.Length == 0 || Interactive?.Current != true) return;
        var calls = message.Answers.SelectMany(answer => answer.Parts).Select(p => p.Invocation).ToHashSet(StringComparer.Ordinal);
        if (calls.Count == 0) return;
        try
        {
            var saved = await _conversationService.GetMessagesByConversationIdAsync(message.ConversationId, true);
            if (_isDisposed || !Messages.Contains(message) || !Interactive.Current || message.Id.Length > 0) return;

            var matching = saved.SingleOrDefault(m => m.Role == "assistant" && m.ConversationId == message.ConversationId &&
                (m.RunId == null || message.SourceRunId == null || m.RunId == message.SourceRunId) &&
                calls.IsSubsetOf(m.Content.Where(AnswerDocument.Completed).Select(c => c.ToolInvocationId ?? "")));
            if (matching != null) message.Id = matching.Id;
        }
        catch
        {
            // Preserve a usable local answer if history has not settled.
        }
    }
}
