using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Conversations;
using Gaia.Sdk.Runs;
using GaiaDesktop.Services.Conversations;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;
using Gaia.Sdk.Contracts.Services.Common;

namespace GaiaDesktop.Tests;

public sealed class VoiceTaskHistoryProjectionTests
{
    [Theory]
    [InlineData("cancelled")]
    [InlineData("failed")]
    [InlineData("completed")]
    public async Task SavedVoiceHistoryExpiresApprovalByExactResultIdentity(string status)
    {
        var pending = Tool("requires_approval");
        var completed = Tool("completed");
        var other = Tool("requires_approval");
        var messages = new List<ChatMessage>
        {
            Message("old", pending),
            Message("revised", completed),
            Message("other", other)
        };
        var reads = 0;
        var conversations = Stub<IConversationsClient>((m, _) => m.Name == "GetMessagesByConversationIdAsync" ? Task.FromResult<IReadOnlyList<ChatMessage>>(messages) : null);
        var runs = Stub<IRunsClient>((m, _) =>
        {
            reads++;

            return Task.FromResult<IReadOnlyList<RunDto>>([new() { Id = "old-run", ConversationId = "conversation", ResultMessageId = "old", Status = status }, new() { Id = "revised-run", ConversationId = "conversation", ResultMessageId = "revised", Status = "cancelled" }, new() { Id = "foreign-run", ConversationId = "foreign", ResultMessageId = "other", Status = "cancelled" }]);
        });
        var service = new ConversationService(conversations, Stub<ILoggerService>((_, _) => null), runs);
        var loaded = await service.GetMessagesByConversationIdAsync("conversation");

        Assert.Equal(3, loaded.Count);
        Assert.Equal(1, reads);
        Assert.Equal("requires_approval", pending.Status);
        Assert.Equal("Approval no longer active", pending.ToolStatusLabel);
        Assert.Equal("Completed", completed.ToolStatusLabel);
        Assert.Equal("Approval status unavailable", other.ToolStatusLabel);
        Assert.DoesNotContain("terminalTaskStatus", JsonSerializer.Serialize(pending), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TerminalTaskStatus", Newtonsoft.Json.JsonConvert.SerializeObject(pending));

        var reconciler = new GaiaDesktop.Shared.Models.Chat.ToolInvocationReconciler();
        reconciler.Merge(pending, Tool("requires_approval"), "old-run", null);

        Assert.Equal("Approval no longer active", pending.ToolStatusLabel);
    }

    [Fact]
    public async Task OrdinaryTextAndToolHistoryDoesNotReadVoiceRuns()
    {
        var message = Message("text", Tool("requires_approval"));
        message.Voice = null;

        var reads = 0;
        var service = new ConversationService(Stub<IConversationsClient>((m, _) => m.Name == "GetMessagesByConversationIdAsync" ? Task.FromResult<IReadOnlyList<ChatMessage>>([message]) : null), Stub<ILoggerService>((_, _) => null), Stub<IRunsClient>((_, _) =>
        {
            reads++;
            throw new InvalidOperationException();
        }));

        Assert.Single(await service.GetMessagesByConversationIdAsync("conversation"));
        Assert.Equal(0, reads);
        Assert.Equal("Needs approval", message.Content.Single().ToolStatusLabel);
    }

    [Fact]
    public async Task BoundedRunHistoryDistinguishesUnknownApprovalFromExactlyBoundActiveRun()
    {
        var active = Tool("requires_approval");
        var old = Tool("requires_approval");
        var messages = new List<ChatMessage>
        {
            Message("active", active),
            Message("older-than-limit", old)
        };
        var runs = Enumerable.Range(0, 199).Select(index => new RunDto { Id = $"unrelated-{index}", ConversationId = "conversation", Status = "completed", ResultMessageId = $"result-{index}" }).ToList();
        runs.Add(new() { Id = "active-run", ConversationId = "conversation", Status = "running", ResultMessageId = "active" });

        var service = new ConversationService(Stub<IConversationsClient>((_, _) => Task.FromResult<IReadOnlyList<ChatMessage>>(messages)), Stub<ILoggerService>((_, _) => null), Stub<IRunsClient>((_, args) =>
        {
            Assert.Equal(200, args![1]);

            return Task.FromResult<IReadOnlyList<RunDto>>(runs);
        }));

        Assert.Equal(2, (await service.GetMessagesByConversationIdAsync("conversation")).Count);
        Assert.Equal("Needs approval", active.ToolStatusLabel);
        Assert.Equal("Approval status unavailable", old.ToolStatusLabel);
        Assert.Null(old.TerminalTaskStatus);
        Assert.Equal("requires_approval", old.Status);

        var reconciler = new ToolInvocationReconciler();
        reconciler.Merge(old, Tool("requires_approval"), "old-run", null);

        Assert.Equal("Approval status unavailable", old.ToolStatusLabel);
        Assert.Equal("Needs approval", old.GetToolStatusLabel("running")); // Activity retains its authoritative approval affordance.
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("failed")]
    [InlineData("rejected")]
    [InlineData("denied")]
    [InlineData("cancelled")]
    public async Task AuthoritativeToolOutcomeHistoryDoesNotReadRuns(string status)
    {
        var message = Message("result", Tool(status));
        var reads = 0;
        var service = new ConversationService(Stub<IConversationsClient>((_, _) => Task.FromResult<IReadOnlyList<ChatMessage>>([message])), Stub<ILoggerService>((_, _) => null), Stub<IRunsClient>((_, _) =>
        {
            reads++;
            throw new InvalidOperationException();
        }));

        Assert.Single(await service.GetMessagesByConversationIdAsync("conversation"));
        Assert.Equal(0, reads);
        Assert.Equal(status, message.Content.Single().Status);
    }

    [Fact]
    public void AuthoritativeCancelledInvocationExpiresApprovalAndRejectsStaleStates()
    {
        var original = Tool("requires_approval");
        original.PendingApproval = new()
        {
            ApprovalRequestId = "approval",
            Status = "pending"
        };

        var reconciler = new ToolInvocationReconciler();

        Assert.True(reconciler.Merge(original, Tool("cancelled"), "run", 2));
        Assert.Equal("cancelled", original.Status);
        Assert.Equal("Cancelled", original.ToolStatusLabel);
        Assert.Null(original.PendingApproval);

        foreach (var state in new[]
        {
            "started",
            "requires_approval",
            "approved",
            "executing",
            "completed",
            "failed",
            "rejected",
            "denied"
        }

        )
        {
            Assert.False(reconciler.Merge(original, Tool(state), "run", 3));
            Assert.Equal("cancelled", original.Status);
            Assert.Equal("Cancelled", original.GetToolStatusLabel("cancelled"));
        }

        Assert.Equal("cancelled", JsonSerializer.Deserialize<MessageContentItem>(JsonSerializer.Serialize(original))!.Status);
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("failed")]
    [InlineData("rejected")]
    [InlineData("denied")]
    public void CancellationCannotOverwriteAnAuthoritativeToolOutcome(string status)
    {
        var original = Tool(status);
        var reconciler = new ToolInvocationReconciler();

        Assert.False(reconciler.Merge(original, Tool("cancelled"), "run", 2));
        Assert.Equal(status, original.Status);
    }

    [Theory]
    [InlineData("started")]
    [InlineData("requires_approval")]
    [InlineData("approved")]
    public void CancellationMayAdvanceOnlyAnUnclaimedInvocation(string status)
    {
        var original = Tool(status);
        var reconciler = new ToolInvocationReconciler();

        Assert.True(reconciler.Merge(original, Tool("cancelled"), "run", 2));
        Assert.Equal("cancelled", original.Status);
    }

    [Theory]
    [InlineData("executing")]
    [InlineData("running")]
    [InlineData("unknown")]
    [InlineData(null)]
    public void CancellationCannotReplaceAClaimedOrUnknownInvocation(string? status)
    {
        var original = Tool(status!);
        var reconciler = new ToolInvocationReconciler();

        Assert.False(reconciler.Merge(original, Tool("cancelled"), "run", 2));
        Assert.Equal(status, original.Status);
    }

    private static MessageContentItem Tool(string status) => new()
    {
        Type = "tool_invocation",
        ToolInvocationId = "invocation",
        Status = status
    };

    private static ChatMessage Message(string id, MessageContentItem tool) => new()
    {
        Id = id,
        ConversationId = "conversation",
        Role = "assistant",
        Content = [tool],
        Voice = new()
        {
            SessionId = "session",
            TaskId = "task",
            Kind = "task_result"
        }
    };

    private static T Stub<T>(Func<MethodInfo, object?[]?, object?> handler)
        where T : class
    {
        var proxy = DispatchProxy.Create<T, ChatImageDraftSettingsTests.InterfaceStub>();
        ((ChatImageDraftSettingsTests.InterfaceStub)(object)proxy).Handler = handler;

        return proxy;
    }
}
