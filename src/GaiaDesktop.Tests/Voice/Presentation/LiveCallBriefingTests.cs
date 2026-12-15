using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Voice;

namespace GaiaDesktop.Tests;

public sealed partial class LiveCallViewModelTests
{
    private sealed class BriefingClock : TimeProvider
    {
        private long timestamp;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Interlocked.Read(ref timestamp);
        public void Advance(long ms) => Interlocked.Add(ref timestamp, ms);
    }

    [Fact]
    public async Task InterleavedCallerCompletionStartsANewQuietWindow()
    {
        using var audio = new Audio();
        var coordinator = new Offers();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null, coordinator);
        model.Begin(new Session(), "conversation");
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
        var clock = new BriefingClock();
        var request = new InsightBriefingRequest(1, clock);
        coordinator.Display!(request);
        Assert.True(request.MicrophoneActivity());
        await model.ApplyAsync(Event(new { type = "conversation.entry.added",
            entry = new { id = "u", speaker = "user", revision = 1, text = "Read my", partial = true } }));
        await model.ApplyAsync(Event(new { type = "conversation.entry.added",
            entry = new { id = "a", speaker = "assistant", revision = 1, text = "Okay." } }));
        clock.Advance(800);
        await model.ApplyAsync(Event(new { type = "conversation.entry.updated",
            entry = new { id = "u", speaker = "user", revision = 2, text = "Read my briefing." } }));
        Assert.True(coordinator.Speaking);
        var result = request.WaitForAnswerAsync(() => false, default);
        clock.Advance(1600);
        await Task.Delay(250);
        Assert.False(result.IsCompleted);
        clock.Advance(400);
        Assert.True(await result.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.False(request.Answer(true));
    }

    [Fact]
    public async Task VisibleBriefingSupportsExplicitChoicesAndIgnoresAReplacedSession()
    {
        using var audio = new Audio();
        var coordinator = new Offers();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null, coordinator);
        model.Begin(new Session(), "conversation");
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = true } }));
        Assert.False(model.HasBriefing);
        var request = new InsightBriefingRequest(2, TimeProvider.System);
        var display = coordinator.Display!;
        display(request);
        Assert.True(model.HasBriefing);
        Assert.Contains("2 personal updates", model.BriefingLabel);
        model.DismissBriefingCommand.Execute(null);
        model.ReadBriefingCommand.Execute(null);
        Assert.False(await request.WaitForAnswerAsync(() => false, default));
        model.Begin(new Session());
        display(request);
        Assert.False(model.HasBriefing);
    }

    [Fact]
    public async Task LiveCallerNeedsANewTurnAndAssistantBoundaryAndOnlyOneAnswer()
    {
        using var audio = new Audio();
        var coordinator = new Offers();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null, coordinator);
        model.Begin(new Session(), "conversation");
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
        var request = new InsightBriefingRequest(1, TimeProvider.System);
        coordinator.Display!(request);
        Assert.True(request.MicrophoneActivity());
        await model.ApplyAsync(Event(new { type = "conversation.entry.added",
            entry = new { id = "u", speaker = "user", revision = 1, text = "Read my", partial = true } }));
        await model.ApplyAsync(Event(new { type = "conversation.entry.updated",
            entry = new { id = "u", speaker = "user", revision = 2, text = "Read my briefing." } }));
        await model.ApplyAsync(Event(new { type = "conversation.entry.added",
            entry = new { id = "a", speaker = "assistant", revision = 1, text = "All right." } }));
        Assert.True(coordinator.Speaking);
        Assert.True(await request.WaitForAnswerAsync(() => false, default).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(request.Answer(false));
        await model.ApplyAsync(Event(new { type = "voice.recording.updated", fullCallActive = true }));
        Assert.False(model.HasBriefing);
    }
}
