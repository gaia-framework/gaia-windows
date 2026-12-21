using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Models.Chat.Interactive;
using GaiaDesktop.Shared.Events;

namespace GaiaDesktop.Tests;

public sealed partial class ToolStatusTests
{
    [Theory]
    [InlineData("after approval")]
    [InlineData("before approval")]
    [InlineData("paused run")]
    public async Task RunContinuationAttachesTheSavedAnswerToTheCorrectRun(string phase)
    {
        var slider = new AnswerNode("food", "", "slider", "Daily food", "60|20|120|5", []);
        var item = new MessageContentItem
        {
            Type = "tool_invocation", FunctionName = "present_ui", ToolId = "interactiveAnswers",
            ToolInvocationId = "planner", Status = "completed",
            DisplayResult = JsonSerializer.SerializeToElement(new
            {
                value = new { version = 2, title = "Japan", nodes = new[] { slider } }
            }, GaiaJson.Options)
        };
        var message = StoredToolMessage(item);
        message.RunId = "run";
        var result = JsonSerializer.Serialize(new { runId = "run", status = "completed", message }, GaiaJson.Options);
        var session = new InteractiveSession(new Endpoint(), new InteractiveAnswerSessionTests.Authority(),
            null!, new Settings(), null!, null!);
        var fixture = new Fixture(request =>
        {
            if (request.Method == HttpMethod.Post) return Task.FromResult(Response("{}"));

            var isRecovery = request.RequestUri!.AbsolutePath.EndsWith("/recovery", StringComparison.Ordinal);
            return Task.FromResult(Response(isRecovery ? Recovery("completed") : result));
        }, interactive: session);

        using var page = fixture.Page;
        var unrelated = StoredToolMessage(item);
        unrelated.RunId = "earlier";
        unrelated.Id = "other";
        fixture.Conversations.Messages.AddRange([unrelated, message]);

        if (phase != "after approval") fixture.Publish(item, 1);

        if (phase == "paused run")
        {
            fixture.Events.PublishMessageReceived(new MessageReceivedEvent
            {
                ChatId = "chat",
                Message = new ChatResponseDto { RunId = "run", SettledRunStatus = "completed" }
            });
        }
        else
        {
            var approval = fixture.PublishApproval();
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(approval.ApproveCommand).ExecuteAsync(null);
        }

        var answer = Assert.Single(page.Messages.SelectMany(row => row.Answers));
        Assert.Equal(message.Id, answer.Message);
        Assert.Equal("planner", Assert.Single(answer.Parts).Invocation);
    }
}
