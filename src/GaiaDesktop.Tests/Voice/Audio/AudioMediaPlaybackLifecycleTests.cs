using GaiaDesktop.Services.Audio;
using GaiaDesktop.Shared.Services.Audio;

namespace GaiaDesktop.Tests;

public sealed class AudioMediaPlaybackLifecycleTests
{
    private static AudioReplayContext Context() => new(Guid.NewGuid().ToString("D"), "session", "entry", 2, "media", new string('a', 64), 128, "partial");

    [Fact]
    public async Task StopDuringPreparationPreventsLaterNativeStart()
    {
        using var lifecycle = new AudioMediaPlaybackLifecycle();
        using var attempt = lifecycle.Begin(Context(), null, CancellationToken.None);
        lifecycle.Stop();

        using var resources = new Resources();

        Assert.True(attempt.Token.IsCancellationRequested);
        Assert.False(lifecycle.TryStart(attempt, resources));
        Assert.Equal(0, resources.Starts);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => attempt.Completion.Task);
    }

    [Fact]
    public async Task OverlappingPreparationCannotOverwriteTheNewerAttempt()
    {
        using var lifecycle = new AudioMediaPlaybackLifecycle();
        using var old = lifecycle.Begin(Context(), null, CancellationToken.None);
        using var current = lifecycle.Begin(Context(), null, CancellationToken.None);
        using var oldResources = new Resources();
        using var currentResources = new Resources();

        Assert.False(lifecycle.TryStart(old, oldResources));
        Assert.True(lifecycle.TryStart(current, currentResources));
        lifecycle.Complete(old, oldResources);

        Assert.False(current.Completion.Task.IsCompleted);
        lifecycle.Complete(current, currentResources);

        Assert.True(await current.Completion.Task);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old.Completion.Task);
    }

    [Fact]
    public async Task ReplacementDisposesAdoptedPlaybackAndRejectsLateCallback()
    {
        using var lifecycle = new AudioMediaPlaybackLifecycle();
        var receipts = new List<AudioPlaybackReceipt>();
        using var old = lifecycle.Begin(Context(), receipts.Add, CancellationToken.None);
        using var oldResources = new Resources();

        Assert.True(lifecycle.TryStart(old, oldResources));

        using var current = lifecycle.Begin(Context(), receipts.Add, CancellationToken.None);
        using var resources = new Resources();

        Assert.Equal(1, oldResources.Disposals);
        Assert.True(lifecycle.TryStart(current, resources));
        lifecycle.Complete(old, oldResources);

        Assert.Single(receipts);
        Assert.Equal("cancelled", receipts[0].Outcome);
        Assert.False(current.Completion.Task.IsCompleted);
        lifecycle.Complete(current, resources);

        Assert.True(await current.Completion.Task);
        Assert.Equal("actual_media_ended", receipts[1].Outcome);
    }

    [Fact]
    public async Task DisposeBetweenAllocationAndAdoptionRejectsStartAndFutureAttempts()
    {
        var lifecycle = new AudioMediaPlaybackLifecycle();
        using var attempt = lifecycle.Begin(Context(), null, CancellationToken.None);
        using var resources = new Resources();
        lifecycle.Dispose();

        Assert.False(lifecycle.TryStart(attempt, resources));
        Assert.Equal(0, resources.Starts);
        Assert.Throws<ObjectDisposedException>(() => lifecycle.Begin(null, null, CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => attempt.Completion.Task);
        resources.Dispose();

        Assert.Equal(1, resources.Disposals);
    }

    [Fact]
    public async Task StopCannotDisposeAdoptedResourcesBeforeNativeStartReturns()
    {
        using var lifecycle = new AudioMediaPlaybackLifecycle();
        using var attempt = lifecycle.Begin(Context(), null, CancellationToken.None);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var resources = new Resources
        {
            OnStart = () =>
            {
                entered.Set();

                Assert.True(release.Wait(TimeSpan.FromSeconds(3)));
            }
        };
        var starting = Task.Run(() => lifecycle.TryStart(attempt, resources));

        Assert.True(entered.Wait(TimeSpan.FromSeconds(3)));

        var stopping = Task.Run(lifecycle.Stop);

        Assert.Equal(0, resources.Disposals);
        release.Set();
        await Task.WhenAll(starting, stopping).WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(1, resources.Starts);
        Assert.Equal(1, resources.Disposals);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => attempt.Completion.Task);
    }

    [Fact]
    public async Task CompletionSettlesBeforeThrowingCleanupAndDiagnostics()
    {
        using var lifecycle = new AudioMediaPlaybackLifecycle();
        using var attempt = lifecycle.Begin(Context(), _ => throw new InvalidOperationException("logger"), CancellationToken.None);
        using var resources = new Resources
        {
            OnDispose = () =>
            {
                Assert.True(attempt.Completion.Task.IsCompletedSuccessfully);
                throw new InvalidOperationException("cleanup");
            }
        };

        Assert.True(lifecycle.TryStart(attempt, resources));
        lifecycle.Complete(attempt, resources);

        Assert.True(await attempt.Completion.Task);
        Assert.Equal(1, resources.Disposals);
    }

    [Fact]
    public async Task StartFailureAndPreparationCancellationCannotClaimMediaEnded()
    {
        using var lifecycle = new AudioMediaPlaybackLifecycle();
        var receipts = new List<AudioPlaybackReceipt>();
        using var attempt = lifecycle.Begin(Context(), receipts.Add, CancellationToken.None);
        using var resources = new Resources
        {
            OnStart = () => throw new InvalidOperationException("start")
        };

        Assert.False(lifecycle.TryStart(attempt, resources));
        await Assert.ThrowsAsync<InvalidOperationException>(() => attempt.Completion.Task);

        Assert.Equal("media_failed", Assert.Single(receipts).Outcome);

        using var cancelled = new CancellationTokenSource();
        using var preparation = lifecycle.Begin(Context(), receipts.Add, cancelled.Token);
        cancelled.Cancel();
        lifecycle.FailPreparation(preparation, new OperationCanceledException());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => preparation.Completion.Task);

        Assert.Equal("cancelled", receipts[1].Outcome);
    }

    private sealed class Resources : IAudioMediaPlaybackResources
    {
        private int disposed;

        public int Starts { get; private set; }

        public int Disposals { get; private set; }

        public Action? OnStart { get; init; }

        public Action? OnDispose { get; init; }

        public void Start()
        {
            Assert.Equal(0, disposed);
            Starts++;
            OnStart?.Invoke();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;

            Disposals++;
            OnDispose?.Invoke();
        }
    }
}
