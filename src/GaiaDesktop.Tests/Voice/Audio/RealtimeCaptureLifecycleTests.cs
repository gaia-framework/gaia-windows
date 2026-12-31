using GaiaDesktop.Services.Audio;
using GaiaDesktop.Shared.Services.Audio;
using NAudio;
using NAudio.Wave;

namespace GaiaDesktop.Tests;

public sealed class RealtimeCaptureLifecycleTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReconnectWaitsForTheOldWorkerAndIgnoresItsDelayedCallbacks(bool failed)
    {
        var old = new Input { CloseResult = failed ? MmResult.InvalidHandle : MmResult.NoError };
        var current = new Input();
        var inputs = new Queue<Input>([old, current]);
        using IAudioSessionService service = new AudioSessionService { CreateInput = inputs.Dequeue };
        var frames = new List<byte[]>();
        var failures = new List<Exception>();
        service.AudioChunkCaptured += frames.Add;
        await service.StartRecordingAsync(failures.Add);
        var staleFrame = old.CaptureFrame();
        var stopped = old.CaptureStop(failed);

        service.StopRecording();
        service.ConfigureContinuousVoice(false);
        var restart = service.StartRecordingAsync(failures.Add);
        Assert.False(restart.IsCompleted);
        Assert.Equal(0, old.Releases);
        Assert.Equal(0, current.Starts);
        staleFrame();
        stopped();
        await restart;

        stopped();
        staleFrame();
        Assert.Empty(failures);
        Assert.Empty(frames);
        Assert.Equal(1, old.Releases);
        Assert.Equal(1, current.Starts);
        Assert.Equal(0, current.Releases);

        var send = current.CaptureFrame();
        service.SetMicrophoneMuted(true);
        send();
        service.SetMicrophoneMuted(false);
        send();
        Assert.Equal(2, frames.Count);
        Assert.Equal(new byte[] { 0, 0 }, frames[0]);
        Assert.Equal(new byte[] { 1, 2 }, frames[1]);
        current.Finish(true);
        Assert.Single(failures);
        Assert.Equal(1, current.Releases);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task StopIsRetriedIfTheWorkerStartsLateOrTheFirstStopFails(bool failStop, bool dispose)
    {
        var input = new Input { FailStop = failStop };
        using var service = new AudioSessionService { CreateInput = () => input };
        await service.StartRecordingAsync();
        var stopped = input.CaptureStop(false);

        if (dispose)
            service.Dispose();
        else
            service.StopRecording();

        await input.Retried.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, input.Releases);
        stopped();
        Assert.Equal(1, input.Releases);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheLatestStartCanTimeOutOrOpenTheInput(bool superseded)
    {
        var old = new Input();
        var current = new Input();
        var inputs = new Queue<Input>([old, current]);
        using var service = new AudioSessionService { CreateInput = inputs.Dequeue };
        await service.StartRecordingAsync();
        var stopped = old.CaptureStop(false);
        service.StopRecording();
        var restart = service.StartRecordingAsync();

        if (superseded)
        {
            service.StopRecording();
            await restart;
        }
        else
        {
            await Assert.ThrowsAsync<TimeoutException>(() => restart);
        }

        stopped();
        Assert.Equal(0, current.Starts);
        await service.StartRecordingAsync();
        Assert.Equal(1, current.Starts);
        current.Finish(false);
    }

    [Theory]
    [InlineData("restart")]
    [InlineData("stop")]
    [InlineData("dispose")]
    public async Task ARecoveredDeviceCanStillStopAfterTheLastAutomaticRetry(string action)
    {
        // Six automatic attempts leave the worker pending. Only the next explicit request can release it.
        var old = new Input { FinishOnAttempt = 7 };
        var current = new Input();
        var inputs = new Queue<Input>([old, current]);
        using var service = new AudioSessionService { CreateInput = inputs.Dequeue };
        await service.StartRecordingAsync();
        service.StopRecording();

        await old.RetriesExhausted.Task.WaitAsync(TimeSpan.FromSeconds(12));
        Assert.Equal(0, old.Releases);
        if (action == "dispose")
            service.Dispose();
        else if (action == "stop")
            service.StopRecording();
        else
            await service.StartRecordingAsync();

        Assert.Equal(1, old.Releases);
        Assert.Equal(action == "restart" ? 1 : 0, current.Starts);
        current.Finish(false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedStartPreservesTheDeviceErrorAndRetriesOnlyAfterSuccessfulCleanup(bool cleanupFails)
    {
        var failed = new Input
        {
            StartResult = MmResult.MemoryAllocationError,
            OnRelease = cleanupFails ? () => throw new InvalidOperationException("Recording buffer not prepared.") : null
        };
        var next = new Input();
        var inputs = new Queue<Input>([failed, next]);
        using var service = new AudioSessionService { CreateInput = inputs.Dequeue };
        var frames = new List<byte[]>();
        service.AudioChunkCaptured += frames.Add;

        var error = await Assert.ThrowsAsync<MmException>(() => service.StartRecordingAsync());
        Assert.Contains("waveInPrepareHeader", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, failed.Releases);
        failed.CaptureFrame()();
        Assert.Empty(frames);

        if (cleanupFails)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartRecordingAsync());
            service.StopRecording();
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartRecordingAsync());
            Assert.Single(inputs);
        }
        else
        {
            await service.StartRecordingAsync();
            Assert.Equal(1, next.Starts);
            next.Finish(false);
            Assert.Equal(1, next.Releases);
        }

        Assert.Equal(1, failed.Releases);
    }

    private sealed class Input : IWaveIn
    {
        private int stops;

        public event EventHandler<WaveInEventArgs>? DataAvailable;
        public event EventHandler<StoppedEventArgs>? RecordingStopped;

        public WaveFormat WaveFormat { get; set; } = new();
        public bool FailStop { get; init; }
        public int FinishOnAttempt { get; init; }
        public TaskCompletionSource RetriesExhausted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Action? OnRelease { get; init; }
        public MmResult StartResult { get; init; }
        public MmResult CloseResult { get; init; }
        public int Releases { get; private set; }
        public int Starts { get; private set; }
        public TaskCompletionSource Retried { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void StartRecording()
        {
            Starts++;
            MmException.Try(StartResult, "waveInPrepareHeader");
        }

        public void StopRecording()
        {
            if (++stops > 1)
                Retried.TrySetResult();
            else if (FailStop)
                throw new MmException(MmResult.InvalidHandle, "waveInStop");

            if (stops == FinishOnAttempt)
                Finish(false);
            else if (stops + 1 == FinishOnAttempt)
                RetriesExhausted.TrySetResult();
        }

        public Action CaptureStop(bool failed)
        {
            var handler = RecordingStopped;
            return () => handler?.Invoke(this, new StoppedEventArgs(failed ? new IOException() : null));
        }

        public void Finish(bool failed) => CaptureStop(failed)();

        public Action CaptureFrame()
        {
            var handler = DataAvailable;
            return () => handler?.Invoke(this, new WaveInEventArgs([1, 2], 2));
        }

        public void Dispose()
        {
            Releases++;
            OnRelease?.Invoke();
            MmException.Try(CloseResult, "waveInClose");
        }
    }
}
