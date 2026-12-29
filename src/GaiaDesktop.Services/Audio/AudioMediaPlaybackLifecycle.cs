using GaiaDesktop.Shared.Services.Audio;

namespace GaiaDesktop.Services.Audio;

public interface IAudioMediaPlaybackResources : IDisposable
{
    void Start();
}

/// <summary>Owns preparation and native playback before asynchronous copying starts.</summary>
public sealed class AudioMediaPlaybackLifecycle : IDisposable
{
    private readonly System.Threading.Lock sync = new();
    private AudioMediaPlaybackAttempt? current;
    private long generation;
    private bool disposed;

    public AudioMediaPlaybackAttempt Begin(AudioReplayContext? context, Action<AudioPlaybackReceipt>? observer, CancellationToken cancellationToken)
    {
        AudioMediaPlaybackAttempt? previous;
        AudioMediaPlaybackAttempt attempt;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            previous = current;
            attempt = new(++generation, context, observer, cancellationToken);
            current = attempt;
        }

        Finish(previous, null, cancelled: true);
        attempt.RegisterCancellation(() => Cancel(attempt));

        return attempt;
    }

    public bool TryStart(AudioMediaPlaybackAttempt attempt, IAudioMediaPlaybackResources resources)
    {
        Exception? error = null;
        lock (sync)
        {
            if (!ReferenceEquals(current, attempt) || attempt.Token.IsCancellationRequested || disposed)
                return false;

            attempt.Resources = resources;

            try
            {
                // Stop cannot dispose resources between adoption and native Start.
                resources.Start();
            }
            catch (Exception exception)
            {
                error = exception;
            }
        }

        if (error == null)
            return true;

        Complete(attempt, resources, error);

        return false;
    }

    public void Complete(AudioMediaPlaybackAttempt attempt, IAudioMediaPlaybackResources resources, Exception? error = null)
    {
        lock (sync)
        {
            if (!ReferenceEquals(current, attempt) || !ReferenceEquals(attempt.Resources, resources))
                return;

            current = null;
        }

        Finish(attempt, error, cancelled: false);
    }

    public void FailPreparation(AudioMediaPlaybackAttempt attempt, Exception error)
    {
        lock (sync)
        {
            if (!ReferenceEquals(current, attempt))
                return;

            current = null;
        }

        Finish(attempt, error, cancelled: error is OperationCanceledException);
    }

    private void Cancel(AudioMediaPlaybackAttempt attempt)
    {
        lock (sync)
        {
            if (!ReferenceEquals(current, attempt))
                return;

            current = null;
        }

        Finish(attempt, null, cancelled: true);
    }

    public void Stop()
    {
        AudioMediaPlaybackAttempt? attempt;
        lock (sync)
        {
            attempt = current;
            current = null;
        }

        Finish(attempt, null, cancelled: true);
    }

    public void Dispose()
    {
        AudioMediaPlaybackAttempt? attempt;
        lock (sync)
        {
            if (disposed)
                return;

            disposed = true;
            attempt = current;
            current = null;
        }

        Finish(attempt, null, cancelled: true);
    }

    private static void Finish(AudioMediaPlaybackAttempt? attempt, Exception? error, bool cancelled)
    {
        if (attempt == null || !attempt.TryFinish(error, cancelled))
            return;

        attempt.Observe((cancelled, error) switch
        {
            (true, _) => "cancelled",
            (_, not null) => "media_failed",
            _ => "actual_media_ended"
        });

        try
        {
            attempt.Resources?.Dispose();
        }
        catch
        { /* Cleanup cannot leave callers waiting for a terminal result. */
        }
    }
}

public sealed class AudioMediaPlaybackAttempt : IDisposable
{
    private readonly CancellationTokenSource cancellation;
    private CancellationTokenRegistration registration;
    private readonly AudioPlaybackReceiptObservation receipt;
    private int finished;

    public CancellationToken Token => cancellation.Token;

    public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal IAudioMediaPlaybackResources? Resources { get; set; }

    internal AudioMediaPlaybackAttempt(
        long generation,
        AudioReplayContext? context,
        Action<AudioPlaybackReceipt>? observer,
        CancellationToken cancellationToken)
    {
        cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        receipt = new(context, generation, this, observer);
    }

    internal void RegisterCancellation(Action cancelled) => registration = Token.Register(cancelled);

    internal bool TryFinish(Exception? error, bool cancelled)
    {
        if (Interlocked.Exchange(ref finished, 1) != 0)
            return false;

        if (cancelled)
            Completion.TrySetCanceled();
        else if (error != null)
            Completion.TrySetException(error);
        else
            Completion.TrySetResult(true);

        if (cancelled)
        {
            try
            {
                cancellation.Cancel();
            }
            catch
            { /* Caller is already settled; preparation cancellation is best effort. */
            }
        }

        return true;
    }

    internal void Observe(string outcome) => receipt.Report(this, outcome);

    public void Dispose()
    {
        registration.Dispose();
        cancellation.Dispose();
    }
}
