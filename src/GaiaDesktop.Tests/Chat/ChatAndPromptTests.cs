using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Chat;
using Gaia.Sdk.Contracts.Models.Prompts.Api;
using GaiaDesktop.Shared.Models.Prompts.Api;
using GaiaDesktop.Shared.Models.Notifications;

namespace GaiaDesktop.Tests;

public sealed class ChatAndPromptTests
{
    [Fact]
    public void CombineText_PreservesDisplayOrderAndIgnoresMedia()
    {
        var content = new[]
        {
            new MessageContentItem { Type = "text", Text = "first" },
            new MessageContentItem { Type = "image", Url = "https://example.test/image.png" },
            new MessageContentItem { Type = "text", Text = "second" },
            new MessageContentItem { Type = "audio", Url = "https://example.test/audio.mp3" },
        };

        Assert.Equal($"first{Environment.NewLine}second", ChatContentText.CombineText(content));
    }

    [Fact]
    public void Reconstruct_PreservesBackendPromptVariables()
    {
        var content = new[]
        {
            PromptContentPiece.TextPiece("Hello "),
            PromptContentPiece.VariablePiece("name"),
            PromptContentPiece.TextPiece("."),
        };

        Assert.Equal("Hello {{name}}.", PromptTemplate.Reconstruct(content));
    }

    [Theory]
    [InlineData("""{"url":"/watchers?watcher=watch-42"}""", "watcher", "watch-42")]
    [InlineData("""{"url":"https://example.org/watchers?watcher=x"}""", "notifications", null)]
    [InlineData("""{"url":"/watchers?watcher="}""", "notifications", null)]
    [InlineData("kind=watcher;targetId=watch-42", "watcher", "watch-42")]
    [InlineData("kind=conversation;targetId=chat%3B1", "conversation", "chat;1")]
    [InlineData("kind=watcher&targetId=watch-42", "watcher", "watch-42")]
    [InlineData("{", "notifications", null)]
    public void NotificationTarget_ParsesWindowsPush(string arguments, string kind, string? id)
    {
        Assert.Equal(new AppNotificationTarget(kind, id), AppNotificationTarget.Parse(arguments));
    }

    [Fact]
    public void NotificationTarget_RoundTripsConversationRoute()
    {
        var original = AppNotificationTarget.Conversation("conversation/id with spaces");

        var restored = AppNotificationTarget.Parse(original.ToArguments());

        Assert.Equal(original, restored);
        Assert.Equal(AppNotificationTarget.NotificationsFeed, AppNotificationTarget.Parse(null));
    }
}
