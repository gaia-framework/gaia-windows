using GaiaDesktop.Services.Audio;
using Xunit;

namespace GaiaDesktop.Tests;

public sealed class ScheduledAudioWaveProviderTests
{
    [Fact]
    public void RegistrationAndReleaseBelongToTheSameRenderThreadAndKeepPcm()
    {
        var source = new TrackedPcmWaveProvider();
        source.Enqueue([1, 2, 3, 4]);

        var registered = 0;
        var released = 0;
        var owner = 0;
        var scheduled = new ScheduledAudioWaveProvider(source, () =>
        {
            registered++;
            owner = Environment.CurrentManagedThreadId;

            return () =>
            {
                Assert.Equal(owner, Environment.CurrentManagedThreadId);
                released++;
            };
        });
        var buffer = new byte[2];

        Assert.Equal(2, scheduled.Read(buffer, 0, 2));
        Assert.Equal(new byte[] { 1, 2 }, buffer);
        scheduled.Read(buffer, 0, 2);

        Assert.Equal(new byte[] { 3, 4 }, buffer);
        Assert.Equal(1, registered);
        Assert.Equal(source.WaveFormat, scheduled.WaveFormat);
        scheduled.RenderStopped();
        scheduled.RenderStopped();

        Assert.Equal(1, released);
    }

    [Fact]
    public void MissingSchedulerKeepsOriginalBoundedPlayback()
    {
        var source = new TrackedPcmWaveProvider(2);
        source.Enqueue([1, 2]);

        var scheduled = new ScheduledAudioWaveProvider(source, () => null);

        Assert.ThrowsAny<InvalidOperationException>(() => source.Enqueue([3, 4]));

        var buffer = new byte[4];
        scheduled.Read(buffer, 0, 4);

        Assert.Equal(new byte[] { 1, 2, 0, 0 }, buffer);
        scheduled.RenderStopped();
    }

    [Fact]
    public async Task WrongThreadCannotReleaseTheOwnersRegistration()
    {
        var released = 0;
        var scheduled = new ScheduledAudioWaveProvider(new TrackedPcmWaveProvider(), () => () => released++);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new ManualResetEventSlim();
        var render = new Thread(() =>
        {
            scheduled.Read(new byte[2], 0, 2);
            completed.SetResult();
            stop.Wait();
            scheduled.RenderStopped();
        });
        render.Start();

        try
        {
            await completed.Task;

            Assert.Throws<InvalidOperationException>(scheduled.RenderStopped);
            Assert.Equal(0, released);
        }
        finally
        {
            stop.Set();
            render.Join();
        }

        Assert.Equal(1, released);
    }
}
