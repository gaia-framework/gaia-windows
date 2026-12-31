using GaiaDesktop.Services.Audio;
using NAudio;
using NAudio.Wave;

namespace GaiaDesktop.Tests;

public sealed class RealtimePlaybackLifecycleTests
{
    // The output is simulated. The upstream resampler uses Windows Media Foundation.
    private static readonly string Audio = Convert.ToBase64String(new byte[96000]);

    [Fact]
    public async Task FailedDeviceResetDoesNotBlockHangupOrTheNextPlayback()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var first = new Output { FailReset = true };
        var next = new Output();
        var outputs = new Queue<Output>([first, next]);
        using var service = new AudioSessionService { CreateOutput = outputs.Dequeue };

        await service.PlayAudioFromBase64(Audio);
        Assert.Equal(PlaybackState.Playing, first.PlaybackState);
        service.ClearPlayer();
        Assert.Equal(1, first.Releases);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.WaitForPlaybackCompletionAsync());

        await service.PlayAudioFromBase64(Audio);
        Assert.Equal(PlaybackState.Playing, next.PlaybackState);
        service.ClearPlayer();
        Assert.Equal(1, next.Releases);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlaybackSetupErrorSurvivesDisposalAndDoesNotBlockHangup(bool cleanupFails)
    {
        if (!OperatingSystem.IsWindows())
            return;

        var first = new Output
        {
            FailPrepare = true,
            OnRelease = cleanupFails ? () => throw new InvalidOperationException("Playback buffer not prepared.") : null
        };
        var next = new Output();
        var outputs = new Queue<Output>([first, next]);
        using var service = new AudioSessionService { CreateOutput = outputs.Dequeue };

        var error = await Assert.ThrowsAsync<MmException>(() => service.PlayAudioFromBase64(Audio));
        Assert.Contains("waveOutPrepareHeader", error.Message, StringComparison.Ordinal);
        service.ClearPlayer();
        Assert.Equal(1, first.Releases);

        if (cleanupFails)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.PlayAudioFromBase64(Audio));
            Assert.Single(outputs);
        }
        else
        {
            await service.PlayAudioFromBase64(Audio);
            Assert.Equal(PlaybackState.Playing, next.PlaybackState);
        }
    }

    private sealed class Output : IWavePlayer, IWavePosition
    {
        public bool FailReset { get; init; }
        public bool FailPrepare { get; init; }
        public Action? OnRelease { get; init; }
        public int Releases { get; private set; }
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;
        public PlaybackState PlaybackState { get; private set; }
        public WaveFormat OutputWaveFormat { get; private set; } = new();
        public float Volume { get; set; }

        public void Init(IWaveProvider waveProvider)
        {
            if (FailPrepare)
                throw new MmException(MmResult.MemoryAllocationError, "waveOutPrepareHeader");

            OutputWaveFormat = waveProvider.WaveFormat;
        }

        public void Play() => PlaybackState = PlaybackState.Playing;
        public void Pause() => PlaybackState = PlaybackState.Paused;
        public long GetPosition() => 0;

        public void Stop()
        {
            PlaybackState = PlaybackState.Stopped;
            if (FailReset)
                throw new MmException(MmResult.InvalidHandle, "waveOutReset");

            PlaybackStopped?.Invoke(this, new StoppedEventArgs());
        }

        public void Dispose()
        {
            Releases++;
            OnRelease?.Invoke();
        }
    }
}
