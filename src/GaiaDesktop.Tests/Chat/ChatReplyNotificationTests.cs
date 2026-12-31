using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests.Chat;

public sealed class ChatReplyNotificationTests
{
    private static ChatMessageDto Reply() => new()
    {
        ConversationId = "personal",
        Role = "assistant",
        Content = [new MessageContentItem { Type = "text", Text = "The task is running." }]
    };

    [Fact]
    public void UnavailableNotificationsDoNotInterruptAnAcceptedReply()
    {
        var reply = Reply();
        var toasts = new Toasts();
        var warnings = new List<string>();
        ChatPageViewModel.NotifyReply(toasts, reply, warnings.Add);
        Assert.Equal("The reply was received, but Windows could not show a notification.", Assert.Single(warnings));
        Assert.Equal("The task is running.", Assert.Single(reply.Content).Text);
    }

    [Fact]
    public void NotificationsStillLinkToTheReplyConversation()
    {
        var toasts = new Toasts();
        toasts.Initialize();
        var warnings = new List<string>();
        ChatPageViewModel.NotifyReply(toasts, Reply(), warnings.Add);
        Assert.Empty(warnings);
        Assert.Equal(AppNotificationTarget.Conversation("personal"), toasts.Target);
        Assert.Equal("The task is running.", toasts.Message);
    }

    private sealed class Toasts : IAppNotificationService
    {
        private bool initialized;

        public bool IsWindowActive => false;

        public string? Message { get; private set; }

        public AppNotificationTarget? Target { get; private set; }

        public void Initialize() => initialized = true;

        public Task ActivateAsync(string arguments) => throw new NotSupportedException();

        public void ShowNotification(string title, string message, AppNotificationTarget? target = null,
            bool allowWhenUnfocused = false)
        {
            if (!initialized) throw new InvalidOperationException("Notifications unavailable");
            Target = target;
            Message = message;
        }
    }
}
