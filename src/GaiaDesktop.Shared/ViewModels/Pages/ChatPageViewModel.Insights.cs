using Gaia.Sdk.Contracts.Models.Conversations;
using GaiaDesktop.Shared.ViewModels.Insights;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    private InsightDiscussion? _discussion;

    public bool HasDiscussionDraft => _discussion != null;

    // Deliberately skip both restore and preservation. This page is a one-time draft,
    // separate from the user's ordinary and assistant composers until they press Send.
    public async Task<bool> InitializeDiscussionAsync(InsightDiscussion discussion)
    {
        if (!EmptyComposer())
            return false;

        var result = await discussion.OpenAsync(_approvalContextCts.Token);
        if (result is not { } opened || !discussion.Current || !EmptyComposer())
            return false;

        CurrentConversation = new ConversationViewModel
        {
            Title = "Insight discussion",
            ProjectId = discussion.Scope.ProjectId,
            AssistantId = discussion.Scope.AssistantId ?? string.Empty,
            AssistantName = opened.Assistant?.Name ?? string.Empty,
            Model = opened.Assistant?.Model ?? SelectedModel,
            Fresh = false
        };
        _discussion = discussion;
        discussion.Authorization.AuthorizationChanged += DiscussionAuthorizationChanged;
        _userSessionService.SetActiveConversation(null);
        UserInput = opened.Draft;
        OnPropertyChanged(nameof(HasDiscussionDraft));
        OnPropertyChanged(nameof(IsAssistantChat));
        NotifyComposerAvailability();
        NotifyModelInputChanged();
        return true;

        bool EmptyComposer() => !_isDisposed && IsActiveViewModel && CurrentConversation.Id == null &&
            _discussion == null && _composerDraftKey == null && string.IsNullOrEmpty(UserInput) &&
            AttachedImages.Count == 0 && !HasSavedImageReferences;
    }

    private void DiscussionAuthorizationChanged()
    {
        _ = _dispatcherService.RunOnUIThreadAsync(() =>
        {
            if (!_isDisposed && _discussion is { Current: false })
            {
                UserInput = string.Empty;
                IsActiveViewModel = false;
                NotifyComposerAvailability();
            }
        });
    }

    private void ReleaseDiscussion()
    {
        if (_discussion == null)
            return;

        _discussion.Authorization.AuthorizationChanged -= DiscussionAuthorizationChanged;
        _discussion = null;
        OnPropertyChanged(nameof(HasDiscussionDraft));
    }

    private async Task<bool> CheckDiscussionAsync(InsightDiscussion discussion, ConversationViewModel conversation)
    {
        try
        {
            if (discussion.Current && conversation.Fresh == false && conversation.Id == null &&
                conversation.ProjectId == discussion.Scope.ProjectId &&
                conversation.AssistantId == (discussion.Scope.AssistantId ?? string.Empty) &&
                await discussion.ValidateAsync(_approvalContextCts.Token) != null &&
                !_isDisposed && IsActiveViewModel && ReferenceEquals(conversation, CurrentConversation))
                return true;
        }
        catch (Exception)
        {
            // A failed access check must never fall back to the default chat.
        }

        if (!_isDisposed)
            _inAppNotificationService.Display("Nothing sent. Reopen Insights to check the current update and destination.");
        return false;
    }

    private bool AcceptDiscussionConversation(InsightDiscussion discussion, Conversation created)
    {
        if (!discussion.Current || !IsActiveViewModel || string.IsNullOrWhiteSpace(created.Id) || created.Fresh != false ||
            created.ProjectId != discussion.Scope.ProjectId || created.AssistantId != discussion.Scope.AssistantId)
        {
            _inAppNotificationService.Display("Nothing sent. GAIA could not verify the new chat’s destination.");
            return false;
        }

        _composerDraftKey = created.Id;
        ReleaseDiscussion();
        return true;
    }
}
