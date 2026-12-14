using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Tests;

public sealed partial class ToolStatusTests
{
    [Fact]
    public async Task WorkerRunUpdatesPublishSourceAndDeltasTogetherInUiOrder()
    {
        var fixture = new Fixture();
        void Publish(string text, string? runId) => fixture.Events.PublishMessageReceived(new MessageReceivedEvent
        {
            ChatId = "chat",
            Message = new ChatResponseDto { RunId = runId, Content = [new() { Type = "text", Text = text }] }
        });

        Publish("Hello", null);
        var assistant = Assert.Single(fixture.Page.Messages);
        Assert.Null(assistant.SourceRunId);
        var changes = new List<string?>();
        assistant.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(ChatMessageViewModel.SourceRunId))
                changes.Add(assistant.SourceRunId);
        };

        fixture.Dispatcher.Hold = true;
        await Task.Run(() =>
        {
            Publish(", ", "run");
            Publish("wrong", "other-run");
            Publish("world", "run");
        });

        Assert.Empty(changes);
        Assert.Null(assistant.SourceRunId);
        Assert.Equal("Hello", Assert.Single(assistant.Content).Text);
        fixture.Dispatcher.Flush();
        Assert.Equal("run", Assert.Single(changes));
        Assert.Equal("Hello, world", Assert.Single(assistant.Content).Text);
        Assert.Same(assistant, Assert.Single(fixture.Page.Messages));
    }
}
