using GaiaDesktop.Services.Voice;

namespace GaiaDesktop.Tests;

public sealed class VoiceCallCoordinatorTests
{
    [Fact]
    public async Task AnotherViewWaitsForPreviousAudioTeardownAndOldReleaseCannotClearTheNewOwner()
    {
        using var coordinator = new VoiceCallCoordinator();
        var first = new object();
        var second = new object();
        var stops = 0;
        var draining = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await coordinator.AcquireAsync(first, () =>
        {
            stops++;

            return draining.Task;
        }, CancellationToken.None);

        var replacing = coordinator.AcquireAsync(second, () => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(1, stops);
        Assert.False(replacing.IsCompleted);
        coordinator.Release(first);

        Assert.True(coordinator.IsActive);
        draining.SetResult();
        await replacing;
        coordinator.Release(first);

        Assert.True(coordinator.IsActive);
        coordinator.Release(second);

        Assert.False(coordinator.IsActive);
    }

    [Fact]
    public async Task CancelledOrFailedTransferDoesNotLeaveAnActiveAdmission()
    {
        using var coordinator = new VoiceCallCoordinator();
        var first = new object();
        var second = new object();
        await coordinator.AcquireAsync(first, () => Task.FromException(new IOException("Teardown failed")), CancellationToken.None);
        await Assert.ThrowsAsync<IOException>(() => coordinator.AcquireAsync(second, () => Task.CompletedTask, CancellationToken.None));

        Assert.False(coordinator.IsActive);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => coordinator.AcquireAsync(second, () => Task.CompletedTask, cancellation.Token));

        Assert.False(coordinator.IsActive);
    }

    [Fact]
    public async Task ConcurrentTransfersAreSerializedAndEachOldCallIsStoppedOnce()
    {
        using var coordinator = new VoiceCallCoordinator();
        var first = new object();
        var second = new object();
        var third = new object();
        var draining = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStops = 0;
        await coordinator.AcquireAsync(first, () => draining.Task, CancellationToken.None);

        var replacing = coordinator.AcquireAsync(second, () =>
        {
            secondStops++;
            coordinator.Release(second);

            return Task.CompletedTask;
        }, CancellationToken.None);
        var final = coordinator.AcquireAsync(third, () => Task.CompletedTask, CancellationToken.None);

        Assert.False(final.IsCompleted);
        draining.SetResult();
        await replacing;
        await final;

        Assert.Equal(1, secondStops);
        Assert.True(coordinator.IsActive);
        coordinator.Release(third);

        Assert.False(coordinator.IsActive);
    }
}
