using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Runs;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Tests;

public sealed class RunStatusTests
{
    private static readonly DateTimeOffset Start = new(2026, 10, 21, 12, 0, 0, TimeSpan.Zero);

    private static RunDto Run(string status = "running", string? detail = null) => new()
    {
        Id = "run",
        ConversationId = "chat",
        Status = status,
        StatusDetail = detail,
        CreatedAt = Start.ToString("O"),
        CompletedAt = status == "completed" ? Start.AddSeconds(120).ToString("O") : null,
    };

    [Theory]
    [InlineData(27, "27s")]
    [InlineData(60, "1m 00s")]
    [InlineData(120, "2m 00s")]
    [InlineData(3661, "1h 01m")]
    public void ActiveDurationIncludesQueueAndApprovalWait(int seconds, string expected)
    {
        Assert.Equal(expected, RunStatusViewModel.Duration(Run("running", "waiting_for_approval"), Start.AddSeconds(seconds)));
        Assert.Equal(expected, RunStatusViewModel.Duration(Run("queued"), Start.AddSeconds(seconds)));
    }

    [Theory]
    [InlineData("completed", null, "Completed")]
    [InlineData("failed", null, "Failed")]
    [InlineData("cancelled", null, "Cancelled")]
    [InlineData("queued", null, "Queued")]
    [InlineData("running", "waiting_for_approval", "Waiting for approval")]
    [InlineData("running", "waiting_for_workspace", "Preparing workspace")]
    [InlineData("running", "waiting_for_recovery", "Waiting to resume")]
    [InlineData("running", "waiting_for_voice_context", "Waiting for your response")]
    [InlineData("running", "cancelling", "Cancelling")]
    public void StatusLabelsFollowRunState(string status, string? detail, string expected) =>
        Assert.Equal(expected, RunStatusViewModel.Label(Run(status, detail)));

    [Fact]
    public void ApprovalAndDetachedTransportContextSurviveLocalTicksAndTimingRefreshes()
    {
        var row = new RunStatusViewModel(Run());
        row.Update(Run(), Start.AddSeconds(27), reconnecting: true);
        Assert.Equal("Reconnecting · 27s", row.Text);
        row.Tick(Start.AddSeconds(28));
        Assert.Equal("Reconnecting · 28s", row.Text);
        row.Update(Run(), Start.AddSeconds(29), pendingApproval: true, reconnecting: true);
        Assert.Equal("Waiting for approval · 29s", row.Text);
        row.Update(Run("running", "cancelling"), Start.AddSeconds(30), pendingApproval: true);
        Assert.Equal("Cancelling · 30s", row.Text);
        row.Update(Run("completed"), Start.AddDays(1), pendingApproval: true, reconnecting: true);
        Assert.Equal("Completed · 2m 00s", row.Text);
    }

    [Theory]
    [InlineData("queued", null, "Queued")]
    [InlineData("running", null, "Running")]
    [InlineData("running", "waiting_for_approval", "Waiting for approval")]
    public void ActiveRowsShowOnlyTheirStatusUntilTheFirstWholeSecond(string status, string? detail, string label)
    {
        var run = Run(status, detail);
        var row = new RunStatusViewModel(run);

        foreach (var timestamp in new[] { null, "invalid", Start.AddSeconds(2).ToString("O") })
        {
            run.CreatedAt = timestamp;
            row.Update(run, Start);
            Assert.Equal(label, row.Text);
        }

        run.CreatedAt = Start.ToString("O");
        row.Update(run, Start.AddMilliseconds(999));
        Assert.Equal(label, row.Text);
        Assert.True(row.NeedsTick);
        row.Tick(Start.AddSeconds(1));
        Assert.Equal($"{label} · 1s", row.Text);
    }

    [Theory]
    [InlineData("completed", "Completed")]
    [InlineData("failed", "Failed")]
    [InlineData("cancelled", "Cancelled")]
    public void TerminalRowsRetainFallbackOnlyForUnavailableTiming(string status, string label)
    {
        var run = Run(status);
        run.CompletedAt = null;
        var row = new RunStatusViewModel(run);
        Assert.Equal($"{label} · Duration unavailable", row.Text);
        run.CompletedAt = Start.AddMilliseconds(400).ToString("O");
        row.Update(run, Start.AddDays(1));
        Assert.Equal($"{label} · 0s", row.Text);
    }

    [Fact]
    public void CompletionFreezesAtPersistedEndRegardlessOfLaterClock()
    {
        var row = new RunStatusViewModel(Run("completed"));
        row.Tick(Start.AddDays(5));
        Assert.Equal("Completed · 2m 00s", row.Text);
        Assert.False(row.NeedsTick);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a timestamp")]
    [InlineData("2026-10-21T11:59:00Z")]
    public void MissingInvalidOrReversedTerminalEndNeverUsesCurrentClock(string? end)
    {
        var run = Run("completed");
        run.CompletedAt = end;
        Assert.Equal("Duration unavailable", RunStatusViewModel.Duration(run, Start.AddDays(1)));
    }

    [Fact]
    public void MalformedOptionalTimingDoesNotBreakDtoOrInventDuration()
    {
        var run = JsonSerializer.Deserialize<RunDto>("""{"id":"r","status":"completed","createdAt":"bad","completedAt":"bad"}""")!;
        Assert.Equal("Duration unavailable", RunStatusViewModel.Duration(run, Start));
        Assert.False(new RunStatusViewModel(run).NeedsTick);
    }

    [Fact]
    public void OneAnchorSurvivesIntermediateAndExpandedToolContentWithoutRemovingMessages()
    {
        var run = Run("completed");
        run.ResultMessageId = "final";
        var progress = new ChatMessageViewModel { Role = "assistant", SourceRunId = "run", Content = [new() { Type = "intermediate_text", Text = "Planning" }] };
        var tools = new ChatMessageViewModel { Role = "assistant", SourceRunId = "run", Content = [new() { Type = "tool_invocation" }, new() { Type = "tool_invocation" }] };
        var final = new ChatMessageViewModel { Id = "final", Role = "assistant", Content = [new() { Type = "text", Text = "Answer" }] };
        var messages = new[] { progress, tools, final };
        Assert.Same(progress, Assert.Single(RunStatusAnchors.Find(messages, [run])).Key);
        Assert.Same(tools, Assert.Single(RunStatusAnchors.Find(messages.Skip(1), [run])).Key);
        Assert.Same(final, Assert.Single(RunStatusAnchors.Find([final], [run])).Key);
        Assert.Equal(3, messages.Length);
        Assert.Equal(2, tools.Content.Count);
    }

    [Fact]
    public void HiddenApprovalAndVoiceOwnedRunDoNotOwnRows()
    {
        var approval = new ToolApprovalMessageViewModel("run", new() { ApprovalRequestId = "request" }, 1);
        approval.MarkDecisionRecorded("approved");
        var final = new ChatMessageViewModel(new ChatMessageDto { Id = "final", Role = "assistant", RunId = "run", Voice = new() { SessionId = "voice" } });
        var ordinary = new ChatMessageViewModel { Role = "assistant", SourceRunId = "run" };
        Assert.Empty(RunStatusAnchors.Find([approval, ordinary, final], [Run()]));
        Assert.Same(ordinary, Assert.Single(RunStatusAnchors.Find([approval, ordinary], [Run()])).Key);
    }

    [Fact]
    public void RunAssociationSurvivesBothJsonAndViewModelMapping()
    {
        var message = JsonSerializer.Deserialize<ChatMessage>("""{"id":"message","role":"assistant","runId":"run","conversationId":"chat","content":[]}""")!;
        var dto = ChatMessageDto.FromChatMessage(message);
        var vm = new ChatMessageViewModel(dto);
        var mapped = new GaiaDesktop.Shared.Mappers.ViewModels.ChatMessageViewModelMapper().MapToDto(vm);
        Assert.Equal("run", mapped.ToChatMessage().RunId);
    }

    [Fact]
    public void NewPreferenceDefaultsOnForOldSettings() => Assert.True(Assert.IsType<bool>(UserSettings.Defaults[UserSettings.ShowRunStatusAndDuration]));

    [Fact]
    public void LateCancellationAcknowledgmentCannotReopenATerminalRun()
    {
        using var cache = new ConversationRunMetadata(Service((_, _) => throw new InvalidOperationException()), "chat");
        cache.Observe(Run("completed"));
        cache.Observe(Run("running", "cancelling"));
        Assert.Equal("completed", cache.Snapshot.Single().Status);
        Assert.False(new RunStatusViewModel(cache.Snapshot.Single()).NeedsTick);
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("failed")]
    [InlineData("cancelled")]
    public void PartialRunEventsOnlyNotifyForNewMetadataAndRetainExistingIds(string status)
    {
        using var cache = new ConversationRunMetadata(Service((_, _) => throw new InvalidOperationException()), "chat");
        var changes = 0;
        cache.Changed += (_, _) => changes++;
        var terminal = Run(status);
        terminal.TriggerMessageId = "prompt";
        cache.Observe(terminal);

        cache.Observe(new() { Id = "run", ConversationId = "chat", Status = status });
        cache.Observe(Run("queued"));
        cache.Observe(Run("running"));
        Assert.Same(terminal, Assert.Single(cache.Snapshot));
        Assert.Equal(1, changes);

        cache.Observe(new() { Id = "run", ConversationId = "chat", Status = status, ResultMessageId = "reply" });
        cache.Observe(new() { Id = "run", ConversationId = "chat", Status = status, ResultMessageId = "reply" });
        var result = Assert.Single(cache.Snapshot);
        Assert.Equal(2, changes);
        Assert.Equal("prompt", result.TriggerMessageId);
        Assert.Equal("reply", result.ResultMessageId);
        Assert.Equal(terminal.CreatedAt, result.CreatedAt);
        Assert.Equal(terminal.CompletedAt, result.CompletedAt);
    }

    [Fact]
    public async Task HistoryHydratesOnceAndTerminalHistoryNeverPollsAcrossVisibilityChanges()
    {
        var lists = 0;
        var gets = 0;
        var service = Service((method, _) =>
        {
            if (method == nameof(IRunService.ListConversationRunsAsync))
            {
                lists++;
                return Task.FromResult<IReadOnlyList<RunDto>>([Run("completed")]);
            }

            gets++;
            throw new InvalidOperationException();
        });
        using var cache = new ConversationRunMetadata(service, "chat", TimeSpan.FromMilliseconds(15));
        cache.SetActive(true);
        Assert.Single(cache.Snapshot);
        cache.SetActive(false);
        await cache.Completion;
        cache.SetActive(true);
        await Task.Delay(50);
        cache.SetActive(false);
        await cache.Completion;
        Assert.Equal(1, lists);
        Assert.Equal(0, gets);
    }

    [Fact]
    public async Task ActiveRefreshStopsAtTerminalAndRetriesAreBounded()
    {
        var gets = 0;
        var service = Service((method, _) => method == nameof(IRunService.ListConversationRunsAsync)
            ? Task.FromResult<IReadOnlyList<RunDto>>([Run()])
            : ++gets < 3 ? Task.FromException<RunDto>(new IOException()) : Task.FromResult(Run("completed")));
        using var cache = new ConversationRunMetadata(service, "chat", TimeSpan.FromMilliseconds(10));
        cache.SetActive(true);
        await Until(() => cache.Snapshot.Single().Status == "completed");
        await Task.Delay(60);
        Assert.Equal(3, gets);
        Assert.Equal("2m 00s", RunStatusViewModel.Duration(cache.Snapshot.Single(), Start.AddDays(1)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedAuthoritativeSnapshotsDoNotCreateExtraMetadataReads(bool observedBeforeActivation)
    {
        var gets = 0;
        var service = Service((method, _) =>
        {
            if (method == nameof(IRunService.ListConversationRunsAsync))
            {
                return Task.FromResult<IReadOnlyList<RunDto>>([Run()]);
            }

            Interlocked.Increment(ref gets);
            return Task.FromResult(Run());
        });
        using var cache = new ConversationRunMetadata(service, "chat", TimeSpan.FromHours(1));
        if (observedBeforeActivation)
        {
            cache.Observe(Run());
        }

        cache.SetActive(true);
        await Until(() => gets == 1);

        for (var index = 0; index < 5; index++)
        {
            cache.Observe(Run());
        }

        await Task.Delay(50);
        Assert.Equal(1, gets);
    }

    [Fact]
    public async Task PersistentMetadataFailureStopsAfterThreeReadsAndStatusChangeCanRetry()
    {
        var gets = 0;
        var service = Service((method, _) =>
        {
            if (method == nameof(IRunService.ListConversationRunsAsync))
            {
                return Task.FromResult<IReadOnlyList<RunDto>>([Run()]);
            }

            Interlocked.Increment(ref gets);
            return Task.FromException<RunDto>(new IOException());
        });
        using var cache = new ConversationRunMetadata(service, "chat", TimeSpan.FromMilliseconds(10));
        cache.SetActive(true);
        await Until(() => gets == 3);
        cache.Observe(new() { Id = "run", ConversationId = "chat", Status = "running" });
        await Task.Delay(60);
        Assert.Equal(3, gets);
        cache.Observe(new() { Id = "run", ConversationId = "chat", Status = "completed" });
        await Until(() => gets == 6);
        await Task.Delay(60);
        Assert.Equal(6, gets);
        Assert.Equal("Duration unavailable", RunStatusViewModel.Duration(cache.Snapshot.Single(), Start.AddDays(1)));
    }

    [Fact]
    public async Task HidingOrDisposingCancelsInFlightHydrationAndRejectsLateResults()
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new TaskCompletionSource<IReadOnlyList<RunDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = Service((_, args) =>
        {
            ((CancellationToken)args![1]!).Register(() => cancelled.TrySetResult());
            return late.Task;
        });
        using var cache = new ConversationRunMetadata(service, "chat");
        cache.SetActive(true);
        cache.SetActive(false);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(2));
        late.SetResult([Run("completed")]);
        await cache.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Empty(cache.Snapshot);
    }

    [Fact]
    public async Task LiveTerminalEventWinsLateActiveHistoryAndSubscriberFailureDoesNotStopRecovery()
    {
        var history = new TaskCompletionSource<IReadOnlyList<RunDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = Service((method, _) => method == nameof(IRunService.ListConversationRunsAsync)
            ? history.Task : Task.FromResult(Run("completed")));
        using var cache = new ConversationRunMetadata(service, "chat", TimeSpan.FromMilliseconds(10));
        cache.Changed += (_, _) => throw new InvalidOperationException("Supplementary presentation failed.");
        cache.SetActive(true);
        cache.Observe(Run("completed"));
        history.SetResult([Run()]);
        await Until(() => cache.Snapshot.Single().CompletedAt != null);
        await Task.Delay(40);
        Assert.Equal("completed", cache.Snapshot.Single().Status);
        Assert.False(cache.Completion.IsFaulted);
        cache.SetActive(false);
        await cache.Completion;
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for metadata state.");
            await Task.Delay(5);
        }
    }

    private static IRunService Service(Func<string, object?[]?, object?> callback)
    {
        var service = DispatchProxy.Create<IRunService, Proxy>();
        ((Proxy)(object)service).OnCall = callback;
        return service;
    }

    public class Proxy : DispatchProxy
    {
        public Func<string, object?[]?, object?> OnCall { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => OnCall(targetMethod!.Name, args);
    }
}
