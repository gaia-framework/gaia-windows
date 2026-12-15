using System;
using System.Threading;
using System.Threading.Tasks;
using GaiaDesktop.Services.Voice;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace GaiaDesktop.WinUI.Services.Voice;

public sealed class WindowsInsightOfferPlayer : IInsightOfferPlayer
{
    private readonly Func<MediaPlayer> createPlayer;

    public WindowsInsightOfferPlayer() : this(() => new MediaPlayer())
    {
    }

    internal WindowsInsightOfferPlayer(Func<MediaPlayer> createPlayer) => this.createPlayer = createPlayer;

    public Task SpeakAsync(CancellationToken token) =>
        SpeakTextAsync("You have an update in GAIA. You can review it in Insights.", token);

    public async Task SpeakTextAsync(string text, CancellationToken token)
    {
        using var synthesizer = new SpeechSynthesizer();
        using var stream = await synthesizer.SynthesizeTextToStreamAsync(text).AsTask(token);
        using var source = MediaSource.CreateFromStream(stream, stream.ContentType);
        using var player = createPlayer();
        player.AutoPlay = false;
        player.Source = source;
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.MediaEnded += (_, _) => ended.TrySetResult();
        player.MediaFailed += (_, _) => ended.TrySetException(new InvalidOperationException("Playback failed."));

        token.ThrowIfCancellationRequested();
        player.Play();
        try
        {
            await ended.Task.WaitAsync(token);
        }
        finally
        {
            player.Pause();
        }
    }
}
