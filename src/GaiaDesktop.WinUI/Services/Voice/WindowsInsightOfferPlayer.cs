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
    public async Task SpeakAsync(CancellationToken token)
    {
        using var synthesizer = new SpeechSynthesizer();
        using var stream = await synthesizer.SynthesizeTextToStreamAsync(
            "You have an update in GAIA. You can review it in Insights.").AsTask(token);
        using var source = MediaSource.CreateFromStream(stream, stream.ContentType);
        using var player = new MediaPlayer { AutoPlay = false, Source = source };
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
