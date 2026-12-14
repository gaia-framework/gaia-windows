using System.Reflection;
using System.Text.Json;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed class RealtimeTranscriptTests
{
    [Fact]
    public async Task ProviderDeltaIsSupersededByTheSameCanonicalTextAndFinalizedOnce()
    {
        using var page = Create();
        await Receive(page, new { type = "response.output_audio_transcript.delta", delta = "GA" });
        Assert.Equal("GA", page.Transcript);

        await Receive(page, new { type = "conversation.entry.delta", entryId = "a", entryRole = "assistant", contentItemId = "text", delta = "GA" });
        await Receive(page, new { type = "response.output_audio_transcript.delta", delta = "IA" });
        await Receive(page, new { type = "conversation.entry.delta", entryId = "a", entryRole = "assistant", contentItemId = "text", delta = "IA" });
        Assert.Equal("GAIA", page.Transcript);

        var content = new[] { new { type = "text", text = "GAIA!", contentItemId = "text" } };
        await Receive(page, new { type = "conversation.entry.completed", entryId = "a", content });
        await Receive(page, new { type = "conversation.message.persisted", entryId = "a", message = new { role = "assistant", content } });
        Assert.Equal("GAIA!", page.Transcript);
        Assert.Equal("GAIA!", Assert.Single(page.DisplayContent).Text);
    }

    [Fact]
    public async Task CorrectionsReplaceTheirOwnTurnAndNeverReadOutIntermediateContent()
    {
        using var page = Create();
        await Receive(page, new { type = "conversation.entry.delta", entryId = "u1", entryRole = "user", contentItemId = "voice", delta = "A question" });
        await Receive(page, new { type = "conversation.entry.delta", entryId = "a1", entryRole = "assistant", contentType = "intermediate_text", delta = "hidden" });
        await Receive(page, new { type = "response.output_audio_transcript.delta", delta = "My" });
        await Receive(page, new { type = "conversation.entry.delta", entryId = "a1", entryRole = "assistant", contentItemId = "t", delta = "My answer" });
        await Receive(page, new { type = "input_audio_buffer.speech_started" });
        await Receive(page, new { type = "conversation.entry.delta", entryId = "u2", entryRole = "user", contentItemId = "voice", delta = "Next question" });
        await Receive(page, new { type = "conversation.entry.content_item.updated", entryId = "a1", entryRole = "assistant", contentItemId = "t", contentItem = new { type = "text", text = "Final answer" } });
        await Receive(page, new { type = "conversation.entry.delta", entryId = "a2", entryRole = "assistant", contentItemId = "t", delta = "Next answer" });
        Assert.Equal(string.Join(Environment.NewLine, "A question", "Final answer", "Next question", "Next answer"), page.Transcript);
    }

    [Fact]
    public async Task RawOnlyResponsesKeepTheirWordsAndAreClearedBetweenCalls()
    {
        using var page = Create();
        await Receive(page, new { type = "response.output_audio_transcript.delta", delta = "Hello " });
        await Receive(page, new { type = "response.output_audio_transcript.delta", delta = "there" });
        await Receive(page, new { type = "response.done" });
        await Receive(page, new { type = "response.output_audio_transcript.delta", delta = "Again" });
        Assert.Equal("Hello there" + Environment.NewLine + "Again", page.Transcript);

        await (Task)typeof(VoiceChatViewModel).GetMethod("StopRecordingAndCleanupAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, [])!;
        await Receive(page, new { type = "response.output_audio_transcript.delta", delta = "New call" });
        Assert.Equal("New call", page.Transcript);
    }

    private static Task Receive(VoiceChatViewModel page, object message) =>
        (Task)typeof(VoiceChatViewModel).GetMethod("HandleTextMessageAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(page, [JsonSerializer.Serialize(message)])!;

    private static VoiceChatViewModel Create()
    {
        object Stub(Type contract)
        {
            var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = (method, args) =>
            {
                if (method.Name == "RunOnUIThreadAsync")
                {
                    ((Action)args![0]!)();
                    return Task.CompletedTask;
                }

                return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            };

            return proxy;
        }

        var constructor = typeof(VoiceChatViewModel).GetConstructors().Single();
        return (VoiceChatViewModel)constructor.Invoke(constructor.GetParameters().Select(p => p.IsOptional ? null : Stub(p.ParameterType)).ToArray());
    }
}
