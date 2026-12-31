using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Subagents;
using GaiaDesktop.Shared.Services.Subagents;
using GaiaDesktop.Shared.ViewModels;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.ViewModels.Subagents;

namespace GaiaDesktop.Tests.Subagents;

public sealed class SubagentAssignmentHistoryTests
{
    [Theory]
    [InlineData("completed", "waiting_for_approval", "Completed", "success")]
    [InlineData("failed", "waiting_for_recovery", "Failed", "danger")]
    [InlineData("cancelled", "cancelling", "Cancelled", "neutral")]
    [InlineData("queued", null, "Queued", "neutral")]
    [InlineData("queued", "queued_backpressure", "Queued", "neutral")]
    [InlineData("queued", "queued_subagent", "Queued", "neutral")]
    [InlineData("queued", "waiting_for_approval", "Waiting for approval", "warning")]
    [InlineData("running", null, "Running", "info")]
    [InlineData("running", "waiting_for_workspace", "Preparing workspace", "info")]
    [InlineData("running", "waiting_for_subagents", "Waiting for subagents", "info")]
    [InlineData("running", "waiting_for_approval", "Waiting for approval", "warning")]
    [InlineData("running", "waiting_for_voice_context", "Waiting for your response", "warning")]
    [InlineData("running", "waiting_for_recovery", "Paused for recovery", "warning")]
    [InlineData("running", "cancelling", "Cancelling", "warning")]
    [InlineData("future", null, "Unknown", "neutral")]
    public void AssignmentPillsCoverTerminalPrecedenceAndActiveDetails(string status, string? detail, string label, string tone)
    {
        var item = SubagentRunHistoryItem.Create(new() { Status = status, StatusDetail = detail }, [], new Dictionary<string, SubagentParentTask>());
        Assert.Equal(label, item.DisplayStatus);
        Assert.Equal(tone, item.Tone);
        Assert.False(string.IsNullOrWhiteSpace(item.Outcome));
    }

    [Fact]
    public void ContinuousHistoryAndExactAssignmentFilteringKeepMessageOrderAndFirstAssistantStatus()
    {
        var run = new RunDto { Id = "run", ConversationId = "child", TriggerMessageId = "request", ResultMessageId = "answer", Status = "completed", CreatedAt = "2026-10-24T20:00:00Z", CompletedAt = "2026-10-24T20:00:06Z" };
        ChatMessageViewModel Row(string id, string role, string? owned = null) => new(new ChatMessageDto { Id = id, Role = role, RunId = owned, ConversationId = "child" });
        var messages = new[] { Row("request", "user"), Row("tool", "assistant", "run"), Row("foreign", "assistant", "other"), Row("answer", "assistant") };
        Assert.Equal("request,tool,foreign,answer", string.Join(",", SubagentChatHistory.Entries(messages, [run], null).Select(entry => entry.Message.Id)));
        var selected = SubagentChatHistory.Entries(messages, [run], "run");
        Assert.Equal("request,tool,answer", string.Join(",", selected.Select(entry => entry.Message.Id)));
        Assert.Equal("Completed · 6s", selected[1].Status);
        Assert.Empty(selected[2].Status);
        Assert.Empty(SubagentChatHistory.Entries(messages, [run], "missing"));
        messages[0].SourceRunId = "foreign";
        Assert.False(SubagentChatHistory.Belongs(messages[0], run));
    }

    [Fact]
    public void EachAssignmentUsesItsOwnParentInstructionStatusAndResult()
    {
        var parents = new Dictionary<string, SubagentParentTask>
        { ["earlier"] = new("Compare the earlier sources", "completed"), ["later"] = new("Check the new source", "running") };
        List<ChatMessage> messages = [Message("first-task", "user", "Earlier instruction"), Message("first-answer", "assistant", "Earlier answer"),
            Message("latest-task", "user", "Latest instruction"), Message("latest-answer", "assistant", "Latest answer")];
        var earlier = SubagentRunHistoryItem.Create(new() { Id = "first", ConversationId = "child", ParentRunId = "earlier",
            TriggerMessageId = "first-task", ResultMessageId = "first-answer", Status = "completed", StatusDetail = "waiting_for_approval" }, messages, parents);
        var latest = SubagentRunHistoryItem.Create(new() { Id = "latest", ConversationId = "child", ParentRunId = "later",
            TriggerMessageId = "latest-task", ResultMessageId = "latest-answer", Status = "failed", ErrorMessage = "Latest failure" }, messages, parents);
        Assert.Equal("Earlier instruction", earlier.Assignment);
        Assert.Equal("Earlier answer", earlier.Result);
        Assert.Equal("Completed", earlier.StatusLabel);
        Assert.Equal("Compare the earlier sources", earlier.ParentTitle);
        Assert.Null(earlier.Error);
        Assert.Equal("Latest instruction", latest.Assignment);
        Assert.Equal("Latest answer", latest.Result);
        Assert.Equal("Needs attention", latest.StatusLabel);
        Assert.Equal("Check the new source", latest.ParentTitle);
        Assert.Equal("Latest failure", latest.Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void MissingMessageIdentitiesNeverSelectAnUnrelatedEmptyIdentity(string? id)
    {
        var item = SubagentRunHistoryItem.Create(new() { Id = "assignment", ConversationId = "child", Status = "completed",
            TriggerMessageId = id, ResultMessageId = id }, [Message(id!, "user", "Unrelated instruction"), Message(id!, "assistant", "Unrelated answer")],
            new Dictionary<string, SubagentParentTask>());
        Assert.Equal("Assignment text is not included in the loaded history.", item.Assignment);
        Assert.Empty(item.Result);
        Assert.Equal("Parent task outside the loaded history", item.ParentTitle);
    }

    [Fact]
    public void MatchingIdsFromAnotherConversationOrRoleAreNotAssignmentContent()
    {
        var foreign = Message("task", "user", "Foreign instruction"); foreign.ConversationId = "other";
        var item = SubagentRunHistoryItem.Create(new() { Id = "assignment", ConversationId = "child", Status = "completed",
            TriggerMessageId = "task", ResultMessageId = "answer" }, [foreign, Message("answer", "user", "A user is not an assistant result")],
            new Dictionary<string, SubagentParentTask>());
        Assert.Equal("Assignment text is not included in the loaded history.", item.Assignment);
        Assert.Empty(item.Result);
    }

    [Theory]
    [InlineData("image")]
    [InlineData("audio")]
    [InlineData("video")]
    [InlineData("document")]
    [InlineData("file")]
    public void ExactMediaOnlyAssignmentAndResultArePresentWithoutBorrowingOtherText(string type)
    {
        var instruction = Message("task", "user", ""); instruction.Content = [new() { Type = type }];
        var result = Message("answer", "assistant", ""); result.Content = [new() { Type = type }];
        var foreign = Message("answer", "assistant", "Unrelated latest result"); foreign.ConversationId = "other";
        var item = SubagentRunHistoryItem.Create(new() { Id = "assignment", ConversationId = "child", Status = "completed",
            TriggerMessageId = "task", ResultMessageId = "answer" }, [foreign, instruction, result],
            new Dictionary<string, SubagentParentTask>());
        Assert.Equal("Assignment includes media. View it in Worker activity.", item.Assignment);
        Assert.Equal("Result includes media. View it in Worker activity.", item.Result);
        Assert.Equal("Result", item.ResultNotice);
    }

    [Fact]
    public void MixedContentUsesTheFirstMatchingMessageAndKeepsTheFocusedFailure()
    {
        var answer = Message("answer", "assistant", "First");
        answer.Content.Add(new() { Type = "image" });
        answer.Content.Add(new() { Type = "text", Text = " " });
        answer.Content.Add(new() { Type = "text", Text = "Last" });
        var run = new RunDto
        {
            Id = "run", ConversationId = "child", ParentRunId = "parent", ResultMessageId = "answer",
            TriggerMessageId = "task", Status = "failed", StatusDetail = "running", ErrorMessage = "Stopped"
        };

        var item = SubagentRunHistoryItem.Create(run, [answer, Message("answer", "assistant", "Duplicate")],
            new Dictionary<string, SubagentParentTask>(), focusedParentRunId: "parent");

        Assert.True(item.IsFocused);
        Assert.Equal("task", item.InstructionMessageId);
        Assert.Equal("failed", item.Status);
        Assert.Equal("Stopped", item.Error);
        Assert.Equal("First\n\nLast", item.Outcome);
    }

    private static ChatMessage Message(string id, string role, string text) => new()
    { Id = id, ConversationId = "child", Role = role, Content = [new() { Type = "text", Text = text }] };
}
