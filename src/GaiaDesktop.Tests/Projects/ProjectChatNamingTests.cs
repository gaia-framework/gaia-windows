using GaiaDesktop.Shared.Builders;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Factories;
using GaiaDesktop.Shared.Factories.Interfaces;
using GaiaDesktop.Shared.Factories.ViewModels;
using GaiaDesktop.Shared.Mappers.Interfaces;
using GaiaDesktop.Shared.Mappers.ViewModels;
using Gaia.Sdk.Contracts.Models.Chat;
using Gaia.Sdk.Contracts.Models.Conversations;
using GaiaDesktop.Shared.ViewModels.Pages;
using System.Reflection;

namespace GaiaDesktop.Tests.Projects;

public sealed class ProjectChatNamingTests
{
    [Fact]
    public void ChatRowUpdatesItsSubtitleWhenProjectMembershipOrNamesChange()
    {
        var row = GaiaDesktop.Shared.ViewModels.ConversationViewModel.FromDto(
            new ConversationDto { Title = "Launch checklist", Model = "model-a", ProjectId = "launch" });
        var names = new Dictionary<string, string> { ["launch"] = "Launch planning" };

        Assert.True(row.IsProjectChat);
        Assert.Equal("Project", row.ListSubtitle);
        row.ResolveProjectName(names);
        row.UpdateFromDto(new ConversationDto { Model = "model-b" });
        Assert.Equal("Launch planning", row.ListSubtitle);
        names["launch"] = "Release planning";
        row.ResolveProjectName(names);
        Assert.Equal("Release planning", row.ListSubtitle);
        row.UpdateFromDto(new ConversationDto { ProjectId = "research" });
        Assert.Equal("Project", row.ListSubtitle);
        row.UpdateFromDto(new ConversationDto { ProjectId = null });
        Assert.False(row.IsProjectChat);
        Assert.Equal("model-b", row.ListSubtitle);
        Assert.Equal("Launch checklist", row.Title);
    }

    [Theory]
    [InlineData("project", "New chat", 0, true)]
    [InlineData("project", "User title", 0, false)]
    [InlineData("project", "New chat", 5, false)]
    [InlineData(null, "New chat", 0, false)]
    public async Task SendingNamesOnlyAnEmptyUntitledProjectChat(string? project, string title, long sequence, bool shouldName)
    {
        var updates = new List<UpdateConversationParams>();
        var sends = 0;
        object? Handle(MethodInfo method, object?[]? args)
        {
            switch (method.Name)
            {
                case "UpdateConversationAsync":
                    updates.Add((UpdateConversationParams)args![0]!);
                    return Task.FromResult(true);
                case "SendMessageAsync":
                    sends++;
                    return Task.FromResult(new ChatResponseDto { Role = "assistant", Content = [] });
                case "CreateChatSettings":
                    return new DefaultChatSettings();
                case "RunOnUIThreadAsync":
                    ((Action)args![0]!)();
                    return Task.CompletedTask;
                default:
                    return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            }
        }

        using var chat = CreateViewModel(Handle);
        chat.InitializeChat(ConversationDto.FromConversation(new Conversation
        {
            Id = "existing", ProjectId = project, Title = title, Model = "fixture", LatestMessageSequence = sequence,
        }));
        const string first = "My first project message with a long title";
        chat.UserInput = first;
        await chat.SendMessage();
        chat.UserInput = "My second message";
        await chat.SendMessage();

        Assert.Equal(2, sends);
        Assert.Equal(shouldName ? first[..30] : title, chat.CurrentConversation.Title);
        if (shouldName)
        {
            var update = Assert.Single(updates);
            Assert.Equal("existing", update.Id);
            Assert.Equal(first[..30], update.Title);
            Assert.Null(update.Model);
            Assert.Null(update.Instructions);
        }
        else
        {
            Assert.Empty(updates);
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingTitleWriteOwnsTheSendUntilCompletion(bool navigateAway)
    {
        var update = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        var runs = 0;
        object? Handle(MethodInfo method, object?[]? args)
        {
            switch (method.Name)
            {
                case "UpdateConversationAsync":
                    writes++;
                    return update.Task;
                case "SendMessageAsync":
                    runs++;
                    return Task.FromResult(new ChatResponseDto { Role = "assistant", Content = [] });
                case "CreateChatSettings":
                    return new DefaultChatSettings();
                default:
                    return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            }
        }

        using var chat = CreateViewModel(Handle);
        chat.InitializeChat(new ConversationDto { Id = "id", Title = "New chat", ProjectId = "project", Model = "fixture" });
        chat.AttachedImages.Add("first.png");
        var firstImage = new MessageContentItem { Type = "image", MediaId = "first" };
        chat.SavedImageReferences.Add(firstImage);
        chat.UserInput = "First message";
        var sending = chat.SendMessage();
        Assert.Equal(1, writes);
        Assert.False(chat.CanStartRealtimeCall);
        await chat.StartRealtimeCallCommand.ExecuteAsync(null);
        Assert.Equal(1, writes);

        chat.UserInput = "Second draft";
        chat.AttachedImages.Add("next.png");
        var nextImage = new MessageContentItem { Type = "image", MediaId = "next" };
        chat.SavedImageReferences.Add(nextImage);
        await chat.SendMessage();
        Assert.Equal(1, writes);
        Assert.Equal(0, runs);
        if (navigateAway) chat.Dispose();
        update.SetResult(true);
        await sending;

        Assert.Equal(navigateAway ? 0 : 1, runs);
        Assert.Equal("Second draft", chat.UserInput);
        if (!navigateAway)
        {
            Assert.Equal("next.png", Assert.Single(chat.AttachedImages));
            Assert.Same(nextImage, Assert.Single(chat.SavedImageReferences));
            var content = chat.Messages.First().Content;
            Assert.Contains(content, item => item.Url == "first.png");
            Assert.Contains(content, item => item.MediaId == firstImage.MediaId);
            Assert.DoesNotContain(content, item => item.Url == "next.png" || item.MediaId == nextImage.MediaId);

            await chat.SendMessage();
            Assert.Equal(2, runs);
            Assert.Empty(chat.AttachedImages);
            Assert.Empty(chat.SavedImageReferences);
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task CompanionConsentMustRemainActiveDuringDelayedTitleWrite(
        bool initiallyExpressive, bool revoke, bool expected)
    {
        var title = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sends = 0;
        object? Handle(MethodInfo method, object?[]? args)
        {
            if (method.Name == "UpdateConversationAsync") return title.Task;
            if (method.Name == "CreateChatSettings") return new DefaultChatSettings();
            if (method.Name == "SendMessageAsync")
            {
                sends++;
                return Task.FromResult(new ChatResponseDto { Role = "assistant", Content = [] });
            }
            return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
        }

        using var chat = CreateViewModel(Handle);
        chat.InitializeChat(new ConversationDto { Id = "id", Title = "New chat", ProjectId = "project", Model = "fixture" });
        chat.SetCompanionMode(true, initiallyExpressive, true);
        chat.UserInput = "First request";
        var sending = chat.SendMessage();
        Assert.False(sending.IsCompleted);
        if (revoke) chat.SetCompanionMode(true, false, true);
        chat.SetCompanionMode(true, true, true);
        title.SetResult(true);
        await sending;
        Assert.Equal(1, sends);
        Assert.Equal(expected, chat.CompanionDialogueEligible);

        chat.UserInput = "Next request";
        await chat.SendMessage();
        Assert.Equal(2, sends);
        Assert.True(chat.CompanionDialogueEligible);
    }

    [Fact]
    public async Task StartingVoiceKeepsTheNextTextDraftUntilPreparationFinishes()
    {
        var titleUpdate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        var sends = 0;
        object? Handle(MethodInfo method, object?[]? args)
        {
            if (method.Name == "UpdateConversationAsync")
            {
                writes++;
                return titleUpdate.Task;
            }
            if (method.Name == "SendMessageAsync") sends++;
            return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
        }

        using var chat = CreateViewModel(Handle);
        chat.InitializeChat(new ConversationDto { Id = "id", Title = "New chat", ProjectId = "project", Model = "fixture" });
        var starting = chat.StartRealtimeCallCommand.ExecuteAsync(null);
        Assert.Equal(1, writes);
        chat.UserInput = "Keep this draft";
        await chat.SendMessage();

        Assert.Equal(1, writes);
        Assert.Equal(0, sends);
        Assert.Equal("Keep this draft", chat.UserInput);
        chat.Dispose();
        titleUpdate.SetResult(true);
        await starting;
    }

    [Fact]
    public void PartialSummariesPreserveUnreadAndPinPresenceAndNormalizeActivityTimestamps()
    {
        using var absent = System.Text.Json.JsonDocument.Parse("""
            {"pinRevision":7,"hasUnread":null,"messagePagingSupported":"false","projectId":false}
            """);
        var partial = GaiaDesktop.Services.Session.UserSessionService.MapConversationSummary(absent.RootElement);
        Assert.Null(partial.PinRevision);
        Assert.False(partial.HasUnreadSpecified);
        Assert.Null(partial.MessagePagingSupported);
        Assert.False(partial.HasProjectId);

        using var updated = System.Text.Json.JsonDocument.Parse("""
            {"pinRevision":"8","pinnedAt":null,"hasUnread":false,"messagePagingSupported":true,"projectId":null,
             "createdAt":"2026-11-25T08:00:00-07:00","lastActivityAt":"2026-11-25T17:00:00+01:00",
             "lastReadMessageSequence":"9","latestMessageSequence":10,"summaryVersion":"11","source":"import"}
            """);
        var summary = GaiaDesktop.Services.Session.UserSessionService.MapConversationSummary(updated.RootElement);
        Assert.Equal(8, summary.PinRevision);
        Assert.Null(summary.PinnedAt);
        Assert.True(summary.HasUnreadSpecified);
        Assert.False(summary.HasUnread);
        Assert.True(summary.MessagePagingSupported);
        Assert.True(summary.HasProjectId);
        Assert.Null(summary.ProjectId);
        Assert.Equal(new DateTime(2026, 11, 25, 15, 0, 0, DateTimeKind.Utc), summary.CreatedAt);
        Assert.Equal(summary.CreatedAt.AddHours(1), summary.LastActivityAt);
        Assert.Equal(9, summary.LastReadMessageSequence);
        Assert.Equal(10, summary.LatestMessageSequence);
        Assert.Equal(11, summary.SummaryVersion);
        Assert.Equal("import", summary.Source);
    }

    [Fact]
    public void PartialUpdatesPreserveNewerSequencesAndNotifyReadChangesInOrder()
    {
        var time = new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
        var row = GaiaDesktop.Shared.ViewModels.ConversationViewModel.FromDto(new()
        {
            Title = "Notes", ProjectId = "project", Delegation = new() { Enabled = true },
            PinRevision = 4, PinnedAt = time, LastActivityAt = time.UtcDateTime, SummaryVersion = 7,
            LastReadMessageSequence = 5, LatestMessageSequence = 8, HasUnread = true,
        });
        var changes = new List<string?>();
        row.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        row.UpdateFromDto(new()
        {
            Title = " ", PinRevision = 3, LastActivityAt = time.AddMinutes(-1).UtcDateTime, SummaryVersion = 6,
            LastReadMessageSequence = 3, LatestMessageSequence = 4, HasUnread = false,
        });
        Assert.Empty(changes);
        Assert.True(row.IsPinned);
        Assert.True(row.DelegationEnabled);
        Assert.Equal("project", row.ProjectId);
        Assert.True(row.HasUnread);

        row.UpdateFromDto(new() { LastReadMessageSequence = 9, LatestMessageSequence = 9, HasUnread = true });
        Assert.Equal(new[] { nameof(row.LastReadMessageSequence), nameof(row.LatestMessageSequence), nameof(row.HasUnread) }, changes);
        Assert.False(row.HasUnread);

        row.UpdateFromDto(new() { ProjectId = null, Delegation = null, PinRevision = 5, LatestMessageSequence = 10 });
        Assert.False(row.IsPinned);
        Assert.Null(row.ProjectId);
        Assert.Null(row.Delegation);
        Assert.True(row.HasUnread);
    }

    [Fact]
    public void PartialConversationSummariesDistinguishMembershipChangesFromOmission()
    {
        var row = new GaiaDesktop.Shared.ViewModels.ConversationViewModel();
        foreach (var (json, expected) in new (string, string?)[]
        {
            ("""{"projectId":"one"}""", "one"),
            ("""{"title":"Renamed"}""", "one"),
            ("""{"projectId":"two"}""", "two"),
            ("""{"projectId":null}""", null),
        })
        {
            using var payload = System.Text.Json.JsonDocument.Parse(json);
            var summary = GaiaDesktop.Services.Session.UserSessionService.MapConversationSummary(payload.RootElement);
            row.UpdateFromDto(summary);
            Assert.Equal(expected, row.ProjectId);
        }
    }

    internal static ChatPageViewModel CreateViewModel(Func<MethodInfo, object?[]?, object?> handle,
        GaiaDesktop.Shared.Models.Chat.ChatComposerDraftSession? drafts = null)
    {
        var constructor = typeof(ChatPageViewModel).GetConstructors().Single();
        object? Dependency(ParameterInfo parameter)
        {
            var type = parameter.ParameterType;
            if (type == typeof(GaiaDesktop.Shared.Models.Chat.ChatComposerDraftSession)) return drafts;
            if (type == typeof(IChatMessageViewModelFactory)) return new ChatMessageViewModelFactory();
            if (type == typeof(IChatMessageViewModelMapper)) return new ChatMessageViewModelMapper();
            if (type == typeof(IChatRequestBuilderFactory)) return new ChatRequestBuilderFactory(new DefaultChatRequestBuilder());
            if (!type.IsInterface) return null;
            var proxy = DispatchProxy.Create(type, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = handle;
            return proxy;
        }

        return (ChatPageViewModel)constructor.Invoke(constructor.GetParameters().Select(Dependency).ToArray());
    }
}
