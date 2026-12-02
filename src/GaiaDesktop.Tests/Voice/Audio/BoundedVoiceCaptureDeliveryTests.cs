using GaiaDesktop.Services.Audio;
using GaiaDesktop.Shared.Services.Audio;
using System.Collections.Concurrent;
using System.Threading.Channels;

namespace GaiaDesktop.Tests;

public sealed class BoundedVoiceCaptureDeliveryTests
{
    [Fact]
    public async Task BlockedCreationContextStarvesOriginalConsumerButNotOwnedWorker()
    {
        var context = new BlockedContext();
        var previous = SynchronizationContext.Current;
        var original = Channel.CreateBounded<byte[]>(4);
        var oldDelivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task oldConsumer;
        BoundedVoiceCaptureDelivery worker;
        async Task OldConsumer()
        {
            await foreach (var pcm in original.Reader.ReadAllAsync())
                oldDelivered.TrySetResult();
        }

        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            oldConsumer = OldConsumer();
            worker = new(_ => true, _ =>
            {
                Assert.NotSame(context, SynchronizationContext.Current);
                delivered.TrySetResult();
            }, (_, error) => delivered.TrySetException(error), new Clock());
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        using (worker)
        {
            Assert.True(original.Writer.TryWrite(new byte[1920]));
            await context.Posted.Task.WaitAsync(TimeSpan.FromSeconds(3));

            Assert.False(oldDelivered.Task.IsCompleted);
            Assert.True(worker.TryEnqueue(new byte[1920], 1, 0));
            await delivered.Task.WaitAsync(TimeSpan.FromSeconds(3));

            // The iterator has reserved its first frame, but its owning delivery continuation is still blocked.
            for (var i = 0; i < 4; i++)
                Assert.True(original.Writer.TryWrite(new byte[1920]));

            Assert.False(original.Writer.TryWrite(new byte[1920])); // Original four-slot delivery is starved by the UI context.
            original.Writer.TryComplete();
            context.Drain();
            await oldConsumer.WaitAsync(TimeSpan.FromSeconds(3));
        }

        await worker.Completion.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task FourSlotsRemainBoundedWithOneBlockedSubscriber()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        using var worker = new BoundedVoiceCaptureDelivery(_ => true, _ =>
        {
            if (Interlocked.Increment(ref count) == 1)
            {
                entered.TrySetResult();

                Assert.True(release.Wait(TimeSpan.FromSeconds(3)));
            }

            if (Volatile.Read(ref count) == 5)
                all.TrySetResult();
        }, (_, error) => all.TrySetException(error), new Clock());

        try
        {
            Assert.True(worker.TryEnqueue(new byte[1920], 1, 0));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));

            for (var i = 0; i < 4; i++)
                Assert.True(worker.TryEnqueue(new byte[1920], 1, 0));

            Assert.Equal(4, worker.QueueDepth);
            Assert.False(worker.TryEnqueue(new byte[1920], 1, 0));
        }
        finally
        {
            release.Set();
        }

        await all.Task.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Theory]
    [InlineData(160, false)]
    [InlineData(161, true)]
    public async Task ExactFreshnessGuardIsRetained(int age, bool stale)
    {
        using var release = new ManualResetEventSlim();
        var clock = new Clock();
        var count = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var worker = new BoundedVoiceCaptureDelivery(_ => true, _ =>
        {
            if (Interlocked.Increment(ref count) == 1)
            {
                entered.TrySetResult();

                Assert.True(release.Wait(TimeSpan.FromSeconds(3)));
            }
            else
                result.TrySetResult(null);
        }, (_, error) => result.TrySetResult(error), clock);

        try
        {
            Assert.True(worker.TryEnqueue(new byte[1920], 1, 0));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));

            Assert.True(worker.TryEnqueue(new byte[1920], 1, 0));
            clock.Now = age;
        }
        finally
        {
            release.Set();
        }

        var error = await result.Task.WaitAsync(TimeSpan.FromSeconds(3));

        if (stale)
        {
            var failure = Assert.IsType<VoiceCaptureDeliveryException>(error);

            Assert.Equal("capture_stale_audio", failure.Reason);
            Assert.Equal(age, failure.AgeMilliseconds);
        }
        else
            Assert.Null(error);
    }

    [Fact]
    public async Task StaleFailureSeparatesDeliveryWaitFromCurrentFrameValidationWithoutDeliveringStalePcm()
    {
        using var release = new ManualResetEventSlim();
        var clock = new Clock();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivered = 0;
        using var worker = new BoundedVoiceCaptureDelivery(frame =>
        {
            if (frame.Generation == 2)
                clock.Now = 175;

            return true;
        }, _ =>
        {
            Interlocked.Increment(ref delivered);
            entered.TrySetResult();

            Assert.True(release.Wait(TimeSpan.FromSeconds(3)));
        }, (_, error) => observed.TrySetResult(error), clock);

        try
        {
            Assert.True(worker.TryEnqueue(new byte[1920], 1, 0));
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));

            Assert.True(worker.TryEnqueue(new byte[1920], 2, 0));
            clock.Now = 120;
        }
        finally
        {
            release.Set();
        }

        var failure = Assert.IsType<VoiceCaptureDeliveryException>(await observed.Task.WaitAsync(TimeSpan.FromSeconds(3)));

        Assert.Equal(175, failure.AgeMilliseconds);
        Assert.Equal(120, failure.DeliveryWaitMilliseconds);
        Assert.Equal(55, failure.CurrentFrameCheckMilliseconds);
        Assert.Equal(1, Volatile.Read(ref delivered));
    }

    [Fact]
    public async Task InvalidatedGenerationIsIgnoredBeforeFreshnessFailure()
    {
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var worker = new BoundedVoiceCaptureDelivery(frame => frame.Generation == 2, _ => delivered.TrySetResult(), (_, error) => delivered.TrySetException(error), new Clock());

        Assert.True(worker.TryEnqueue(new byte[1920], 1, 0));
        Assert.True(worker.TryEnqueue(new byte[1920], 2, 0));
        await delivered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        worker.Dispose();
        await worker.Completion.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(worker.TryEnqueue(new byte[1920], 2, 0));
    }

    [Fact]
    public async Task UnexpectedPredicateFailureReachesFailureOwnerWithoutFaultingUnobservedWorker()
    {
        var failure = new InvalidOperationException("predicate failed");
        var observed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var worker = new BoundedVoiceCaptureDelivery(_ => throw failure, _ => throw new InvalidOperationException("must not deliver"), (_, error) => observed.TrySetResult(error));

        Assert.True(worker.TryEnqueue(new byte[1920], 1, 0));
        Assert.Same(failure, await observed.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        await worker.Completion.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task ThrowingFailureObserverIsInvokedOnlyOnceAndWorkerCompletes()
    {
        var calls = 0;
        using var worker = new BoundedVoiceCaptureDelivery(_ => throw new InvalidOperationException("current failed"), _ =>
        {
        }, (_, _) =>
        {
            Interlocked.Increment(ref calls);
            throw new IOException("observer failed");
        });

        Assert.True(worker.TryEnqueue(new byte[1920], 1, 0));
        await worker.Completion.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(1, calls);
    }

    private sealed class Clock : TimeProvider
    {
        public long Now;

        public override long TimestampFrequency => 1000;

        public override long GetTimestamp() => Interlocked.Read(ref Now);
    }

    private sealed class BlockedContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback, object?)> pending = new();

        public TaskCompletionSource Posted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void Post(SendOrPostCallback callback, object? state)
        {
            pending.Enqueue((callback, state));
            Posted.TrySetResult();
        }

        public void Drain()
        {
            while (pending.TryDequeue(out var item))
                item.Item1(item.Item2);
        }
    }
}
