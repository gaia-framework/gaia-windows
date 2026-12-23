using System.Reflection;
using System.Net;
using Gaia.Sdk.Core;
using Gaia.Sdk.Projects;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Contracts.Models.Assistants;
using Gaia.Sdk.Contracts.Models.Conversations;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Dialogs;
using GaiaDesktop.Shared.Models.Dialogs;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests.Subagents;

public sealed class SubagentSettingsProjectionTests
{
    [Fact]
    public async Task AgentTeamModeRequiresOptInAndPreservesSavedPresetsWithoutAProbe()
    {
        var fixture = new Fixture();
        var vm = fixture.Create<NewChatDialogViewModel>();
        vm.Title = "Team";
        vm.SelectedModel = "model";
        vm.Instructions = "Compare options";
        Assert.False(vm.TeamSettings.UseTeam);
        vm.DelegationEnabled = true;
        vm.TeamSettings.UseTeam = true;
        Assert.True(await vm.CreateChat());
        Assert.Equal("team", fixture.LastCreate?.Delegation?.Mode);

        var edit = fixture.Create<EditChatDialogViewModel>();
        edit.CurrentChat = new() { Id = "chat", Delegation = new(true) { Mode = "team", TeamId = "saved" } };
        Assert.True(edit.TeamSettings.UseTeam);
        Assert.Equal("saved", edit.TeamSettings.Build(true).TeamId);
        edit.TeamSettings.UseTeam = false;
        Assert.Null(edit.CurrentChat.Delegation?.Mode);
        Assert.Null(edit.CurrentChat.Delegation?.TeamId);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public async Task NewChatSubmitsTheSelectedMemorySetting(int index, bool? expected)
    {
        var fixture = new Fixture();
        var vm = fixture.Create<NewChatDialogViewModel>();
        vm.Title = "Memory settings test";
        vm.SelectedModel = "model";
        vm.Instructions = "Keep it brief.";
        vm.MemoryModeIndex = index;
        Assert.True(await vm.CreateChat());
        Assert.NotNull(fixture.LastCreate);
        Assert.Equal(expected, fixture.LastCreate.Fresh);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EditChatOnlySubmitsFreshAfterTheUserChangesIt(bool initial)
    {
        var vm = new Fixture().Create<EditChatDialogViewModel>();
        vm.CurrentChat = new() { Id = "chat", Fresh = initial };
        Assert.Equal(initial, vm.Fresh);
        vm.Fresh = initial;
        Assert.False(vm.CurrentChat.FreshChanged);
        vm.Fresh = !initial;
        Assert.True(vm.CurrentChat.FreshChanged);
        Assert.Equal(!initial, vm.CurrentChat.Fresh);
    }

    [Theory]
    [InlineData(true, true, 0, null)]
    [InlineData(true, false, 1, null)]
    [InlineData(false, false, 0, null)]
    [InlineData(true, false, 0, "on_request")]
    [InlineData(true, true, 2, "on_request")]
    public async Task QuietChatHonorsTheServerCapabilityAndEffectiveFreshChoice(bool support, bool fresh, int mode, string? expected)
    {
        var fixture = new Fixture();
        var vm = fixture.Create<NewChatDialogViewModel>();
        vm.Title = "Movies";
        vm.SelectedModel = "model";
        vm.Instructions = "Keep it brief.";
        vm.MemoryModeIndex = mode;
        vm.WorkUpdatesIndex = 1;
        Assert.False(vm.CanChooseWorkUpdates);
        var memory = DispatchProxy.Create<Gaia.Sdk.Memories.IMemoriesClient, ChatImageDraftSettingsTests.InterfaceStub>();
        ((ChatImageDraftSettingsTests.InterfaceStub)memory).Handler = (_, _) =>
            Task.FromResult(new Gaia.Sdk.Contracts.Models.Memories.FreshChatDefault(fresh) { WorkUpdatesSupported = support });
        await vm.LoadChatDefaultAsync(memory);
        if (support)
        {
            var message = mode == 0 && fresh ? "by default" : mode == 1 ? "Fresh chats skip" : "Only when I ask";
            Assert.Contains(message, vm.WorkUpdatesHelp);
        }
        Assert.True(await vm.CreateChat());
        Assert.Equal(expected, fixture.LastCreate!.WorkUpdates);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InstantChatCanChooseQuietWithoutChangingInheritedFresh(bool fresh)
    {
        var vm = new Fixture().Create<EditChatDialogViewModel>();
        vm.CurrentChat = new();
        var memory = DispatchProxy.Create<Gaia.Sdk.Memories.IMemoriesClient, ChatImageDraftSettingsTests.InterfaceStub>();
        ((ChatImageDraftSettingsTests.InterfaceStub)memory).Handler = (_, _) =>
            Task.FromResult(new Gaia.Sdk.Contracts.Models.Memories.FreshChatDefault(fresh) { WorkUpdatesSupported = true });
        await vm.LoadDraftDefaultsAsync(memory);
        Assert.Equal(fresh, vm.Fresh);
        Assert.Equal(!fresh, vm.CanChooseWorkUpdates);
        Assert.Null(vm.CurrentChat.Fresh);
        Assert.False(vm.CurrentChat.FreshChanged);
        Assert.Null(vm.CurrentChat.WorkUpdates);
        vm.Fresh = false;
        vm.WorkUpdatesIndex = 1;
        Assert.Equal("on_request", vm.CurrentChat.WorkUpdates);
        Assert.Equal(fresh, vm.CurrentChat.FreshChanged);
    }

    [Fact]
    public void QuietChatPreferenceSurvivesPartialUpdatesAndFreshToggling()
    {
        var chat = ConversationViewModel.FromDto(new() { Id = "chat", Fresh = false, WorkUpdates = "on_request" });
        chat.UpdateFromDto(new() { Title = "Movies" });
        var vm = new Fixture().Create<EditChatDialogViewModel>();
        vm.CurrentChat = chat.ToDto();
        Assert.Equal(1, vm.WorkUpdatesIndex);
        vm.Fresh = true;
        vm.WorkUpdatesIndex = 0;
        Assert.False(vm.CurrentChat.WorkUpdatesChanged);
        vm.Fresh = false;
        Assert.Equal(1, vm.WorkUpdatesIndex);
        vm.WorkUpdatesIndex = 0;
        Assert.True(vm.CurrentChat.WorkUpdatesChanged);
        Assert.Equal("inherit", vm.CurrentChat.WorkUpdates);
    }

    [Fact]
    public async Task NewChatNavigationKeepsTheCreatedDelegationSetting()
    {
        var fixture = new Fixture();
        var vm = fixture.Create<NewChatDialogViewModel>();
        vm.Title = "Delegated chat"; vm.SelectedModel = "model"; vm.Instructions = "Assignment"; vm.DelegationEnabled = true;
        await vm.CreateChat();
        Assert.True(Assert.IsType<ConversationDto>(fixture.Navigation).Delegation?.Enabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AssistantChatHidesTheStandardDraftAndKeepsInheritance(bool standardDraft)
    {
        var fixture = new Fixture();
        var vm = fixture.Create<NewChatDialogViewModel>();
        vm.Title = "Assistant chat";
        vm.Instructions = "Assignment";
        vm.DelegationEnabled = standardDraft;
        vm.ConversationType = "Assistant";
        vm.SelectedAssistant = new AssistantViewModel(new()
        {
            Id = "assistant", Delegation = new() { Enabled = !standardDraft },
        });
        Assert.False(vm.IsStandardConversation);
        await vm.CreateChat();
        Assert.Equal("assistant", fixture.LastCreate?.AssistantId);
        Assert.Null(fixture.LastCreate?.Delegation);
        vm.ConversationType = "Standard";
        Assert.True(vm.IsStandardConversation);
        Assert.Equal(standardDraft, vm.DelegationEnabled);
    }

    [Fact]
    public void AssistantInheritanceIsDisplayedWithoutCreatingAnOverride()
    {
        var fixture = new Fixture();
        var vm = fixture.Create<EditChatDialogViewModel>();
        vm.CurrentChat = new() { Id = "chat", AssistantId = "assistant" };
        Assert.True(vm.DelegationEnabled);
        Assert.Null(vm.CurrentChat.Delegation);
        vm.DelegationEnabled = false;
        Assert.False(vm.CurrentChat.Delegation!.Enabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnresolvedInheritanceIsUnavailableAndCanBeRecovered(bool requestFails)
    {
        var fixture = new Fixture { AssistantListFailure = requestFails, MissingAssistant = !requestFails };
        var vm = fixture.Create<EditChatDialogViewModel>();
        vm.CurrentChat = new() { Id = "chat", AssistantId = "assistant" };
        Assert.False(vm.CanEditDelegation);
        Assert.True(vm.IsDelegationUnavailable);
        Assert.Null(vm.CurrentChat.Delegation);
        fixture.AssistantListFailure = false;
        fixture.MissingAssistant = false;
        await vm.RetryDelegationCommand.ExecuteAsync(null);
        Assert.True(vm.CanEditDelegation);
        Assert.False(vm.IsDelegationUnavailable);
        Assert.True(vm.DelegationEnabled);
        Assert.Null(vm.CurrentChat.Delegation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExplicitOverrideDoesNotDependOnUnavailableInheritance(bool enabled)
    {
        var fixture = new Fixture { AssistantListFailure = true };
        var vm = fixture.Create<EditChatDialogViewModel>();
        vm.CurrentChat = new() { Id = "chat", AssistantId = "assistant", Delegation = new() { Enabled = enabled } };
        Assert.True(vm.CanEditDelegation);
        Assert.False(vm.IsDelegationUnavailable);
        Assert.Equal(enabled, vm.DelegationEnabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChatListEditOnlyAppliesSavedSettingsToTheOriginalServer(bool switchServer)
    {
        var fixture = new Fixture();
        using var vm = fixture.Create<ChatsPageViewModel>();
        var chat = new ConversationViewModel { Id = "chat", Title = "Before", Fresh = true, WorkUpdates = "on_request", HasUnread = true };
        vm.Chats.Add(chat);
        fixture.Edited = new() { Id = "chat", Title = "After", Fresh = false, WorkUpdates = "inherit" };
        if (switchServer)
            fixture.OnUpdate = () => fixture.Endpoint = "https://new.test/v1";

        await ((IAsyncRelayCommand)vm.EditChatCommand).ExecuteAsync(chat);

        Assert.NotNull(fixture.LastUpdate);
        Assert.Null(fixture.LastUpdate.Fresh);
        Assert.Null(fixture.LastUpdate.WorkUpdates);
        Assert.Equal(switchServer ? "Before" : "After", chat.Title);
        Assert.True(chat.HasUnread);
        Assert.True(chat.Fresh);
        Assert.Equal("on_request", chat.WorkUpdates);
    }

    [Fact]
    public async Task ChatListEditSavesExplicitDelegation()
    {
        var fixture = new Fixture();
        using var vm = fixture.Create<ChatsPageViewModel>();
        await ((IAsyncRelayCommand)vm.EditChatCommand).ExecuteAsync(new ConversationViewModel { Id = "chat" });
        Assert.True(fixture.LastUpdate?.Delegation?.Enabled);
    }

    [Fact]
    public async Task NewChatKeepsExistingAssistantOptionsWhenTheirRefreshFails()
    {
        var fixture = new Fixture { AssistantListFailure = true };
        var vm = fixture.Create<NewChatDialogViewModel>();
        var retained = new AssistantViewModel(new() { Id = "assistant" });
        vm.Assistants.Add(retained);
        await vm.LoadAssistants();
        Assert.Same(retained, Assert.Single(vm.Assistants));
        Assert.Contains("Failed to load assistants", fixture.Notification);
    }

    [Fact]
    public async Task ChatListStillLoadsWhenOptionalAssistantNamesFail()
    {
        var fixture = new Fixture { AssistantListFailure = true };
        using var vm = fixture.Create<ChatsPageViewModel>();
        await vm.LoadChats();
        Assert.Equal("chat", Assert.Single(vm.Chats).Id);
        Assert.False(vm.IsLoadingChats);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PartialSummaryPreservesExplicitDelegationAndAuthoritativeNullClearsIt(bool enabled)
    {
        var model = ConversationViewModel.FromDto(new() { Id = "chat", Delegation = new() { Enabled = enabled } });
        model.UpdateFromDto(new() { Id = "chat", Title = "Updated title" });
        Assert.Equal(enabled, model.Delegation?.Enabled);
        var reset = System.Text.Json.JsonSerializer.Deserialize<ConversationDto>("{\"Delegation\":null}")!;
        model.UpdateFromDto(reset);
        Assert.Null(model.Delegation);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "Launch planning")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "Project")]
    public async Task ProjectNameLookupPreservesChatTitleAndAvailability(HttpStatusCode status, string subtitle)
    {
        var fixture = new Fixture { ProjectId = "launch", ProjectStatus = status };
        using var vm = fixture.Create<ChatsPageViewModel>();
        await vm.LoadChats();

        var row = Assert.Single(vm.Chats);
        Assert.Equal("Checklist", row.Title);
        Assert.Equal(subtitle, row.ListSubtitle);
        Assert.False(vm.IsLoadingChats);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task NewChatPreservesExplicitTypeAndOptionalProject(bool inProject, bool withAssistant)
    {
        var fixture = new Fixture();
        var vm = fixture.Create<NewChatDialogViewModel>();
        await vm.LoadProjectsAsync(fixture.ProjectsClient());
        Assert.Equal("No project", vm.SelectedProject?.Name);
        if (inProject) vm.SelectedProject = vm.Projects.Single(p => p.Id == "launch");
        vm.Title = "Checklist";
        vm.Instructions = "Plan the launch";
        vm.ConversationType = withAssistant ? "Assistant" : "Standard";
        if (withAssistant) vm.SelectedAssistant = new AssistantViewModel(new() { Id = "assistant" });
        else vm.SelectedModel = "model";

        Assert.True(await vm.CreateChat());
        Assert.Equal(inProject ? "launch" : null, fixture.LastCreate!.ProjectId);
        Assert.Equal(withAssistant ? "assistant" : null, fixture.LastCreate.AssistantId);
        Assert.Equal(fixture.LastCreate.ProjectId, Assert.IsType<ConversationDto>(fixture.Navigation).ProjectId);
    }

    [Fact]
    public async Task ProjectLookupFailureAllowsStandaloneCreationAndPreservesInvalidDraft()
    {
        var fixture = new Fixture { ProjectStatus = HttpStatusCode.ServiceUnavailable };
        var vm = fixture.Create<NewChatDialogViewModel>();
        await vm.LoadProjectsAsync(fixture.ProjectsClient());
        Assert.Single(vm.Projects);
        Assert.NotEmpty(vm.ProjectStatus);
        vm.Title = "Draft title";
        Assert.False(await vm.CreateChat());
        Assert.NotEmpty(vm.CreateError);
        Assert.Equal("Draft title", vm.Title);
        vm.SelectedModel = "model";
        vm.Instructions = "Notes";
        Assert.True(await vm.CreateChat());
        Assert.Null(fixture.LastCreate!.ProjectId);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.OK, "")]
    [InlineData("launch", HttpStatusCode.OK, "Launch planning")]
    [InlineData("missing", HttpStatusCode.OK, "Project name unavailable")]
    [InlineData("launch", HttpStatusCode.ServiceUnavailable, "Project name unavailable")]
    public async Task EditChatDisplaysMembershipWithoutChangingIt(string? id, HttpStatusCode status, string label)
    {
        var fixture = new Fixture { ProjectStatus = status };
        var vm = fixture.Create<EditChatDialogViewModel>();
        vm.CurrentChat = new() { Id = "chat", ProjectId = id };
        await vm.LoadProjectNameAsync(fixture.ProjectsClient());
        Assert.Equal(id != null, vm.HasProject);
        Assert.Equal(label, vm.ProjectName);
        Assert.Equal(id, vm.CurrentChat.ProjectId);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.Conflict)]
    public async Task MovingTheTargetChatUpdatesItsRowOnlyAfterTheServerAccepts(HttpStatusCode status)
    {
        var fixture = new Fixture { ProjectStatus = status };
        using var vm = fixture.Create<ChatsPageViewModel>();
        var chat = ConversationViewModel.FromDto(new() { Id = "chat", Title = "Checklist", Model = "model" });
        var other = ConversationViewModel.FromDto(new() { Id = "other", Title = "Unrelated" });
        vm.Chats.Add(chat);
        vm.Chats.Add(other);
        vm.SelectedChat = other;
        var project = new GaiaProject("launch", "Launch planning", null, "default", 1, false, null);
        if (status == HttpStatusCode.Conflict)
        {
            await Assert.ThrowsAsync<GaiaApiException>(() => vm.MoveChatAsync(chat, project));
            Assert.False(chat.IsProjectChat);
        }
        else
        {
            await vm.MoveChatAsync(chat, project);
            Assert.Equal("Launch planning", chat.ListSubtitle);
            await vm.MoveChatAsync(chat, project);
            await vm.MoveChatAsync(chat, null);
            Assert.False(chat.IsProjectChat);
            Assert.Equal("model", chat.ListSubtitle);
        }

        Assert.Equal(status == HttpStatusCode.Conflict ? 1 : 2, fixture.MoveRequests.Count);
        Assert.Equal("launch", fixture.MoveRequests[0]);
        if (status == HttpStatusCode.NoContent) Assert.Null(fixture.MoveRequests[1]);
        Assert.Equal("Checklist", chat.Title);
        Assert.Same(other, vm.SelectedChat);
        Assert.False(other.IsProjectChat);
    }

    [Fact]
    public async Task ChatListRetryDistinguishesOfflineFromEmptyAndPreservesPins()
    {
        var fixture = new Fixture { ChatListFailure = true };
        using var vm = fixture.Create<ChatsPageViewModel>();
        await vm.LoadChats();

        Assert.True(vm.ChatListLoadFailed);
        Assert.False(vm.ShouldShowEmptyState);

        fixture.ChatListFailure = false;
        fixture.Conversations = [new() { Id = "pinned", PinRevision = 1, PinnedAt = DateTimeOffset.UtcNow }];
        await vm.LoadChats();
        Assert.False(vm.ChatListLoadFailed);
        var pinned = vm.SelectedChat = Assert.Single(vm.PinnedChats);

        fixture.ChatListFailure = true;
        await vm.LoadChats();
        Assert.True(vm.ChatListLoadFailed);
        Assert.Same(pinned, vm.SelectedChat);
        Assert.Same(pinned, Assert.Single(vm.PinnedChats));

        fixture.ChatListFailure = false;
        fixture.Conversations = [];
        await vm.LoadChats();
        Assert.False(vm.ChatListLoadFailed);
        Assert.True(vm.ShouldShowEmptyState);
        Assert.Null(vm.SelectedChat);
    }

    [Fact]
    public async Task PersonalPinsObserveIndependentRevisionsAndNeverDuplicateRecentRows()
    {
        var timestamp = DateTimeOffset.UtcNow;
        var fixture = new Fixture
        {
            Conversations =
            [
                new() { Id = "second", PinRevision = 4, PinnedAt = timestamp, SummaryVersion = 7, HasUnread = true },
                new() { Id = "first", PinRevision = 2, PinnedAt = timestamp, Fresh = true },
                new() { Id = "recent", PinRevision = 0, Timestamp = timestamp.UtcDateTime },
                new() { Id = "legacy", Timestamp = timestamp.UtcDateTime.AddDays(-1) }
            ]
        };
        using var vm = fixture.Create<ChatsPageViewModel>();
        await vm.LoadChats();
        Assert.Equal(["first", "second"], vm.PinnedChats.Select(chat => chat.Id));
        Assert.Equal(["recent", "legacy"], vm.RecentChats.Select(chat => chat.Id));
        Assert.False(vm.RecentChats[^1].CanPin);
        Assert.True(vm.PinnedChats[0].IsFresh);
        vm.SelectedChat = vm.PinnedChats[1];
        fixture.Publish(new() { Id = "second", SummaryVersion = 8, Title = "Fresh title" });
        fixture.Publish(new() { Id = "second", SummaryVersion = 6, PinRevision = 5, PinnedAt = null });
        Assert.Equal("Fresh title", vm.SelectedChat.Title);
        Assert.True(vm.SelectedChat.HasUnread);
        Assert.True(vm.SelectedChat.IsPinned);
        await vm.LoadChats();
        Assert.Equal("Fresh title", vm.SelectedChat.Title);
        fixture.Publish(new() { Id = "second", SummaryVersion = 9, PinRevision = 5, PinnedAt = null });
        Assert.Same(vm.SelectedChat, vm.RecentChats[^1]);
        Assert.Single(vm.PinnedChats);
        Assert.Equal(4, vm.RecentChats.Count + vm.PinnedChats.Count);
    }

    [Fact]
    public async Task SameTitleAcrossGroupsShowsLocalActivityUntilRenamed()
    {
        var timestamp = new DateTime(2026, 1, 15, 14, 30, 0, DateTimeKind.Utc);
        var fixture = new Fixture
        {
            Conversations =
            [
                new() { Id = "earlier", Title = "Release", Timestamp = timestamp, PinRevision = 1, PinnedAt = timestamp },
                new() { Id = "later", Title = "release", LastActivityAt = timestamp.AddHours(1), PinRevision = 0 },
                new() { Id = "unique", Title = "Travel", Timestamp = timestamp, PinRevision = 0 }
            ]
        };
        using var vm = fixture.Create<ChatsPageViewModel>();
        await vm.LoadChats();

        var earlier = Assert.Single(vm.PinnedChats);
        var later = vm.RecentChats[0];
        Assert.Equal(timestamp.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture), earlier.ActivityHint);
        Assert.Contains(earlier.ActivityHint, earlier.ActionsLabel);
        Assert.NotEqual(earlier.ActivityHint, later.ActivityHint);
        Assert.Empty(vm.RecentChats[1].ActivityHint);

        fixture.Publish(new() { Id = "later", LastActivityAt = timestamp.AddHours(2) });
        Assert.Equal(timestamp.AddHours(2).ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture), later.ActivityHint);

        fixture.Publish(new() { Id = "later", Title = "Android release" });
        Assert.Empty(earlier.ActivityHint);
        Assert.Empty(later.ActivityHint);
        Assert.Equal("Actions for Android release", later.ActionsLabel);
    }

    [Fact]
    public async Task MatchingTitlesKeepNumbersAcrossPinAndActivityChangesEvenAtTheSameTime()
    {
        var timestamp = DateTime.UtcNow;
        var fixture = new Fixture
        {
            Conversations =
            [
                new() { Id = "b", Title = "Release", Timestamp = timestamp, PinRevision = 1, PinnedAt = timestamp },
                new() { Id = "a", Title = "release", Timestamp = timestamp, PinRevision = 0 }
            ]
        };
        using var vm = fixture.Create<ChatsPageViewModel>();
        await vm.LoadChats();
        var first = Assert.Single(vm.RecentChats);
        var second = Assert.Single(vm.PinnedChats);

        Assert.Equal("release (1)", first.DisplayTitle);
        Assert.Equal("Release (2)", second.DisplayTitle);
        Assert.Contains("Release (2)", second.ActionsLabel);
        Assert.Equal("Release", second.ToDto().Title);

        fixture.Publish(new() { Id = "b", PinRevision = 2, LastActivityAt = timestamp.AddDays(1) });
        Assert.Equal("Release (2)", vm.RecentChats[0].DisplayTitle);
        fixture.Publish(new() { Id = "a", Title = "Travel" });
        Assert.Equal("Release", second.DisplayTitle);
    }

    [Fact]
    public async Task FullRefreshWithdrawsUnsupportedActionsWhilePartialSummariesPreserveThem()
    {
        var fixture = new Fixture
        {
            Conversations = [new()
            {
                Id = "chat", SummaryVersion = 3, PinRevision = 1, PinnedAt = DateTimeOffset.UtcNow,
                MessagePagingSupported = true
            }]
        };
        using var vm = fixture.Create<ChatsPageViewModel>();
        await vm.LoadChats();
        var chat = Assert.Single(vm.PinnedChats);

        fixture.Publish(new() { Id = "chat", SummaryVersion = 4, Title = "Updated" });
        Assert.True(chat.IsPinned);
        Assert.True(chat.MessagePagingSupported);

        var pending = new TaskCompletionSource<Conversation>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.PinResponse = pending.Task;
        var unpin = vm.TogglePinAsync(chat);
        fixture.Publish(new() { Id = "chat", SummaryVersion = 5, MessagePagingSupported = true });
        pending.SetResult(new() { Id = "chat", PinRevision = 2 });
        await unpin;
        Assert.Same(chat, Assert.Single(vm.RecentChats));
        Assert.False(chat.CanChangePin);
        Assert.True(chat.MessagePagingSupported);

        fixture.Publish(new() { Id = "chat", SummaryVersion = 6, PinRevision = 3, PinnedAt = DateTimeOffset.UtcNow });
        Assert.Same(chat, Assert.Single(vm.PinnedChats));

        fixture.Conversations = [new() { Id = "chat", SummaryVersion = 6, Title = "Updated" }];
        await vm.LoadChats();
        Assert.Same(chat, Assert.Single(vm.RecentChats));
        Assert.False(chat.CanChangePin);
        Assert.Null(chat.MessagePagingSupported);
    }

    [Fact]
    public async Task PinChangesPreserveEqualActivityOrderAndRefreshAvailableActions()
    {
        var timestamp = new DateTime(2026, 1, 15, 14, 30, 0, DateTimeKind.Utc);
        var fixture = new Fixture
        {
            Conversations =
            [
                new() { Id = "first", Timestamp = timestamp },
                new() { Id = "second", Timestamp = timestamp }
            ]
        };
        using var vm = fixture.Create<ChatsPageViewModel>();
        await vm.LoadChats();

        var chat = vm.Chats[0];
        var notifications = new HashSet<string?>();
        chat.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        Assert.False(chat.CanChangePin);

        fixture.Publish(new() { Id = "first", PinRevision = 1, PinnedAt = timestamp });
        Assert.Same(chat, Assert.Single(vm.PinnedChats));
        Assert.Contains(nameof(ConversationViewModel.CanChangePin), notifications);
        Assert.True(chat.CanChangePin);
        Assert.Same(chat, vm.Chats[0]);

        fixture.Publish(new() { Id = "first", PinRevision = 2, PinnedAt = null });
        Assert.Same(chat, vm.RecentChats[0]);
        Assert.Same(chat, vm.Chats[0]);

        fixture.Publish(new() { Id = "first", Source = "worker" });
        Assert.False(chat.CanChangePin);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PinWaitsForOneAuthoritativeWriteAndDropsObsoleteResults(bool changeServer)
    {
        var fixture = new Fixture { Conversations = [new() { Id = "chat", PinRevision = 0 }] };
        using var vm = fixture.Create<ChatsPageViewModel>();
        await vm.LoadChats();
        var chat = Assert.Single(vm.RecentChats);
        var pending = new TaskCompletionSource<Conversation>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.PinResponse = pending.Task;
        var pin = vm.TogglePinAsync(chat);
        Assert.True(chat.PinPending);
        await vm.TogglePinAsync(chat);
        Assert.Equal(1, fixture.PinWrites);
        Assert.False(chat.IsPinned);
        if (changeServer)
            fixture.Endpoint = "https://other.test";
        pending.SetResult(new() { Id = "chat", PinRevision = 1, PinnedAt = DateTimeOffset.UtcNow });
        await pin;
        Assert.False(chat.PinPending);
        Assert.Equal(!changeServer, chat.IsPinned);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PinReconcilesUncertainOutcomesWithoutRetrying(bool applied)
    {
        var fixture = new Fixture
        {
            Conversations = [new() { Id = "chat", PinRevision = 0 }],
            PinResponse = Task.FromException<Conversation>(applied ? new TimeoutException() :
                new GaiaApiException("conflict", HttpStatusCode.Conflict)),
            PinRead = new() { Id = "chat", PinRevision = 2, PinnedAt = applied ? DateTimeOffset.UtcNow : null }
        };
        using var vm = fixture.Create<ChatsPageViewModel>();
        await vm.LoadChats();
        var chat = Assert.Single(vm.RecentChats);
        await vm.TogglePinAsync(chat);
        Assert.Equal(1, fixture.PinWrites);
        Assert.Equal(2, chat.PinRevision);
        Assert.Equal(applied, chat.IsPinned);
        Assert.False(chat.PinPending);
        if (!applied)
            Assert.Contains("another device", fixture.Notification);
    }

    private sealed class ProjectResponse(HttpStatusCode status, List<string?> moveRequests) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method == HttpMethod.Put)
            {
                Assert.Equal("/v1/projects/conversations/chat", request.RequestUri!.AbsolutePath);
                using var body = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
                moveRequests.Add(body.RootElement.GetProperty("projectId").GetString());
                return new HttpResponseMessage(status);
            }
            Assert.Equal("/v1/projects", request.RequestUri!.AbsolutePath);
            return new HttpResponseMessage(status)
            {
                Content = new StringContent("""[{"id":"launch","name":"Launch planning","memoryMode":"default"}]""")
            };
        }
    }

    private sealed class Fixture
    {
        public object? Navigation;
        public List<Conversation>? Conversations;
        public Task<Conversation>? PinResponse;
        public Conversation? PinRead;
        public int PinWrites;
        private readonly GaiaDesktop.Services.Events.EventAggregator events = new();
        public void Publish(ConversationDto chat) => events.PublishChatUpdated(new() { Conversation = chat });
        public UpdateConversationParams? LastUpdate;
        public CreateConversationParams? LastCreate;
        public string? ProjectId;
        public List<string?> MoveRequests { get; } = [];
        public HttpStatusCode ProjectStatus = HttpStatusCode.OK;
        public string Endpoint = "https://gaia.test/v1";
        public Action? OnUpdate;
        public ConversationDto? Edited;
        public bool AssistantListFailure;
        public bool ChatListFailure;
        public bool MissingAssistant;
        public string? Notification;
        public T Create<T>()
        {
            var constructor = typeof(T).GetConstructors().Single();
            return (T)constructor.Invoke(constructor.GetParameters().Select(parameter => Stub(parameter.ParameterType)).ToArray());
        }
        public ProjectsClient ProjectsClient() => (ProjectsClient)Stub(typeof(ProjectsClient));

        private object Stub(Type contract)
        {
            if (contract == typeof(GaiaDesktop.Shared.Models.Chat.ChatComposerDraftSession))
                return new GaiaDesktop.Shared.Models.Chat.ChatComposerDraftSession(new GaiaDesktop.Services.Events.EventAggregator());

            if (contract == typeof(GaiaDesktop.Shared.Services.Events.IEventAggregator))
                return events;
            if (contract == typeof(ProjectsClient))
                return new ProjectsClient(new HttpClient(new ProjectResponse(ProjectStatus, MoveRequests)),
                    (IGaiaEndpointProvider)Stub(typeof(IGaiaEndpointProvider)),
                    (IGaiaTokenProvider)Stub(typeof(IGaiaTokenProvider)),
                    (IGaiaAuthRefreshHandler)Stub(typeof(IGaiaAuthRefreshHandler)));

            var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = (method, args) =>
            {
                if (method.Name == "get_ApiBaseUrl") return Endpoint;
                if (method.Name == "GetAccessToken") return "fixture-token";
                if (method.Name == "CreateConversationAsync")
                {
                    var request = (CreateConversationParams)args![0]!;
                    LastCreate = request;
                    return Task.FromResult<Conversation?>(new() { Id = "chat", Title = request.Title, ProjectId = request.ProjectId, Model = request.Model ?? "", Delegation = request.Delegation });
                }
                if (method.Name == "NavigateTo" && args?.Length == 2) Navigation = args[1];
                if (method.Name == "GetAssistantsAsync") return AssistantListFailure
                    ? Task.FromException<List<Assistant>>(new HttpRequestException("Assistant list unavailable"))
                    : Task.FromResult(MissingAssistant ? new List<Assistant>() : new List<Assistant> { new() { Id = "assistant", Delegation = new() { Enabled = true } } });
                if (method.Name == "SetPinAsync")
                {
                    PinWrites++;
                    return PinResponse;
                }
                if (method.Name == "GetConversationByIdAsync") return Task.FromResult(PinRead);
                if (method.Name == "GetConversationsAsync" && ChatListFailure)
                    return Task.FromException<List<Conversation>>(new HttpRequestException("Offline"));
                if (method.Name == "GetConversationsAsync") return Task.FromResult(Conversations ?? new List<Conversation> { new() { Id = "chat", Title = "Checklist", ProjectId = ProjectId, AssistantId = "assistant" } });
                if (method.Name == "Display") { Notification = (string)args![0]!; return null; }
                if (method.Name == "ShowEditChatDialogAsync")
                    return Task.FromResult<ChatSettingsResult?>(new(Edited ?? new() { Id = "chat", Delegation = new() { Enabled = true } }));
                if (method.Name == "UpdateConversationAsync")
                {
                    LastUpdate = (UpdateConversationParams)args![0]!;
                    OnUpdate?.Invoke();
                    return Task.FromResult(true);
                }
                return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            };
            return proxy;
        }
    }
}
