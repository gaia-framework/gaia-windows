using GaiaDesktop.Services.Dispatching;

namespace GaiaDesktop.Tests;

public sealed class QueuedDispatcherServiceTests
{
    [Fact]
    public async Task CompletionWaitsForThePostedAction()
    {
        Action? posted = null;
        var ran = false;
        var service = new QueuedDispatcherService(action =>
        {
            posted = action;

            return true;
        });
        var completion = service.RunOnUIThreadAsync(() => ran = true);

        Assert.False(completion.IsCompleted);
        Assert.False(ran);
        posted!();
        await completion;

        Assert.True(ran);
    }

    [Fact]
    public async Task BackgroundContinuationCannotOccupyTheUiCallback()
    {
        Action? posted = null;
        using var release = new ManualResetEventSlim();
        using var callbackReturned = new ManualResetEventSlim();
        using var continuationStarted = new ManualResetEventSlim();
        var service = new QueuedDispatcherService(action =>
        {
            posted = action;

            return true;
        });
        var completion = service.RunOnUIThreadAsync(() =>
        {
        });
        var continuation = completion.ContinueWith(_ =>
        {
            continuationStarted.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        var uiThread = new Thread(() =>
        {
            posted!();
            callbackReturned.Set();
        })
        {
            IsBackground = true
        };
        uiThread.Start();

        try
        {
            Assert.True(continuationStarted.Wait(TimeSpan.FromSeconds(2)));
            Assert.True(callbackReturned.Wait(TimeSpan.FromSeconds(1)), "Background work ran inline inside the UI callback.");
        }
        finally
        {
            release.Set();
            uiThread.Join(TimeSpan.FromSeconds(2));
        }

        await continuation;
    }

    [Fact]
    public async Task ActionFailureReachesTheAwaitingCaller()
    {
        Action? posted = null;
        var expected = new InvalidOperationException("action failed");
        var service = new QueuedDispatcherService(action =>
        {
            posted = action;

            return true;
        });
        var completion = service.RunOnUIThreadAsync(() => throw expected);
        posted!();

        Assert.Same(expected, await Assert.ThrowsAsync<InvalidOperationException>(() => completion));
    }

    [Fact]
    public async Task QueueRejectionDoesNotRunTheActionOrLeaveAnAwaiterPending()
    {
        var ran = false;
        var service = new QueuedDispatcherService(_ => false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunOnUIThreadAsync(() => ran = true));

        Assert.False(ran);
    }
}
