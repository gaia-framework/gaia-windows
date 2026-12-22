using Gaia.Sdk.Contracts.Models.Chat;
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
    private async Task AttachSavedAnswersAsync(IEnumerable<ChatMessageViewModel> candidates)
    {
        var conversation = CurrentConversation?.Id;
        if (string.IsNullOrEmpty(conversation) || Interactive?.Current != true) return;

        // Approval prompts can split one run across multiple assistant rows. Use a
        // single history read for those rows, including answers before the prompt.
        var waiting = candidates.Where(message => message.ConversationId == conversation && message.Id.Length == 0 &&
            message.Answers.Any(answer => answer.Parts.Count > 0)).ToArray();
        if (waiting.Length == 0) return;

        try
        {
            var saved = await _conversationService.GetMessagesByConversationIdAsync(conversation, true);
            if (_isDisposed || !Interactive.Current || conversation != CurrentConversation?.Id) return;

            foreach (var message in waiting)
            {
                if (message.Id.Length > 0 || !Messages.Contains(message)) continue;

                AttachMatchingAnswer(message, saved);
            }
        }
        catch
        {
            // Preserve a usable local answer if history has not settled.
        }
    }

    private static void AttachMatchingAnswer(ChatMessageViewModel message, List<ChatMessage> saved)
    {
        var calls = message.Answers.SelectMany(answer => answer.Parts)
            .Select(part => part.Invocation).ToHashSet(StringComparer.Ordinal);
        if (calls.Count == 0) return;

        var matches = saved.Where(m => m.Role == "assistant" && m.ConversationId == message.ConversationId &&
            (m.RunId == null || message.SourceRunId == null || m.RunId == message.SourceRunId) &&
            calls.IsSubsetOf(m.Content.Where(AnswerDocument.Completed).Select(c => c.ToolInvocationId ?? "")))
            .Take(2).ToArray();
        if (matches.Length == 1) message.Id = matches[0].Id;
    }
}
