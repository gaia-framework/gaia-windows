using GaiaDesktop.Shared.Services.Common;

namespace GaiaDesktop.Shared.ViewModels.Voice;
/// <summary>Bounds pending UI updates without blocking the audio receive loop on rendering.</summary>
internal sealed class VoicePresentationQueue(IDispatcherService dispatcher, int capacity = 64)
{
    private int pending;

    public void Post(Action action, Action<Exception> failed, CancellationToken token)
    {
        if (token.IsCancellationRequested)
            return;

        if (Interlocked.Increment(ref pending) > capacity)
        {
            Interlocked.Decrement(ref pending);
            throw new InvalidOperationException("Voice presentation updates exceeded their bounded queue.");
        }

        var released = 0;
        void Release()
        {
            if (Interlocked.Exchange(ref released, 1) == 0)
                Interlocked.Decrement(ref pending);
        }

        Task completion;

        try
        {
            completion = dispatcher.RunOnUIThreadAsync(() =>
            {
                try
                {
                    if (!token.IsCancellationRequested)
                        action();
                }
                finally
                {
                    Release();
                }
            });
        }
        catch
        {
            Release();
            throw;
        }

        _ = ObserveAsync(completion, failed, Release, token);
    }

    private static async Task ObserveAsync(
        Task completion,
        Action<Exception> failed,
        Action release,
        CancellationToken token)
    {
        try
        {
            await completion.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            if (!token.IsCancellationRequested)
                failed(exception);
        }
        finally
        {
            release();
        }
    }
}
