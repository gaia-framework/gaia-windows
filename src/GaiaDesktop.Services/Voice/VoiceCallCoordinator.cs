using GaiaDesktop.Shared.Services.Voice;

namespace GaiaDesktop.Services.Voice;

public sealed class VoiceCallCoordinator(InsightVoiceOffer? insightOffer = null) : IVoiceCallCoordinator, IDisposable
{
    private readonly SemaphoreSlim transfer = new(1, 1);

    public void StartInsightOffer(string conversationId, string sessionId, Shared.Services.Audio.IAudioSessionService audio, CancellationToken token)
    {
        if (IsActive)
            insightOffer?.Begin(conversationId, sessionId, audio, token);
    }

    public void StartInsightOffer(string conversationId, string sessionId, Shared.Services.Audio.IAudioSessionService audio,
        Action<InsightBriefingRequest?> display, CancellationToken token)
    {
        if (IsActive)
            insightOffer?.Begin(conversationId, sessionId, audio, token, display);
    }

    public void CancelInsightOffer() => insightOffer?.Stop();

    private readonly object gate = new();
    private object? replayOwner;
    private Action? stopReplay;
    private object? owner;
    private Func<Task>? stop;

    public bool IsActive
    {
        get
        {
            lock (gate)
                return owner != null;
        }
    }

    public async Task AcquireAsync(object nextOwner, Func<Task> stopNext, CancellationToken cancellationToken)
    {
        await transfer.WaitAsync(cancellationToken);

        try
        {
            Func<Task>? stopPrevious;
            Action? endReplay;
            lock (gate)
            {
                if (ReferenceEquals(owner, nextOwner))
                    return;

                CancelInsightOffer();
                stopPrevious = stop;
                owner = nextOwner;
                stop = stopNext;
                endReplay = stopReplay;
                stopReplay = null;
                replayOwner = null;
            }

            try
            {
                endReplay?.Invoke();

                // The callback stops capture synchronously before draining its transport.
                if (stopPrevious != null)
                    await stopPrevious().WaitAsync(TimeSpan.FromSeconds(6), cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();
            }
            catch
            {
                Release(nextOwner);
                throw;
            }
        }
        finally
        {
            transfer.Release();
        }
    }

    public bool TryAcquireReplay(object nextOwner, Action stopNext)
    {
        Action? stopPrevious;
        lock (gate)
        {
            if (owner != null)
                return false;

            stopPrevious = stopReplay;
            replayOwner = nextOwner;
            stopReplay = stopNext;
        }

        stopPrevious?.Invoke();

        return true;
    }

    public void ReleaseReplay(object currentOwner)
    {
        lock (gate)
        {
            if (!ReferenceEquals(replayOwner, currentOwner))
                return;

            replayOwner = null;
            stopReplay = null;
        }
    }

    public void Release(object currentOwner)
    {
        lock (gate)
        {
            if (!ReferenceEquals(owner, currentOwner))
                return;

            CancelInsightOffer();
            owner = null;
            stop = null;
        }
    }

    private event Action<string, string>? ClipUpdated;

    public void NotifyClipUpdated(string sessionId, string entryId) => ClipUpdated?.Invoke(sessionId, entryId);

    public async Task WaitForClipUpdateAsync(string sessionId, string entryId, CancellationToken cancellationToken)
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Updated(string session, string entry)
        {
            if (session == sessionId && entry == entryId)
                changed.TrySetResult();
        }

        ClipUpdated += Updated;

        try
        {
            await changed.Task.WaitAsync(TimeSpan.FromMilliseconds(750), cancellationToken);
        }
        catch (TimeoutException)
        {
            // Clip updates are optional. Resume polling after the bounded wait.
        }
        finally
        {
            ClipUpdated -= Updated;
        }
    }

    public void Dispose()
    {
        CancelInsightOffer();
        transfer.Dispose();
    }
}
