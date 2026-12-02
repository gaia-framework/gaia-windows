using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Subagents;
using GaiaDesktop.Shared.Factories.Interfaces;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Subagents;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Voice;

namespace GaiaDesktop.Tests;

public sealed class VoiceSubagentActivityTests
{
    private static VoiceSubagentActivityViewModel Create(VoiceSubagentTestService service) =>
        new("call-chat", "accepted-parent", service, new VoiceSubagentTestFactory(), new Dispatcher(), new VoiceSubagentTestClipboard());

    [Fact]
    public async Task ClosedActivityKeepsChildAttentionAndUsesOnlyTheChildApprovalAuthority()
    {
        var service = new VoiceSubagentTestService();
        using var activity = Create(service);
        await activity.RefreshAsync(CancellationToken.None);
        var worker = Assert.Single(activity.Workers);
        Assert.Equal(("call-chat", "accepted-parent"), service.Requested);
        Assert.True(activity.NeedsAttention);
        await worker.RefreshAsync(false);
        var approval = Assert.IsType<ToolApprovalMessageViewModel>(Assert.Single(worker.Messages));
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)approval.ApproveCommand).ExecuteAsync(null);
        Assert.Equal(("child-run", "child-chat", "child-approval", true), service.Decision);
        Assert.Equal("Confirming decision", worker.StatusLabel);
        Assert.False(activity.NeedsAttention); // The acknowledged child decision no longer asks for another approval.
        service.Worker.Revision++;
        service.Worker.CurrentRunStatusDetail = null;
        service.Worker.CurrentRunStatus = "completed";
        service.Worker.CurrentRunId = null;
        service.Worker.LatestRunStatus = "completed";
        await activity.RefreshAsync(CancellationToken.None);
        Assert.False(activity.NeedsAttention);
    }

    [Theory]
    [InlineData("other-call", "accepted-parent")]
    [InlineData("call-chat", "other-parent")]
    public async Task ForeignActivityNeverBecomesAnActionableWorker(string conversation, string parent)
    {
        var service = new VoiceSubagentTestService();
        service.Activity = Task.FromResult(new SubagentActivity(new() { Id = parent, ConversationId = conversation, Status = "running" }, [service.Worker]));
        using var activity = Create(service);
        await activity.RefreshAsync(CancellationToken.None);
        Assert.Empty(activity.Workers);
        Assert.True(activity.NeedsAttention);
        Assert.Contains("does not belong", activity.Error);
        Assert.Null(service.Decision);
    }

    [Fact]
    public async Task LateCallReadCannotRestoreDisposedWorkersOrAttention()
    {
        var service = new VoiceSubagentTestService();
        var pending = new TaskCompletionSource<SubagentActivity>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Activity = pending.Task;
        using var activity = Create(service);
        var reading = activity.RefreshAsync(CancellationToken.None);
        activity.Dispose();
        pending.SetResult(new(new() { Id = "accepted-parent", ConversationId = "call-chat" }, [service.Worker]));
        await reading;
        Assert.Empty(activity.Workers);
        Assert.False(activity.NeedsAttention);
    }

    [Fact]
    public async Task TerminalClosedWorkersStopPollingButActiveParentsDoNot()
    {
        var service = new VoiceSubagentTestService();
        service.Worker.State = "closed";
        service.Activity = Task.FromResult(new SubagentActivity(new() { Id = "accepted-parent", ConversationId = "call-chat", Status = "completed" }, [service.Worker]));
        using var activity = Create(service);
        await activity.RefreshAsync(CancellationToken.None);
        await activity.RefreshAsync(CancellationToken.None);
        Assert.Equal(1, service.Reads);
    }

    [Fact]
    public async Task MessageOverviewIncludesOtherParentsOnceWithoutChangingTheMessageMembership()
    {
        var service = new VoiceSubagentTestService();
        var other = new SubagentDto { Id = "other", ParentRunId = "other-parent", RootRunId = "other-parent", ConversationId = "other-child", State = "closed", Revision = 1 };
        service.Overview = [new(new() { Id = "accepted-parent", ConversationId = "call-chat", Status = "running" }, [service.Worker]),
            new(new() { Id = "other-parent", ConversationId = "call-chat", Status = "completed" }, [service.Worker, other])];
        using var activity = Create(service);
        await activity.RefreshAsync(CancellationToken.None);
        Assert.True(await activity.LoadConversationOverviewAsync(CancellationToken.None));
        Assert.Equal(["worker", "other"], activity.ConversationWorkers.Select(worker => worker.Id));
        Assert.Equal("worker", Assert.Single(activity.Workers).Id);
        var retained = activity.ConversationWorkers[0];
        retained.FollowUpText = "Keep draft";
        Assert.True(await activity.LoadConversationOverviewAsync(CancellationToken.None));
        Assert.Same(retained, activity.ConversationWorkers[0]);
        Assert.Equal("Keep draft", retained.FollowUpText);
        service.Overview = [new(new() { Id = "foreign", ConversationId = "elsewhere" }, [other])];
        Assert.False(await activity.LoadConversationOverviewAsync(CancellationToken.None));
        Assert.Contains("ownership changed", activity.Error);
    }

    private sealed class Dispatcher : IDispatcherService { public Task RunOnUIThreadAsync(Action action) { action(); return Task.CompletedTask; } }
}

internal sealed class VoiceSubagentTestFactory : IChatMessageViewModelFactory
{
    public ChatMessageViewModel CreateViewModelFromDto(ChatMessageDto dto) => new(dto);
    public T CreateViewModel<T>(ChatMessageDto dto) where T : ChatMessageViewModel => throw new NotSupportedException();
}
internal sealed class VoiceSubagentTestClipboard : IWindowsClipboardService
{
    public void CopyToClipboard(ChatMessageDto message) { }
    public void CopyToClipboard(string text) { }
    public Task<byte[]?> GetImageFromClipboardAsync() => Task.FromResult<byte[]?>(null);
    public Task<byte[]?> GetImageFromClipboardAsPngAsync() => Task.FromResult<byte[]?>(null);
}
internal sealed class VoiceSubagentTestService : ISubagentsService
{
    public SubagentDto Worker { get; } = new() { Id = "worker", ParentRunId = "accepted-parent", RootRunId = "accepted-parent", ConversationId = "child-chat", State = "open", Revision = 1,
        CurrentRunId = "child-run", CurrentRunStatus = "running", CurrentRunStatusDetail = "waiting_for_approval" };
    public Task<SubagentActivity>? Activity;
    public Func<string, SubagentActivity>? ActivityForParent;
    public (string Conversation, string Parent)? Requested;
    public (string Run, string Conversation, string Approval, bool Approve)? Decision;
    public int Reads;
    public IReadOnlyList<SubagentActivity>? Overview;
    public Task<SubagentActivity> GetActivityAsync(string conversationId, string parentRunId, CancellationToken cancellationToken = default)
    { Reads++; Requested = (conversationId, parentRunId); return Activity ?? Task.FromResult(ActivityForParent?.Invoke(parentRunId) ?? new SubagentActivity(new() { Id = parentRunId, ConversationId = conversationId, Status = "running" }, [Worker])); }
    public Task<IReadOnlyList<SubagentActivity>> ListActivitiesAsync(string conversationId, CancellationToken cancellationToken = default) => Overview != null ? Task.FromResult(Overview) : throw new InvalidOperationException("Closed call activity does not discover conversation history until opened.");
    public Task<SubagentDetail> GetDetailAsync(string id, CancellationToken cancellationToken = default) => Task.FromResult(new SubagentDetail(Worker, [], [], new()
        { RunId = "child-run", ConversationId = "child-chat", Status = "running", StatusDetail = "waiting_for_approval", LatestSequence = 1,
          PendingApproval = new() { ApprovalRequestId = "child-approval", Status = "pending", GatedToolCalls = [new() { ToolName = "harmless_test" }] } }));
    public Task<RunDto> FollowUpAsync(string id, string text, string idempotencyKey, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task StopAsync(string runId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<SubagentDto> CloseAsync(string id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task DecideApprovalAsync(string runId, string conversationId, string approvalRequestId, bool approve, CancellationToken cancellationToken = default)
    { Decision = (runId, conversationId, approvalRequestId, approve); return Task.CompletedTask; }
    public Task WatchRunAsync(string runId, int afterSequence, Func<Task> changed, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
