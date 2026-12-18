using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Chat;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed class VoiceChatTimelineTests
{
    [Fact]
    public async Task PopOutShowsLatestTypedTurnImmediatelyAndCopyKeepsTheFullTranscript()
    {
        string? copied = null;
        var clipboard = (ChatImageDraftSettingsTests.InterfaceStub)Stub(typeof(GaiaDesktop.Shared.Services.Common.IWindowsClipboardService));
        clipboard.Handler = (method, args) =>
        {
            if (method.Name == "CopyToClipboard") copied = (string)args![0]!;
            return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
        };
        var constructor = typeof(VoiceChatViewModel).GetConstructors().Single();
        using var page = (VoiceChatViewModel)constructor.Invoke(constructor.GetParameters()
            .Select(p => p.IsOptional ? null : p.ParameterType.IsInstanceOfType(clipboard) ? clipboard : Stub(p.ParameterType)).ToArray());
        page.LiveCall.Begin((ILiveVoiceSession)Stub(typeof(ILiveVoiceSession)));
        await page.LiveCall.ApplyAsync(Ready());
        var first = new string('a', 220) + "😀" + new string('b', 177);
        await page.LiveCall.ApplyAsync(Caption("assistant", 1, first));
        Assert.EndsWith(new string('b', 177), page.TranscriptPreview);
        Assert.True(page.TranscriptPreview.Length <= 180);
        Assert.DoesNotContain('\uDE00', page.TranscriptPreview);
        await page.LiveCall.ApplyAsync(JsonSerializer.SerializeToElement(new
        {
            type = "message.persisted", sessionId = "session", conversationId = "conversation",
            payload = new { role = "user", provenance = "typed", messageId = "typed",
                content = new[] { new { type = "text", text = "Can we start again?" } } }
        }));
        Assert.Equal("… user: Can we start again?", page.TranscriptPreview);

        JsonElement Preview(string text) => JsonSerializer.SerializeToElement(new
        {
            type = "voice.caption.preview", sessionId = "session", conversationId = "conversation",
            payload = new { speaker = "assistant", id = "preview", text }
        });

        await Assert.PropertyChangedAsync(page, nameof(page.TranscriptPreview),
            () => page.LiveCall.ApplyAsync(Preview("Of course")));
        Assert.Equal("Assistant: Of course", page.TranscriptPreview);
        page.CopyTranscriptCommand.Execute(null);
        Assert.Equal($"assistant: {first}\nuser: Can we start again?", copied);

        await page.LiveCall.ApplyAsync(Preview(""));
        Assert.Equal("… user: Can we start again?", page.TranscriptPreview);
    }

    [Fact]
    public async Task LiveCaptionsUseCanonicalChatRowsAndPreserveMediaThroughRevisionsAndRecovery()
    {
        using var page = Create();
        page.CurrentConversation = new()
        {
            Id = "conversation"
        };
        page.LiveCall.Begin((ILiveVoiceSession)Stub(typeof(ILiveVoiceSession)));
        await page.LiveCall.ApplyAsync(Ready());

        var image = new MessageContentItem
        {
            Type = "image",
            MediaId = "image",
            Url = "https://fixture.invalid/image"
        };
        var saved = new ChatMessageViewModel(new ChatMessageDto { Id = "user-message", ConversationId = "conversation", Role = "user", Content = [new() { Type = "text", Text = "Earlier caption" }, image] });
        page.Messages.Add(saved);
        await page.LiveCall.ApplyAsync(Caption("user", 1, "Weather in Monroe"));
        await page.LiveCall.ApplyAsync(Caption("assistant", 1, "Which state?"));
        await page.LiveCall.ApplyAsync(Caption("user", 3, "Weather in Monroe, Michigan"));
        await page.LiveCall.ApplyAsync(Caption("user", 2, "Old text"));
        await page.LiveCall.ApplyAsync(Caption("user", 3, "Duplicate text"));

        Assert.Equal(2, page.TimelineMessages.Count);
        Assert.Same(saved, page.TimelineMessages[0]);
        Assert.Same(image, saved.Content.Single(item => item.Type == "image"));
        Assert.Equal("Weather in Monroe, Michigan", saved.Content.Single(item => item.Type == "text").Text);
        Assert.Equal("session", saved.Voice?.SessionId);
        Assert.Equal("assistant", page.TimelineMessages[1].Role);
        Assert.Equal("Which state?", page.TimelineMessages[1].Content.Single().Text);
        page.LiveCall.StopAudio();

        Assert.Equal(2, page.TimelineMessages.Count);
    }

    [Fact]
    public async Task OldCallEvidenceCannotEnterANewConversation()
    {
        using var page = Create();
        page.CurrentConversation = new()
        {
            Id = "conversation"
        };
        page.LiveCall.Begin((ILiveVoiceSession)Stub(typeof(ILiveVoiceSession)));
        await page.LiveCall.ApplyAsync(Ready());
        page.CurrentConversation = new()
        {
            Id = "other"
        };
        await page.LiveCall.ApplyAsync(Caption("user", 1, "Old conversation"));

        Assert.Empty(page.TimelineMessages);
    }

    [Fact]
    public async Task TaskResultKeepsItsPlaceBeforeTheSpokenAnswerEvenWhenDetailsArriveLater()
    {
        using var page = Create();
        page.CurrentConversation = new()
        {
            Id = "conversation"
        };
        page.LiveCall.Begin((ILiveVoiceSession)Stub(typeof(ILiveVoiceSession)));
        await page.LiveCall.ApplyAsync(Ready());

        var result = JsonSerializer.SerializeToElement(new { type = "voice.task.result", sessionId = "session", conversationId = "conversation", payload = new { taskId = "task", runId = "run", resultMessageId = "result-message", status = "completed" } });
        await page.LiveCall.ApplyAsync(result);
        await page.LiveCall.ApplyAsync(Caption("assistant", 1, "The result is ready."));
        await page.LiveCall.ApplyAsync(result);

        Assert.Equal(2, page.TimelineMessages.Count);
        Assert.Equal("result-message", page.TimelineMessages[0].Id);
        Assert.True(page.TimelineMessages[0].IsVoiceTaskResult);
        Assert.Equal("assistant-message", page.TimelineMessages[1].Id);
        Assert.Empty(page.TimelineMessages[0].Content); // No invented spoken text or duplicate result.
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TaskToolUpdatesUseInvocationIdentityBeforeContentIdentity(bool sameInvocation)
    {
        using var page = Create();
        page.CurrentConversation = new()
        {
            Id = "conversation"
        };

        var first = new MessageContentItem
        {
            Type = "tool_invocation",
            ToolInvocationId = "call-1",
            ContentItemId = "content-1",
            Status = "requires_approval"
        };
        var row = new ChatMessageViewModel(new ChatMessageDto { Id = "result", ConversationId = "conversation", Role = "assistant", Voice = new() { SessionId = "session", Kind = "task_result", TaskId = "task" }, Content = [first] });
        page.Messages.Add(row);

        var update = new ChatMessageDto
        {
            Id = "result",
            ConversationId = "conversation",
            Role = "assistant",
            Voice = row.Voice,
            Content = [new()
            {
                Type = "tool_invocation",
                ToolInvocationId = sameInvocation ? "call-1" : "call-2",
                ContentItemId = sameInvocation ? "content-2" : "content-1",
                Status = "completed"
            }

            ]
        };
        typeof(ChatPageViewModel).GetMethod("ApplyLiveTimelineMessage", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [update, null, null]);

        Assert.Same(row, Assert.Single(page.Messages));

        if (sameInvocation)
        {
            Assert.Same(first, Assert.Single(row.Content));
            Assert.Equal("completed", first.Status);
        }
        else
        {
            Assert.Equal(2, row.Content.Count);
            Assert.Equal("requires_approval", first.Status);
            Assert.Contains(row.Content, item => item.ToolInvocationId == "call-2");
        }
    }

    [Fact]
    public void CorrectedTaskCompletesInPlaceAndCancelledOriginalStaysDistinctThroughStaleHistory()
    {
        using var page = Create();
        page.CurrentConversation = new()
        {
            Id = "conversation"
        };

        var cancelled = new MessageContentItem
        {
            Type = "tool_invocation",
            ToolInvocationId = "old-call",
            Status = "requires_approval",
            TerminalTaskStatus = "cancelled"
        };
        var corrected = new MessageContentItem
        {
            Type = "tool_invocation",
            ToolInvocationId = "corrected-call",
            Status = "requires_approval"
        };
        ChatMessageDto Message(string id, MessageContentItem item) => new()
        {
            Id = id,
            ConversationId = "conversation",
            Role = "assistant",
            Voice = new()
            {
                SessionId = "session",
                TaskId = "task",
                Kind = "task_result"
            },
            Content = [item]
        };

        var oldRow = new ChatMessageViewModel(Message("old-result", cancelled));
        var correctedRow = new ChatMessageViewModel(Message("corrected-result", corrected));
        page.Messages.Add(oldRow);
        page.Messages.Add(correctedRow);
        void Apply(ChatMessageDto message) => typeof(ChatPageViewModel).GetMethod("ApplyLiveTimelineMessage", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [message, null, null]);

        foreach (var status in new[]
        {
            "approved",
            "executing",
            "completed",
            "requires_approval"
        }

        )
            Apply(Message("corrected-result", new() { Type = "tool_invocation", ToolInvocationId = "corrected-call", Status = status }));

        Apply(Message("old-result", new() { Type = "tool_invocation", ToolInvocationId = "old-call", Status = "requires_approval" }));

        Assert.Equal(2, page.Messages.Count);
        Assert.Same(oldRow, page.Messages[0]);
        Assert.Same(correctedRow, page.Messages[1]);
        Assert.Same(corrected, Assert.Single(correctedRow.Content));
        Assert.Equal("Completed", corrected.ToolStatusLabel);
        Assert.Same(cancelled, Assert.Single(oldRow.Content));
        Assert.Equal("Approval no longer active", cancelled.ToolStatusLabel);
        Assert.Equal("requires_approval", cancelled.Status);
    }

    private static JsonElement Ready() => JsonSerializer.SerializeToElement(new { type = "voice.session.ready", sessionId = "session", conversationId = "conversation", payload = new { recording = new { allowed = false } } });

    private static JsonElement Caption(string speaker, int revision, string text) => JsonSerializer.SerializeToElement(new { type = "conversation.entry.updated", sessionId = "session", conversationId = "conversation", payload = new { entry = new { id = speaker + "-entry", messageId = speaker + "-message", sessionId = "session", speaker, revision, text, index = speaker == "user" ? 0 : 1, epoch = 1, partial = true } } });

    private static ChatPageViewModel Create()
    {
        var constructor = typeof(ChatPageViewModel).GetConstructors().Single();

        return (ChatPageViewModel)constructor.Invoke(constructor.GetParameters().Select(p => p.ParameterType.IsInterface ? Stub(p.ParameterType) : null).ToArray());
    }

    private static object Stub(Type contract)
    {
        var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
        ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = (method, args) =>
        {
            if (method.Name == "RunOnUIThreadAsync")
            {
                ((Action)args![0]!)();

                return Task.CompletedTask;
            }

            if (method.Name == "CreateViewModelFromDto")
                return new ChatMessageViewModel((ChatMessageDto)args![0]!);

            return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
        };

        return proxy;
    }
}
