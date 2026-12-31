using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using Gaia.Sdk.Contracts.Services.Common;
using Gaia.Sdk.Conversations;
using Gaia.Sdk.Runs;
using GaiaDesktop.Services.Conversations;
using GaiaDesktop.Shared.ViewModels.Voice;

namespace GaiaDesktop.Tests;

public sealed class VoiceHistoryRecoveryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PagedApprovalsStayUnavailableWhenRunLookupFails(bool cancel)
    {
        var tool = new MessageContentItem { Type = "tool_invocation", Status = "requires_approval" };
        var page = new MessagePage
        {
            Messages = [new()
            {
                Id = "reply",
                ConversationId = "call",
                Voice = new() { Kind = "task_result", TaskId = "task", SessionId = "session" },
                Content = [tool]
            }]
        };
        using var lifetime = new CancellationTokenSource();
        var conversations = Stub<IConversationsClient>(_ => Task.FromResult(page));
        CancellationToken forwarded = default;
        var runs = Stub<IRunsClient>(args =>
        {
            forwarded = (CancellationToken)args![2]!;
            if (!cancel)
                throw new IOException("No history");

            lifetime.Cancel();
            return Task.FromCanceled<IReadOnlyList<RunDto>>(forwarded);
        });
        var service = new ConversationService(conversations, Stub<ILoggerService>(_ => null), runs);

        var loading = service.GetMessagePageAsync("call", new(), lifetime.Token);
        if (cancel)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loading);
        else
            Assert.Same(page, await loading);

        Assert.Equal(lifetime.Token, forwarded);
        Assert.True(tool.ApprovalStatusUnavailable);
        Assert.Null(tool.TerminalTaskStatus);
    }

    [Fact]
    public void PersistedAssistantReplacesPreviewAndCorrectsKnownPartWithoutRole()
    {
        var transcript = new RealtimeTranscript();
        Assert.True(transcript.AppendPreview("working"));
        Assert.False(transcript.Apply(JsonSerializer.SerializeToElement(new
        {
            type = "conversation.message.persisted",
            message = new { role = "assistant", id = "reply", content = new[] { new { type = "image" } } }
        })));
        Assert.Equal("working", transcript.Text);

        Assert.True(transcript.Apply(JsonSerializer.SerializeToElement(new
        {
            type = "conversation.message.persisted",
            message = new
            {
                role = "assistant",
                id = "reply",
                content = new[]
                {
                    new { type = "text", text = "first", contentItemId = "a" },
                    new { type = "text", text = "second", contentItemId = "b" }
                }
            }
        })));
        Assert.True(transcript.Apply(JsonSerializer.SerializeToElement(new
        {
            type = "conversation.entry.content_item.updated",
            entryId = "reply",
            contentItem = new { type = "text", text = "revised", contentItemId = "b" }
        })));

        Assert.Equal($"first{Environment.NewLine}revised", transcript.Text);
        Assert.False(transcript.AppendPreview("stale"));
    }

    private static T Stub<T>(Func<object?[]?, object?> invoke) where T : class
    {
        var proxy = DispatchProxy.Create<T, ChatImageDraftSettingsTests.InterfaceStub>();
        ((ChatImageDraftSettingsTests.InterfaceStub)(object)proxy).Handler = (_, args) => invoke(args);
        return proxy;
    }
}

public sealed partial class VoiceTaskViewModelTests
{
    [Fact]
    public async Task ReorderRetainsDistinctDuplicateRowsAndRefreshesMediaInPlace()
    {
        var data = new Data();
        data.Current.Status = "running";
        data.Current.PendingApproval = null;
        data.Current.PartialMessage = new()
        {
            ContentItems = [
                new() { Type = "text", ContentItemId = "reused", Text = "one" },
                new() { Type = "text", ContentItemId = "reused", Text = "two" },
                new() { Type = "image", MediaId = "image", FileName = "before.png" },
                new() { Type = "text", Text = "unchanged" },
                new() { Type = "text", Text = "removed" }
            ]
        };
        var model = Create(data);
        await model.RefreshAsync(CancellationToken.None);
        var prior = model.Content.ToArray();

        data.Current.PartialMessage.ContentItems = [
            new() { Type = "image", MediaId = "image", FileName = "after.png" },
            new() { Type = "text", ContentItemId = "reused", Text = "revised" },
            new() { Type = "text", Text = "unchanged" },
            new() { Type = "text", ContentItemId = "reused", Text = "two" }
        ];
        await model.RefreshAsync(CancellationToken.None);

        Assert.Equal([prior[2], prior[0], prior[3], prior[1]], model.Content);
        Assert.Equal("after.png", prior[2].Item.FileName);
        Assert.Equal("revised", prior[0].Item.Text);
        Assert.Equal("two", prior[1].Item.Text);
    }
}
