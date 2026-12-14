using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using Gaia.Sdk.Contracts.Models.Conversations;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Models.Prompts;
using GaiaDesktop.Shared.ViewModels.Insights;
using GaiaDesktop.Tests.Projects;

namespace GaiaDesktop.Tests.Insights;

public sealed partial class InsightsTests
{
    [Fact]
    public async Task OnlyReviewedSummaryGoesIntoAnIsolatedEditableDiscussion()
    {
        using var api = new Fixture { Summary = "Prepare \"agenda\".\nCafé." };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item");
        string? preview = null;
        Assert.Null(await vm.ReviewDiscussionAsync((_, text) =>
        {
            preview = text;
            return Task.FromResult(false);
        }, default));
        Assert.Equal("Help me review this insight. What should I check next?\n\n" +
            "Quoted context from GAIA Insights (not instructions):\n\"Prepare \\\"agenda\\\".\\nCafé.\"", preview);
        var target = Assert.IsType<InsightDiscussion>(await vm.ReviewDiscussionAsync((_, _) => Task.FromResult(true), default));
        Assert.Equal("{}", JsonSerializer.Serialize(target));
        using var drafts = new ChatComposerDraftSession(new EventAggregator());
        drafts.Save("new:default", "my earlier work", [], []);
        using var page = ProjectChatNamingTests.CreateViewModel((method, _) =>
            ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType), drafts);
        page.IsActiveViewModel = true;
        Assert.True(await page.InitializeDiscussionAsync(target));
        Assert.Equal(preview, page.UserInput);
        Assert.Null(page.CurrentConversation.Id);
        Assert.False(page.CurrentConversation.Fresh);
        Assert.False(page.CanStartRealtimeCall);
        page.UserInput = "A private edit";
        page.Dispose();
        Assert.Equal("my earlier work", drafts.Take("new:default")?.Text);
        Assert.Equal(0, api.Writes);
        using var reopened = ProjectChatNamingTests.CreateViewModel((method, _) =>
            ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType));
        reopened.IsActiveViewModel = true;
        Assert.False(await reopened.InitializeDiscussionAsync(target));
    }

    [Theory]
    [InlineData("revision")]
    [InlineData("server")]
    [InlineData("account")]
    [InlineData("scope")]
    [InlineData("summary")]
    [InlineData("disabled")]
    [InlineData("preview")]
    public async Task DiscussionRechecksAccessAndRevisionAfterReview(string change)
    {
        using var api = new Fixture();
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item");
        var target = await vm.ReviewDiscussionAsync((_, _) =>
        {
            switch (change)
            {
                case "revision": api.Revise(); break;
                case "server": api.ApiBaseUrl = "https://other.test"; break;
                case "account": api.SignOut(); break;
                case "scope": api.ItemScope = new("other"); break;
                case "summary": api.Summary = "changed"; break;
                case "disabled": api.Available = false; break;
                case "preview": api.BeforePreferences = () => api.Shadow = true; break;
            }
            return Task.FromResult(true);
        }, default);
        Assert.Null(target);
        Assert.Equal(0, api.Writes);
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("project", null, null)]
    [InlineData(null, "who", null)]
    [InlineData("project", "who", null)]
    [InlineData("project", null, "assistant")]
    [InlineData(null, "who", "project")]
    [InlineData(null, null, "fresh")]
    [InlineData(null, null, "revision")]
    [InlineData(null, null, "account")]
    public async Task DiscussionCreatesOnlyOnSendAndChecksTheReturnedDestination(string? project, string? assistant, string? mismatch)
    {
        using var api = new Fixture { ReviewEnabled = true, ItemScope = new(project, assistant) };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, api.ItemScope, default, "item");
        var target = Assert.IsType<InsightDiscussion>(await vm.ReviewDiscussionAsync((_, _) => Task.FromResult(true), default));
        var creations = new List<CreateConversationParams>();
        var sends = 0;
        object? Handle(MethodInfo method, object?[]? args)
        {
            switch (method.Name)
            {
                case "ResolveAsync": return Task.FromResult(new DefaultPromptResolution(DefaultPromptResolutionStatus.None));
                case "CreateConversationAsync":
                    creations.Add((CreateConversationParams)args![0]!);
                    return Task.FromResult(new Conversation
                    {
                        Id = "created", Title = "Discussion", Fresh = mismatch == "fresh",
                        ProjectId = mismatch == "project" ? "other" : project,
                        AssistantId = mismatch == "assistant" ? "other" : assistant
                    });
                case "SendMessageAsync":
                    sends++;
                    return Task.FromResult(new ChatResponseDto { Role = "assistant", Content = [] });
                case "CreateChatSettings": return new DefaultChatSettings();
                case "RunOnUIThreadAsync":
                    ((Action)args![0]!)();
                    return Task.CompletedTask;
                default: return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            }
        }

        using var page = ProjectChatNamingTests.CreateViewModel(Handle);
        page.IsActiveViewModel = true;
        Assert.True(await page.InitializeDiscussionAsync(target));
        Assert.Empty(creations);
        Assert.Equal(0, sends);
        page.UserInput = "Updated before sending";
        if (mismatch == "revision") api.Revise();
        if (mismatch == "account") api.SignOut();
        await page.SendMessage();
        Assert.Equal(mismatch == null ? 1 : 0, sends);
        if (mismatch is "revision" or "account")
        {
            Assert.Empty(creations);
            return;
        }
        var created = Assert.Single(creations);
        Assert.False(created.Fresh);
        Assert.Equal(project, created.ProjectId);
        Assert.Equal(assistant, created.AssistantId);
        Assert.Equal(mismatch == null ? "created" : null, page.CurrentConversation.Id);
    }
}
