using Gaia.Sdk.Contracts.Dto.Subagents;
using GaiaDesktop.Shared.Services.Subagents;
using GaiaDesktop.Shared.ViewModels.Subagents;
using Gaia.Sdk.Conversations;
using GaiaDesktop.Services.Conversations;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using Gaia.Sdk.Contracts.Models.Conversations;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Models.Chat;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Runs;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;
using System.Reflection;
using System.Globalization;
using System.Net;
using Gaia.Sdk.Core;

namespace GaiaDesktop.Tests;

public sealed class ConversationHistoryLoadingTests
{
    [Fact]
    public async Task ConversationOverviewDeduplicatesRetainedWorkersAndKeepsTheirDraftWhenAnEarlierTaskDisappears()
    {
        using var fixture = new Fixture();
        fixture.Activities = [new(new() { Id = "old-parent", ConversationId = "conversation", Status = "completed" },
            [new() { Id = "retained", Name = "Old projection", ParentRunId = "old-parent", ConversationId = "child", State = "open", Revision = 1,
                CurrentRunId = "old-run", CurrentRunStatus = "running", Task = "Earlier assignment" }]),
            new(new() { Id = "new-parent", ConversationId = "conversation", Status = "running" },
            [new() { Id = "retained", Name = "Reviewer", ParentRunId = "old-parent", ConversationId = "child", State = "open", Revision = 2,
                CurrentRunId = "new-run", CurrentRunStatus = "running", Task = "Current assignment" }])];
        await fixture.Page.LoadMessages();
        var worker = Assert.Single(fixture.Page.ConversationSubagents);
        Assert.Equal("Reviewer", worker.DisplayName);
        Assert.Equal("Current assignment", worker.CurrentTask);
        Assert.Equal("Working", worker.StatusLabel);
        Assert.Equal(0, fixture.Page.SubagentTaskGroups.Single(group => group.ParentRunId == "old-parent").ActiveCount);
        Assert.Equal(1, fixture.Page.SubagentTaskGroups.Single(group => group.ParentRunId == "new-parent").ActiveCount);
        worker.FollowUpText = "Keep this unsent instruction";
        fixture.Activities = [fixture.Activities[1]];
        await fixture.Page.RefreshSubagentsCommand.ExecuteAsync(null);
        Assert.Same(worker, Assert.Single(fixture.Page.ConversationSubagents));
        Assert.Equal("Keep this unsent instruction", worker.FollowUpText);
        Assert.Equal("1 subagent shown from recent tasks", fixture.Page.ConversationSubagentSummary);
        await fixture.Page.InitializeInstantChat();
        Assert.Empty(fixture.Page.ConversationSubagents);
    }

    [Fact]
    public async Task RetainedWorkerAcceptsTheFreshActiveParentBeforeThatParentHasWorkers()
    {
        using var fixture = new Fixture();
        fixture.Page.CurrentConversation.Delegation = new() { Enabled = true };
        fixture.ActiveParentRunId = "fresh-parent";
        fixture.Activities = [new(new() { Id = "origin", ConversationId = "conversation", Status = "completed" },
            [new() { Id = "retained", ParentRunId = "origin", ConversationId = "child", State = "open" }])];
        await fixture.Page.LoadMessages();
        var worker = Assert.Single(fixture.Page.ConversationSubagents);
        Assert.False(Assert.Single(Assert.Single(fixture.Page.SubagentTaskGroups).Workers).CanFollowUp);
        worker.FollowUpText = "Continue the assignment";
        Assert.True(worker.CanFollowUp);
        Assert.Equal("fresh-parent", typeof(SubagentWorkerViewModel).GetField("_activeParentRunId", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(worker));
        fixture.ActiveParentRunId = null;
        fixture.Activities[0].ParentRun.Status = "running"; // The later active-parent query supersedes an earlier overview.
        await fixture.Page.RefreshSubagentsCommand.ExecuteAsync(null);
        Assert.False(worker.CanFollowUp);
    }

    [Fact]
    public async Task RunLaunchersRetainSharedParentWorkersAndApprovalHistory()
    {
        using var fixture = new Fixture();
        var availabilityNotifications = new List<bool>();
        fixture.Page.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(fixture.Page.HasConversationSubagents))
                availabilityNotifications.Add(fixture.Page.HasConversationSubagents);
        };
        fixture.Response = Task.FromResult<IReadOnlyList<ChatMessage>>([
            new() { Id = "question", ConversationId = "conversation", Role = "user", Content = [new() { Type = "text", Text = "Compare the two reports" }] }]);
        fixture.Activities = [new(new() { Id = "first", TriggerMessageId = "question", ConversationId = "conversation", Status = "running" },
            [new() { Id = "working", ParentRunId = "first", ConversationId = "child", State = "open", CurrentRunId = "child-run", CurrentRunStatus = "running", CurrentRunStatusDetail = "waiting_for_approval", CreatedAt = DateTimeOffset.Parse("2026-10-21T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture) }]),
            new(new() { Id = "second", ConversationId = "conversation", Status = "completed" },
                [new() { Id = "settled", ParentRunId = "second", ConversationId = "history", State = "closed" }])];
        await fixture.Page.LoadMessages();

        Assert.True(fixture.Page.HasConversationSubagents);
        Assert.Contains(true, availabilityNotifications);
        var group = fixture.Page.SubagentTaskGroups.Single(item => item.ParentRunId == "first");
        Assert.Equal(1, group.ApprovalCount);
        Assert.Equal("Compare the two reports", group.ParentTitle);
        Assert.Contains("running", group.ParentSummary);
        Assert.Same(group, fixture.Page.TimelineMessages.OfType<SubagentActivityMessageViewModel>().Single(item => item.ParentRunId == "first"));

        fixture.Activities[0].Workers[0].State = "closed";
        await fixture.Page.RefreshSubagentsCommand.ExecuteAsync(null);
        Assert.Same(group, fixture.Page.SubagentTaskGroups.Single(item => item.ParentRunId == "first"));
        Assert.Equal(0, group.ApprovalCount);
        Assert.Equal(2, fixture.Page.SubagentTaskGroups.Count);
        await fixture.Page.InitializeInstantChat();
        Assert.False(fixture.Page.HasConversationSubagents);
        Assert.False(availabilityNotifications.Last());
        Assert.Empty(fixture.Page.SubagentTaskGroups);
    }

    [Fact]
    public async Task FailedHistoryLoadPropagatesAndRetryReplacesHistory()
    {
        using var fixture = new Fixture();
        fixture.Page.Messages.Add(new ChatMessageViewModel(new ChatMessageDto { Id = "retained", Role = "assistant" }));
        var failure = new HttpRequestException("History unavailable");
        fixture.Response = Task.FromException<IReadOnlyList<ChatMessage>>(failure);

        Assert.Same(failure, await Assert.ThrowsAsync<HttpRequestException>(() => fixture.Page.LoadMessages()));
        Assert.Equal("retained", Assert.Single(fixture.Page.Messages).Id);

        fixture.Response = Task.FromResult<IReadOnlyList<ChatMessage>>([
            new() { Id = "loaded", ConversationId = "conversation", Role = "assistant", Content = [] }]);
        await fixture.Page.LoadMessages();
        Assert.Equal("loaded", Assert.Single(fixture.Page.Messages).Id);
    }

    [Fact]
    public async Task SuccessfulEmptyHistoryRemainsSuccessful()
    {
        using var fixture = new Fixture();
        await fixture.Page.LoadMessages();
        Assert.Empty(fixture.Page.Messages);
    }

    [Fact]
    public async Task EndingConversationRecoveryClearsObservedWorkersAndOldError()
    {
        using var fixture = new Fixture();
        fixture.Activities = [new(new() { Id = "parent", ConversationId = "conversation", Status = "completed" },
            [new() { Id = "worker", ParentRunId = "parent", RootRunId = "parent", ConversationId = "child", State = "closed" }])];
        await fixture.Page.LoadMessages();
        var row = Assert.Single(fixture.Page.TimelineMessages.OfType<SubagentActivityMessageViewModel>());
        var changes = 0;
        row.Workers.CollectionChanged += (_, _) => changes++;
        fixture.ActivitiesResponse = Task.FromException<IReadOnlyList<SubagentActivity>>(new HttpRequestException("Old activity failure"));
        await fixture.Page.RefreshSubagentsCommand.ExecuteAsync(null);
        Assert.True(fixture.Page.HasSubagentError);
        await fixture.Page.InitializeInstantChat();
        Assert.Empty(row.Workers);
        Assert.True(changes > 0);
        Assert.False(fixture.Page.HasSubagentError);
    }

    [Fact]
    public async Task RemovingAParentClearsTheWorkersObservedByItsInspector()
    {
        using var fixture = new Fixture();
        fixture.Activities = [new(new() { Id = "parent", ConversationId = "conversation", Status = "completed" },
            [new() { Id = "worker", ParentRunId = "parent", RootRunId = "parent", ConversationId = "child", State = "closed" }])];
        await fixture.Page.LoadMessages();
        var row = Assert.Single(fixture.Page.TimelineMessages.OfType<SubagentActivityMessageViewModel>());
        var changes = 0;
        row.Workers.CollectionChanged += (_, _) => changes++;
        fixture.Activities = [];
        await fixture.Page.RefreshSubagentsCommand.ExecuteAsync(null);
        Assert.Empty(row.Workers);
        Assert.True(changes > 0);
        Assert.Empty(fixture.Page.TimelineMessages.OfType<SubagentActivityMessageViewModel>());
    }

    [Fact]
    public async Task ActiveParentRecoveryDoesNotBlockChildInspectorLoading()
    {
        using var fixture = new Fixture();
        var parent = new TaskCompletionSource<ChatResponseDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Recovery = parent.Task;
        fixture.Activities = [new(new RunDto { Id = "parent", ConversationId = "conversation", Status = "running", StatusDetail = "waiting_for_subagents" },
            [new SubagentDto { Id = "worker", ParentRunId = "parent", RootRunId = "parent", ConversationId = "child", State = "open" }])];

        await fixture.Page.LoadMessages(recoverInBackground: true).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(parent.Task.IsCompleted);
        Assert.True(fixture.Page.IsTyping);
        Assert.Same(fixture.Page.StopGeneratingResponseCommand, fixture.Page.CurrentCommand);
        Assert.False(fixture.Page.CurrentCommand.CanExecute(null));
        var activity = Assert.Single(fixture.Page.TimelineMessages.OfType<SubagentActivityMessageViewModel>());
        Assert.Equal("worker", Assert.Single(activity.Workers).Id);
    }

    [Fact]
    public async Task OverlappingSubagentRefreshSkipsBusyGateAndNextRefreshStillRuns()
    {
        using var fixture = new Fixture();
        await fixture.Page.LoadMessages();
        var pending = new TaskCompletionSource<IReadOnlyList<SubagentActivity>>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.ActivitiesResponse = pending.Task;
        var refresh = fixture.Page.RefreshSubagentsCommand;
        var first = refresh.ExecuteAsync(null);
        try
        {
            Assert.False(first.IsCompleted);
            await refresh.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(first.IsCompleted);
        }
        finally
        {
            pending.TrySetResult([]);
            await first;
        }

        fixture.ActivitiesResponse = null;
        fixture.Activities = [new(new() { Id = "next", ConversationId = "conversation", Status = "running" }, [])];
        await refresh.ExecuteAsync(null);
        Assert.Equal("next", Assert.Single(fixture.Page.SubagentTaskGroups).ParentRunId);
    }

    [Fact]
    public async Task FirstChatCreationDoesNotAwaitOptionalSubagentDiscovery()
    {
        using var fixture = new Fixture();
        var discovery = new TaskCompletionSource<IReadOnlyList<SubagentActivity>>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.ActivitiesResponse = discovery.Task;
        fixture.Page.CurrentConversation = new() { Id = null, Model = "model", Instructions = "Saved instructions" };
        var create = typeof(ChatPageViewModel).GetMethod("PrepareConversationAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        try
        {
            await ((Task)create.Invoke(fixture.Page, ["First message", CancellationToken.None])!).WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal("created", fixture.Page.CurrentConversation.Id);
            Assert.False(discovery.Task.IsCompleted);
        }
        finally { discovery.TrySetResult([]); }
    }

    [Fact]
    public async Task RecoveredParent_EnablesStopOnlyAfterValidatedRunPublication()
    {
        using var fixture = new Fixture();
        var parent = new TaskCompletionSource<ChatResponseDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Recovery = parent.Task;
        fixture.Page.IsActiveViewModel = true;
        var loading = fixture.Page.LoadMessages();
        Assert.True(fixture.Page.IsTyping);
        Assert.False(fixture.Page.CurrentCommand.CanExecute(null));
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)fixture.Page.CurrentCommand).ExecuteAsync(null);
        Assert.Null(fixture.CancelledConversation);
        fixture.PublishRun("conversation", "recovered-parent");
        Assert.True(fixture.Page.CurrentCommand.CanExecute(null));
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)fixture.Page.CurrentCommand).ExecuteAsync(null);
        Assert.Equal("conversation", fixture.CancelledConversation);
        parent.SetResult(null);
        await loading;
        Assert.False(fixture.Page.IsTyping);
        Assert.Same(fixture.Page.SendMessageCommand, fixture.Page.CurrentCommand);
    }

    [Fact]
    public async Task RecoveryFromAnotherConversationCannotEnableStop()
    {
        using var fixture = new Fixture();
        var parent = new TaskCompletionSource<ChatResponseDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Recovery = parent.Task;
        fixture.Page.IsActiveViewModel = true;
        var loading = fixture.Page.LoadMessages();
        fixture.PublishRun("another-conversation", "another-parent");
        Assert.False(fixture.Page.CurrentCommand.CanExecute(null));
        Assert.Null(fixture.CancelledConversation);
        parent.SetResult(null);
        await loading;
    }

    [Fact]
    public async Task StopReportsWhenTheRegisteredRunIsNoLongerActive()
    {
        using var fixture = new Fixture();
        fixture.CanCancel = false;
        fixture.Page.IsTyping = true;
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)fixture.Page.CurrentCommand).ExecuteAsync(null);
        Assert.Contains("No active response", fixture.Notification);
    }

    [Fact]
    public async Task DelayedRegistrationCannotEnableStopForReplacementRecovery()
    {
        using var fixture = new Fixture();
        fixture.Recovery = new TaskCompletionSource<ChatResponseDto?>(TaskCreationOptions.RunContinuationsAsynchronously).Task;
        fixture.Page.IsActiveViewModel = true;
        await fixture.Page.LoadMessages(recoverInBackground: true);
        fixture.HoldDispatch = true;
        fixture.PublishRun("conversation", "previous-parent");
        await fixture.Page.LoadMessages(recoverInBackground: true);
        fixture.FlushDispatch();
        Assert.True(fixture.Page.IsTyping);
        Assert.False(fixture.Page.CurrentCommand.CanExecute(null));
        Assert.Null(fixture.CancelledConversation);
    }

    [Fact]
    public async Task RecoveredParent_ContextChangeClearsTypingWithoutChangingTheNextResponse()
    {
        using var fixture = new Fixture();
        var parent = new TaskCompletionSource<ChatResponseDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Recovery = parent.Task;
        var loading = fixture.Page.LoadMessages();
        Assert.True(fixture.Page.IsTyping);
        typeof(ChatPageViewModel).GetMethod("InvalidateApprovalContext", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(fixture.Page, null);
        Assert.False(fixture.Page.IsTyping);
        fixture.Page.IsTyping = true;
        await loading;
        Assert.True(fixture.Page.IsTyping);
    }

    [Theory]
    [InlineData("prior", 3, "child", "first", 1, 3)]
    [InlineData("missing", 3, "child", "first", 1, 2)]
    [InlineData(null, 4, "child", "first", 1, 0)]
    [InlineData(null, null, "other", "first", 1, 1)]
    [InlineData(null, null, null, "first", 1, 2)]
    [InlineData(null, null, null, null, 2, 3)]
    [InlineData(null, null, null, null, null, 3)]
    public void RealtimeMessagesPreferPreviousEntryThenSessionIndexThenTimelineThenSequence(
        string? previousEntryId, int? entryIndex, string? timelineItemId, string? previousItemId,
        int? receivedSequence, int expectedIndex)
    {
        using var fixture = new Fixture();
        var page = fixture.Page;
        page.Messages.Add(new()
        {
            RealtimeTimelineItemId = "first", RealtimePreviousItemId = "child",
            RealtimeSessionId = "other-session", RealtimeEntryIndex = 9, RealtimeReceivedSequence = 9,
        });
        page.Messages.Add(new() { RealtimeSessionId = "session", RealtimeEntryIndex = 3, RealtimeReceivedSequence = 1 });
        page.Messages.Add(new()
        {
            RealtimeSessionId = "session", RealtimeEntryId = "prior", RealtimeEntryIndex = 4, RealtimeReceivedSequence = 2,
        });
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(new
        {
            sessionId = "session", entryId = "new", previousEntryId, entryIndex, timelineItemId, previousItemId, receivedSequence,
        });
        var metadata = typeof(ChatPageViewModel).GetMethod("GetRealtimeTimelineMetadata", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [payload]);
        var message = new ChatMessageDto { Id = "result", Role = "assistant", ConversationId = "conversation" };

        typeof(ChatPageViewModel).GetMethod("CompleteRealtimeMessage", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(page, [message, metadata]);

        Assert.Equal(4, page.Messages.Count);
        Assert.Equal("result", page.Messages[expectedIndex].Id);
    }

    [Fact]
    public void LiveLaunchersStayWithTheirParentRepliesAcrossLaterTurns()
    {
        using var fixture = new Fixture();
        var currentRun = typeof(ChatPageViewModel).GetField("_currentRunId", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var currentMessage = typeof(ChatPageViewModel).GetField("_activeRunAssistantMessage", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var ensure = typeof(ChatPageViewModel).GetMethod("EnsureActiveRunAssistantMessage", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var first = (ChatMessageViewModel)ensure.Invoke(fixture.Page, [null])!;
        Assert.Null(first.SourceRunId);
        currentRun.SetValue(fixture.Page, "first");
        Assert.Same(first, ensure.Invoke(fixture.Page, [null]));
        fixture.Page.Messages.Add(new() { Id = "next-user", Role = "user" });
        currentMessage.SetValue(fixture.Page, null);
        currentRun.SetValue(fixture.Page, "second");
        var second = (ChatMessageViewModel)ensure.Invoke(fixture.Page, [null])!;
        Assert.Equal("first", first.SourceRunId);
        Assert.Equal("second", second.SourceRunId);
        typeof(ChatPageViewModel).GetMethod("ApplySubagentActivities", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(fixture.Page,
            [new SubagentActivity[] { new(new() { Id = "first", ResultMessageId = "saved-first" }, []), new(new() { Id = "second", ResultMessageId = "saved-second" }, []) }]);
        typeof(ChatPageViewModel).GetMethod("SynchronizeTimelineMessages", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(fixture.Page, null);
        var timeline = fixture.Page.TimelineMessages.ToList();
        Assert.Equal(3, timeline.Count);
        Assert.Same(first, timeline[0]);
        Assert.Equal("first", first.SubagentActivity!.ParentRunId);
        Assert.Equal("next-user", timeline[1].Id);
        Assert.Same(second, timeline[2]);
        Assert.Equal("second", second.SubagentActivity!.ParentRunId);
        Assert.DoesNotContain(timeline, message => message is SubagentActivityMessageViewModel);
        typeof(ChatPageViewModel).GetMethod("StopSubagentRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(fixture.Page, null);
        Assert.Null(first.SubagentActivity);
        Assert.Null(second.SubagentActivity);
    }

    [Fact]
    public async Task ActiveLiveLaunchersShareTheirSpokenAcknowledgementUntilCanonicalResultsArrive()
    {
        using var fixture = new Fixture();
        fixture.Response = Task.FromResult<IReadOnlyList<ChatMessage>>([
            VoiceMessage("input", "user", "session"), VoiceMessage("acknowledgement", "assistant", "session")]);
        fixture.Activities = [
            new(new() { Id = "first", TriggerMessageId = "input" }, []),
            new(new() { Id = "second", TriggerMessageId = "input" }, [])];
        await fixture.Page.LoadMessages();

        var acknowledgement = fixture.Page.Messages.Single(message => message.Id == "acknowledgement");
        Assert.Collection(acknowledgement.SubagentActivities,
            activity => Assert.Equal("first", activity.ParentRunId), activity => Assert.Equal("second", activity.ParentRunId));
        Assert.DoesNotContain(fixture.Page.TimelineMessages, message => message is SubagentActivityMessageViewModel);

        fixture.Page.Messages.Add(new(ChatMessageDto.FromChatMessage(VoiceMessage("next-input", "user", "session"))));
        fixture.Page.Messages.Add(new(ChatMessageDto.FromChatMessage(VoiceMessage("next-acknowledgement", "assistant", "session"))));
        Assert.Equal(2, acknowledgement.SubagentActivities.Count);
        Assert.False(fixture.Page.Messages.Last().HasSubagentActivity);

        fixture.Page.Messages.Add(new(new ChatMessageDto
        {
            Id = "first-result", ConversationId = "conversation", Role = "assistant",
            Voice = new() { SessionId = "session", Kind = "task_result", TaskId = "first-task" },
        }));
        fixture.Activities = [
            new(new() { Id = "first", TriggerMessageId = "input", ResultMessageId = "first-result" }, []),
            new(new() { Id = "second", TriggerMessageId = "input" }, [])];
        await fixture.Page.RefreshSubagentsCommand.ExecuteAsync(null);
        Assert.Equal("second", Assert.Single(acknowledgement.SubagentActivities).ParentRunId);
        Assert.Equal("first", Assert.Single(fixture.Page.Messages.Last().SubagentActivities).ParentRunId);
        Assert.DoesNotContain(fixture.Page.TimelineMessages, message => message is SubagentActivityMessageViewModel);
    }

    [Theory]
    [InlineData("other-session", false)]
    [InlineData("session", true)]
    public async Task LiveFallbackDoesNotAttachToAnotherCallOrCrossAnotherUserTurn(string replySession, bool interveningUser)
    {
        using var fixture = new Fixture();
        var messages = new List<ChatMessage> { VoiceMessage("input", "user", "session") };
        if (interveningUser) messages.Add(VoiceMessage("next-input", "user", "session"));
        messages.Add(VoiceMessage("unrelated-reply", "assistant", replySession));
        fixture.Response = Task.FromResult<IReadOnlyList<ChatMessage>>(messages);
        fixture.Activities = [new(new() { Id = "parent", TriggerMessageId = "input" }, [])];
        await fixture.Page.LoadMessages();
        Assert.All(fixture.Page.Messages, message => Assert.False(message.HasSubagentActivity));
        Assert.Equal("parent", Assert.Single(fixture.Page.TimelineMessages.OfType<SubagentActivityMessageViewModel>()).ParentRunId);
    }

    [Fact]
    public async Task IncomingLiveAcknowledgementMovesExistingActivityAboveItsMessageActions()
    {
        using var fixture = new Fixture();
        fixture.Response = Task.FromResult<IReadOnlyList<ChatMessage>>([VoiceMessage("input", "user", "session")]);
        fixture.Activities = [new(new() { Id = "parent", TriggerMessageId = "input" }, [])];
        await fixture.Page.LoadMessages();
        var activity = Assert.Single(fixture.Page.TimelineMessages.OfType<SubagentActivityMessageViewModel>());

        typeof(ChatPageViewModel).GetMethod("ApplyLiveTimelineMessage", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(fixture.Page,
            [ChatMessageDto.FromChatMessage(VoiceMessage("acknowledgement", "assistant", "session")), 1, 2]);

        var acknowledgement = fixture.Page.Messages.Single(message => message.Id == "acknowledgement");
        Assert.Same(activity, Assert.Single(acknowledgement.SubagentActivities));
        Assert.DoesNotContain(fixture.Page.TimelineMessages, message => message is SubagentActivityMessageViewModel);
        Assert.Collection(fixture.Page.TimelineMessages,
            message => Assert.Equal("input", message.Id), message => Assert.Equal("acknowledgement", message.Id));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(49)]
    [InlineData(50)]
    [InlineData(51)]
    [InlineData(1000)]
    [InlineData(10000)]
    [InlineData(50000)]
    [InlineData(100000)]
    public async Task AllCanonicalIdsRemainReachableWithAtMostFourPages(int count)
    {
        using var fixture = new Fixture();
        var vm = fixture.Page;
        vm.CurrentConversation = ConversationViewModel.FromDto(new() { Id = "conversation", MessagePagingSupported = true });
        fixture.Window = (id, request) =>
        {
            var end = request.Before == null ? count : int.Parse(request.Before, CultureInfo.InvariantCulture);
            var start = Math.Max(0, end - request.Limit);
            return Task.FromResult(new MessagePage
            {
                Messages = Enumerable.Range(start + 1, end - start).Select(number => new ChatMessage
                {
                    Id = $"m{number}", Sequence = number, Role = "assistant", ConversationId = id, Content = [new() { Type = "text", Text = "Saved" }]
                }).ToList(),
                OlderCursor = start == 0 ? null : start.ToString(CultureInfo.InvariantCulture),
                NewerCursor = end == count ? null : end.ToString(CultureInfo.InvariantCulture),
                LatestMessageSequence = count,
                AtLatest = end == count
            });
        };
        vm.UserInput = "my draft";
        await vm.LoadMessages();
        Assert.Equal(Math.Min(count, 50), vm.Messages.Count);
        var boundary = count;
        while (true)
        {
            var received = vm.Messages.TakeWhile(m => m.PersistedSequence <= boundary).ToArray();
            Assert.True(received.Length > 0 || count == 0);
            Assert.Equal(Enumerable.Range(boundary - received.Length + 1, received.Length).Select(n => $"m{n}"),
                received.Select(row => row.Id));
            boundary -= received.Length;
            Assert.InRange(vm.Messages.Count, 0, 200);
            Assert.Equal(vm.Messages.Count, vm.TimelineMessages.Count);
            Assert.Equal(vm.Messages.Count, vm.Messages.DistinctBy(row => row.Id).Count());
            if (!vm.HasOlderMessages)
                break;
            Assert.True(await vm.LoadOlderAsync());
        }
        Assert.Equal(0, boundary);
        Assert.Equal("my draft", vm.UserInput);
        Assert.Equal(0, fixture.LegacyReads);
        Assert.Empty(fixture.Receipts);
    }

    [Fact]
    public void UndatedSourcesNeverShowAnEpochInTheLabelOrPreview()
    {
        foreach (var date in new DateTimeOffset?[] { null, DateTimeOffset.MinValue, DateTimeOffset.UnixEpoch })
        {
            var source = new ConversationSource("earlier", "original", "Launch", date);

            Assert.Null(ChatMessageViewModel.LocalSourceTime(source));
            Assert.Equal("Launch", ChatMessageViewModel.SourceCaption(source));
        }

        var dated = new ConversationSource("earlier", "original", "Launch", DateTimeOffset.UnixEpoch.AddDays(1));
        Assert.Equal(dated.Timestamp?.ToLocalTime(), ChatMessageViewModel.LocalSourceTime(dated));
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("fresh")]
    [InlineData("disabled")]
    [InlineData("forbidden")]
    public async Task InvalidatedSourceCannotLeaveAStaleLabelOrReturnAnInFlightPreview(string mode)
    {
        using var fixture = new Fixture();
        var vm = fixture.Page;
        vm.CurrentConversation = ConversationViewModel.FromDto(new() { Id = "conversation", MessagePagingSupported = true });
        var first = new ConversationSource("earlier", "original", "Release", DateTimeOffset.Parse("2026-12-21T16:00:00Z", CultureInfo.InvariantCulture));
        var other = new ConversationSource("later", "decision", "Release", first.Timestamp?.AddHours(1));
        var pending = new TaskCompletionSource<MessagePage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Window = (id, _) => id == "earlier" ? pending.Task : Task.FromResult(new MessagePage
        {
            Messages = [new() { Id = "answer", Role = "assistant", ConversationId = id, ConversationSources = [first, other] }],
            AtLatest = true
        });
        await vm.LoadMessages();
        var answer = Assert.Single(vm.Messages);
        Assert.NotEqual(ChatMessageViewModel.SourceCaption(first), ChatMessageViewModel.SourceCaption(other));
        Assert.Equal("View 2 earlier messages", answer.SourceLabel);
        var preview = vm.PreviewSourceAsync(answer, first);

        if (mode == "deleted")
            fixture.Events.PublishConversationDeleted(new(first.ConversationId));
        else if (mode == "fresh")
            fixture.Events.PublishChatUpdated(new() { Conversation = new() { Id = first.ConversationId, Fresh = true } });
        else if (mode == "disabled")
            await fixture.Service.UpdateRecallPreferenceAsync(false);
        else
            pending.SetException(new GaiaApiException("forbidden", HttpStatusCode.Forbidden));

        pending.TrySetResult(new() { Messages = [new() { Id = first.MessageId, ConversationId = first.ConversationId }] });
        Assert.Null(await preview);
        Assert.Null(await vm.PreviewSourceAsync(answer, first));

        if (mode == "disabled")
        {
            Assert.False(answer.HasConversationSources);
            Assert.Empty(answer.SourceLabel);
        }
        else
        {
            Assert.Equal(other, Assert.Single(answer.ConversationSources!));
            Assert.Equal($"From {ChatMessageViewModel.SourceCaption(other)}", answer.SourceLabel);
        }

        Assert.Empty(fixture.Receipts);
        Assert.Equal(0, fixture.LegacyReads);
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("fresh")]
    [InlineData("deleted")]
    public async Task RevocationDuringHistoryLoadAlsoFiltersLateVoiceReplies(string mode)
    {
        using var fixture = new Fixture();
        var page = fixture.Page;
        page.CurrentConversation = ConversationViewModel.FromDto(new() { Id = "conversation", MessagePagingSupported = true });
        var source = new ConversationSource("earlier", "decision", "Launch");
        var other = new ConversationSource("archive", "original", "Other");
        var response = new TaskCompletionSource<MessagePage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Window = (_, _) => response.Task;
        var load = page.LoadMessages();

        if (mode == "disabled")
            await fixture.Service.UpdateRecallPreferenceAsync(false);
        else if (mode == "fresh")
            fixture.Events.PublishChatUpdated(new() { Conversation = new() { Id = source.ConversationId, Fresh = true } });
        else
            fixture.Events.PublishConversationDeleted(new(source.ConversationId));

        var message = VoiceMessage("history", "assistant", "session");
        message.ConversationSources = [source, other];
        response.SetResult(new() { AtLatest = true, Messages = [message] });
        await load;

        var reply = ChatMessageDto.FromChatMessage(VoiceMessage("late", "assistant", "session"));
        reply.ConversationSources = [source, other];
        var apply = typeof(ChatPageViewModel).GetMethod("ApplyLiveTimelineMessage", BindingFlags.Instance | BindingFlags.NonPublic)!;
        apply.Invoke(page, [reply, 1, 2]);

        Assert.Equal(2, page.Messages.Count);
        foreach (var row in page.Messages)
        {
            if (mode == "disabled")
                Assert.False(row.HasConversationSources);
            else
                Assert.Equal(other, Assert.Single(row.ConversationSources!));
        }

        if (mode == "deleted")
            return;

        await fixture.Service.UpdateRecallPreferenceAsync(true);
        fixture.Events.PublishChatUpdated(new() { Conversation = new() { Id = source.ConversationId, Fresh = false } });
        Assert.DoesNotContain(source, page.Messages[0].ConversationSources ?? []);
        var current = ChatMessageDto.FromChatMessage(VoiceMessage("current", "assistant", "session"));
        current.ConversationSources = [source];
        apply.Invoke(page, [current, 1, 3]);
        Assert.Equal(source, Assert.Single(page.Messages[^1].ConversationSources!));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DelayedSummaryCannotRestoreARevokedSourceDuringHistoryLoad(bool deleted)
    {
        using var fixture = new Fixture();
        var page = fixture.Page;
        page.CurrentConversation = ConversationViewModel.FromDto(new() { Id = "conversation", MessagePagingSupported = true });
        var source = new ConversationSource("earlier", "decision", "Release");
        var response = new TaskCompletionSource<MessagePage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Window = (_, _) => response.Task;
        var load = page.LoadMessages();

        void Publish(bool fresh, long revision) => fixture.Events.PublishChatUpdated(new()
        {
            Conversation = new() { Id = source.ConversationId, Fresh = fresh, SummaryVersion = revision }
        });

        if (deleted)
            fixture.Events.PublishConversationDeleted(new(source.ConversationId));
        else
            Publish(true, 8);

        Publish(false, 7);
        var message = VoiceMessage("history", "assistant", "session");
        message.ConversationSources = [source];
        response.SetResult(new() { AtLatest = true, Messages = [message] });
        await load;
        Assert.False(Assert.Single(page.Messages).HasConversationSources);

        Publish(false, 9);
        await page.LoadMessages();
        Assert.Equal(!deleted, Assert.Single(page.Messages).HasConversationSources);
    }

    [Fact]
    public async Task NewSummaryDuringPageReadStaysPendingUntilTheLiveReplyArrives()
    {
        using var fixture = new Fixture();
        var page = fixture.Page;
        page.CurrentConversation = ConversationViewModel.FromDto(new()
        {
            Id = "conversation", MessagePagingSupported = true, LatestMessageSequence = 30
        });
        var response = new TaskCompletionSource<MessagePage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Window = (_, _) => response.Task;
        var load = page.LoadMessages();
        fixture.Events.PublishChatUpdated(new() { Conversation = new() { Id = "conversation", LatestMessageSequence = 31 } });
        response.SetResult(new() { AtLatest = true, LatestMessageSequence = 30, Messages = [] });
        await load;
        Assert.True(page.ShowJumpToLatest);

        var reply = ChatMessageDto.FromChatMessage(VoiceMessage("latest", "assistant", "session"));
        reply.Sequence = 31;
        typeof(ChatPageViewModel).GetMethod("ApplyLiveTimelineMessage", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(page, [reply, 1, 2]);

        Assert.False(page.ShowJumpToLatest);
        Assert.Empty(fixture.Receipts);
    }

    [Theory]
    [InlineData("ApplyLiveTimelineMessage")]
    [InlineData("CompleteRealtimeMessage")]
    public void LateVoiceAndRunUpdatesCannotRestoreReferencesInFreshChats(string method)
    {
        using var fixture = new Fixture();
        var page = fixture.Page;
        page.CurrentConversation = ConversationViewModel.FromDto(new() { Id = "conversation", Fresh = true });
        var source = new ConversationSource("earlier", "decision", "Launch");
        var reply = ChatMessageDto.FromChatMessage(VoiceMessage("latest", "assistant", "session"));
        reply.ConversationSources = [source];
        typeof(ChatPageViewModel).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(page, method == "ApplyLiveTimelineMessage" ? [reply, 1, 2] : [reply, null]);

        var answer = Assert.Single(page.Messages);
        Assert.False(answer.HasConversationSources);
        answer.ApplyPersistedMetadata(new() { ConversationSources = [source] }, allowConversationSources: false);
        Assert.False(answer.HasConversationSources);
    }

    [Fact]
    public async Task HistoricalSourceUsesBothIdsAndNeverAcknowledgesTheTail()
    {
        using var fixture = new Fixture();
        var vm = fixture.Page;
        vm.IsActiveViewModel = true;
        vm.IsRunStatusViewVisible = true;
        vm.CurrentConversation = ConversationViewModel.FromDto(new()
        {
            Id = "conversation", MessagePagingSupported = true, LatestMessageSequence = 100, HasUnread = true
        });
        var source = new ConversationSource("archive", "original", "Release");
        var reads = new List<MessagePageRequest>();
        fixture.Window = (id, request) =>
        {
            reads.Add(request);
            return Task.FromResult(new MessagePage
            {
                Messages = [new() { Id = request.AroundMessageId ?? "answer", Role = "assistant", ConversationId = id,
                    Sequence = request.AroundMessageId == null ? 95 : 3, ConversationSources = [source] }],
                AtLatest = request.AroundMessageId == null, LatestMessageSequence = 100
            });
        };
        await vm.LoadMessages(aroundMessageId: "older");
        var older = Assert.Single(vm.Messages);
        await vm.ObserveVisibleMessageAsync(older);
        Assert.Empty(fixture.Receipts);
        Assert.NotNull(await vm.PreviewSourceAsync(older, source));
        Assert.Equal("original", reads[^1].AroundMessageId);
        Assert.Equal("conversation", reads[^1].SourceConversationId);
        Assert.Equal("older", reads[^1].AnswerMessageId);
        Assert.Empty(fixture.Receipts);
        Assert.True(await vm.JumpToLatestAsync());
        var answer = Assert.Single(vm.Messages);
        Assert.Empty(fixture.Receipts);
        vm.IsRunStatusViewVisible = false;
        await vm.ObserveVisibleMessageAsync(answer);
        Assert.Empty(fixture.Receipts);
        vm.IsRunStatusViewVisible = true;
        await vm.ObserveVisibleMessageAsync(answer);
        Assert.Equal(95, Assert.Single(fixture.Receipts));
        Assert.True(vm.CurrentConversation.HasUnread);
        vm.CurrentConversation.Fresh = true;
        Assert.Null(await vm.PreviewSourceAsync(answer, source));
        Assert.Equal(3, reads.Count);
    }

    [Fact]
    public async Task ReplyFromAnOlderPageKeepsTheDraftAndAsksToJumpFirst()
    {
        using var fixture = new Fixture();
        var vm = fixture.Page;
        vm.CurrentConversation = ConversationViewModel.FromDto(new() { Id = "conversation", MessagePagingSupported = true });
        fixture.Window = (_, request) => Task.FromResult(new MessagePage
        {
            Messages = [VoiceMessage(request.AroundMessageId ?? "latest", "assistant", "session")],
            AtLatest = request.AroundMessageId == null
        });
        await vm.LoadMessages(aroundMessageId: "older");
        vm.UserInput = "Keep this draft";

        await vm.SendMessage();

        Assert.Contains("Jump to latest", fixture.Notification);
        Assert.Equal("older", Assert.Single(vm.Messages).Id);
        Assert.Equal("Keep this draft", vm.UserInput);
        Assert.True(await vm.JumpToLatestAsync());
        Assert.False(vm.ShowJumpToLatest);
        Assert.Equal("latest", Assert.Single(vm.Messages).Id);
        Assert.Equal("Keep this draft", vm.UserInput);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, null, false)]
    [InlineData(HttpStatusCode.Unauthorized, null, false)]
    [InlineData(HttpStatusCode.NotFound, null, false)]
    [InlineData(HttpStatusCode.InternalServerError, null, false)]
    [InlineData(HttpStatusCode.MethodNotAllowed, null, true)]
    [InlineData(HttpStatusCode.NotFound, "route_not_found", true)]
    public async Task LegacyFallbackRequiresMissingCapability(HttpStatusCode status, string? code, bool legacy)
    {
        using var fixture = new Fixture();
        fixture.Page.CurrentConversation = ConversationViewModel.FromDto(new() { Id = "conversation", MessagePagingSupported = true });
        fixture.Window = (_, _) => throw new GaiaApiException("Unavailable", status, code);
        if (legacy)
            await fixture.Page.LoadMessages();
        else
            await Assert.ThrowsAsync<GaiaApiException>(() => fixture.Page.LoadMessages());
        Assert.Equal(legacy ? 1 : 0, fixture.LegacyReads);
        Assert.False(fixture.Page.LoadingHistory);
    }

    [Fact]
    public async Task StaleOrderingReanchorsOnceAndPreservesStreamingIdentity()
    {
        using var fixture = new Fixture();
        var vm = fixture.Page;
        vm.CurrentConversation = ConversationViewModel.FromDto(new() { Id = "conversation", MessagePagingSupported = true });
        fixture.Window = (id, request) =>
        {
            if (request.Before != null)
                throw new GaiaApiException("stale", HttpStatusCode.Conflict);
            return Task.FromResult(new MessagePage
            {
                Messages = [new() { Id = "stable", Role = "assistant", ConversationId = id, Sequence = request.AroundMessageId == "stable" ? 12 : 11 }],
                AtLatest = true, OlderCursor = "opaque"
            });
        };
        await vm.LoadMessages();
        var pending = new ChatMessageViewModel { Id = "", IsStreamingText = true };
        vm.Messages.Add(pending);
        Assert.True(await vm.LoadOlderAsync("stable"));
        Assert.Equal(12, vm.Messages[0].PersistedSequence);
        Assert.Same(pending, vm.Messages[1]);
        Assert.False(vm.LoadingHistory);
    }

    private static ChatMessage VoiceMessage(string id, string role, string sessionId) => new()
    {
        Id = id, ConversationId = "conversation", Role = role,
        Voice = new() { SessionId = sessionId, Kind = "spoken" },
        Content = [new() { Type = "text", Text = id }],
    };

    private sealed class Fixture : IDisposable
    {
        public Task<IReadOnlyList<ChatMessage>> Response = Task.FromResult<IReadOnlyList<ChatMessage>>([]);
        public ChatPageViewModel Page { get; }
        public ConversationService Service { get; }
        public EventAggregator Events { get; } = new();
        public Func<string, MessagePageRequest, Task<MessagePage>>? Window;
        public int LegacyReads;
        public List<long> Receipts { get; } = [];
        public Task<ChatResponseDto?> Recovery = Task.FromResult<ChatResponseDto?>(null);
        public IReadOnlyList<SubagentActivity> Activities = [];
        public string? ActiveParentRunId;
        public string? CancelledConversation;
        public bool CanCancel = true;
        public string? Notification;
        private EventHandler<ActiveRunRegisteredEventArgs>? registered;
        public bool HoldDispatch;
        private readonly List<(Action Action, TaskCompletionSource Completion)> dispatches = [];
        public Task<IReadOnlyList<SubagentActivity>>? ActivitiesResponse;

        public Fixture()
        {
            Service = new ConversationService((IConversationsClient)Stub(typeof(IConversationsClient)),
                (ILoggerService)Stub(typeof(ILoggerService)));
            var constructor = typeof(ChatPageViewModel).GetConstructors().Single();
            Page = (ChatPageViewModel)constructor.Invoke(constructor.GetParameters().Select(parameter =>
                parameter.ParameterType == typeof(IConversationService) ? Service :
                parameter.ParameterType == typeof(IEventAggregator) ? Events :
                parameter.ParameterType.IsInterface ? Stub(parameter.ParameterType) : null).ToArray());
            Page.CurrentConversation = new() { Id = "conversation" };
        }

        public void PublishRun(string conversationId, string runId) => registered?.Invoke(this, new(conversationId, runId));

        public void FlushDispatch()
        {
            HoldDispatch = false;
            foreach (var dispatch in dispatches.ToArray())
            {
                dispatch.Action();
                dispatch.Completion.SetResult();
            }
            dispatches.Clear();
        }

        private object Stub(Type contract)
        {
            var stub = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)stub).Handler = (method, args) =>
            {
                if (method.Name == "GetMessagesByConversationIdAsync")
                {
                    LegacyReads++;
                    return Response;
                }
                if (method.Name == "UpdateRecallPreferenceAsync")
                    return Task.FromResult(new ConversationRecallPreference { Enabled = (bool)args![0]!, Available = true });

                if (method.Name == "GetMessagePageAsync")
                    return Window!((string)args![0]!, (MessagePageRequest)args[1]!);
                if (method.Name == "MarkConversationReadAsync")
                {
                    Receipts.Add((long)args![1]!);
                    return Task.FromResult<long?>(Receipts[^1]);
                }
                if (method.Name == "RecoverPendingRunForConversationAsync") return Recovery.WaitAsync((CancellationToken)args![1]!);
                if (method.Name == "CancelActiveRunAsync") { CancelledConversation = (string)args![0]!; return Task.FromResult(CanCancel); }
                if (method.Name == "add_ActiveRunRegistered") { registered += (EventHandler<ActiveRunRegisteredEventArgs>)args![0]!; return null; }
                if (method.Name == "remove_ActiveRunRegistered") { registered -= (EventHandler<ActiveRunRegisteredEventArgs>)args![0]!; return null; }
                if (method.Name == "Display") { Notification = (string)args![0]!; return null; }
                if (method.Name == "ListActivitiesAsync") return ActivitiesResponse ?? Task.FromResult(Activities);
                if (method.Name == "GetActiveParentRunIdAsync") return Task.FromResult(ActiveParentRunId);
                if (method.Name == "CreateConversationAsync") return Task.FromResult<Gaia.Sdk.Contracts.Models.Conversations.Conversation?>(new() { Id = "created", Title = "Created" });
                if (method.Name == "GetApprovalRecoveryContexts") return Array.Empty<RunApprovalRecoveryContext>();
                if (method.Name == "CreateViewModelFromDto") return new ChatMessageViewModel((ChatMessageDto)args![0]!);
                if (method.Name == "RunOnUIThreadAsync")
                {
                    if (HoldDispatch)
                    {
                        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        dispatches.Add(((Action)args![0]!, completion));
                        return completion.Task;
                    }
                    ((Action)args![0]!)();
                    return Task.CompletedTask;
                }

                return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            };
            return stub;
        }

        public void Dispose() => Page.Dispose();
    }
}
