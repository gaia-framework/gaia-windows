using System.Text.Json;
using GaiaDesktop.Shared.ViewModels.Voice;

namespace GaiaDesktop.Tests;

public sealed partial class LiveCallViewModelTests
{
    private static JsonElement Preview(string speaker, string text, string id = "current") =>
        Event(new { type = "voice.caption.preview", speaker, id, text });

    [Fact]
    public async Task StreamingPreviewsReplaceEachSpeakerWithoutEnteringSavedHistoryOrTaskFlow()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        var messages = 0;
        model.MessageUpdated += (_, _, _) => messages++;
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));

        await model.ApplyAsync(Preview("user", "I approve"));
        await model.ApplyAsync(Preview("assistant", "I"));
        await model.ApplyAsync(Preview("user", "I do not approve"));
        await model.ApplyAsync(Preview("assistant", "I understand"));

        Assert.Equal("You: I do not approve\nAssistant: I understand", model.CaptionPreview);
        Assert.Empty(model.CaptionText);
        Assert.Empty(model.Captions);
        Assert.Empty(model.Tasks);
        Assert.Equal(0, messages);

        await model.ApplyAsync(Preview("user", ""));
        Assert.Equal("Assistant: I understand", model.CaptionPreview);
        await model.ApplyAsync(Preview("assistant", ""));
        await model.ApplyAsync(Event(new
        {
            type = "conversation.entry.added",
            entry = new { id = "saved", speaker = "assistant", revision = 1, text = "Understood.", messageId = "message" }
        }));

        Assert.Empty(model.CaptionPreview);
        Assert.Equal("Understood.", Assert.Single(model.Captions).Text);
        Assert.Equal(1, messages);
    }

    [Fact]
    public async Task PreviewsRespectInterruptionsRecoveryAndIdentityBoundaries()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        var session = new RecoveringSession();
        model.Begin(session);
        await model.ApplyAsync(Preview("user", "Before ready"));
        Assert.Empty(model.CaptionPreview);

        var ready = Event(new { type = "voice.session.ready", recording = new { allowed = false } });
        await model.ApplyAsync(ready);
        await model.ApplyAsync(Preview("assistant", "Earlier", "previous"));
        await model.ApplyAsync(Preview("assistant", "Later"));
        await model.ApplyAsync(Preview("assistant", "", "previous"));
        await model.ApplyAsync(Preview("unknown", "Ignored"));
        await model.ApplyAsync(Preview("assistant", "Missing ID", " "));
        await model.ApplyAsync(Event(new { type = "voice.caption.preview", speaker = "assistant", id = "current", text = 1 }));
        await model.ApplyAsync(JsonSerializer.SerializeToElement(new
        {
            type = "voice.caption.preview", sessionId = "s", conversationId = "conversation", epoch = 1, generation = 2,
            payload = new { speaker = "assistant", id = "current", text = "Stale" }
        }));
        Assert.Equal("Assistant: Later", model.CaptionPreview);

        await model.ApplyAsync(Preview("user", "Wait"));
        await model.ApplyAsync(Event(new { type = "voice.playback.clear" }));
        Assert.Equal("You: Wait", model.CaptionPreview);
        session.Recover();
        Assert.Empty(model.CaptionPreview);

        await model.ApplyAsync(ready);
        await model.ApplyAsync(Preview("assistant", "Ending"));
        await model.ApplyAsync(Event(new { type = "voice.session.closed" }));
        await model.ApplyAsync(Preview("assistant", "Too late"));
        Assert.Empty(model.CaptionPreview);
    }

    [Fact]
    public async Task CaptionBurstNeverBlocksAudioOrReappearsAfterReplacement()
    {
        using var audio = new Audio();
        var dispatcher = new DeferredDispatcher();
        using var model = new LiveCallViewModel(dispatcher, audio, null);
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
        dispatcher.Hold = true;

        for (var length = 1; length <= 128; length++)
            Assert.True(model.ApplyAsync(Preview("assistant", new string('a', length))).IsCompletedSuccessfully);

        await model.ApplyAsync(Event(new { type = "voice.audio.delta", audioSequence = 1, audio = "AAA=" }));
        Assert.Equal(1, audio.Played);
        Assert.Empty(model.CaptionPreview);
        dispatcher.Drain();
        Assert.Equal("Assistant: " + new string('a', 128), model.CaptionPreview);

        dispatcher.Hold = true;
        await model.ApplyAsync(Preview("user", "Old call"));
        model.Begin(new Session());
        dispatcher.Drain();
        Assert.Empty(model.CaptionPreview);
    }
}
