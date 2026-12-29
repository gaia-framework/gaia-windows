using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;
using Gaia.Sdk.Contracts.Services.Voice;
using System.Threading.Channels;

namespace GaiaDesktop.Services.Audio;

public readonly record struct VoiceCaptureFrame(
    byte[] Pcm,
    long Generation,
    long MuteGeneration,
    long Captured);
/// <summary>One owned worker delivers communications PCM independently of the creating UI context.</summary>
public sealed class BoundedVoiceCaptureDelivery : IDisposable
{
    public const int Capacity = 4;
    public const double FreshnessLimitMilliseconds = 160;
    private readonly Channel<VoiceCaptureFrame> frames = Channel.CreateBounded<VoiceCaptureFrame>(new BoundedChannelOptions(Capacity) { SingleReader = true });
    private readonly CancellationTokenSource lifetime = new();
    private readonly Func<VoiceCaptureFrame, bool> current;
    private readonly Action<VoiceCaptureFrame> deliver;
    private readonly Action<VoiceCaptureFrame, Exception> failed;
    private readonly TimeProvider clock;
    private readonly VoiceFailureDiagnostics diagnostics;
    private int disposed;

    public Task Completion { get; }

    public int QueueDepth => frames.Reader.Count;

    public BoundedVoiceCaptureDelivery(
        Func<VoiceCaptureFrame, bool> current,
        Action<VoiceCaptureFrame> deliver,
        Action<VoiceCaptureFrame, Exception> failed,
        TimeProvider? clock = null,
        ILoggerService? logger = null)
    {
        this.current = current;
        this.deliver = deliver;
        this.failed = failed;
        this.clock = clock ?? TimeProvider.System;
        diagnostics = new(logger);
        Completion = Task.Run(ConsumeAsync); // Exactly one worker per capture service, never one task per PCM frame.
    }

    public bool TryEnqueue(byte[] pcm, long generation, long muteGeneration) => Volatile.Read(ref disposed) == 0 && frames.Writer.TryWrite(new(pcm, generation, muteGeneration, clock.GetTimestamp()));

    private async Task ConsumeAsync()
    {
        VoiceCaptureFrame? active = null;

        try
        {
            await foreach (var frame in frames.Reader.ReadAllAsync(lifetime.Token).ConfigureAwait(false))
            {
                active = frame;

                var checkStarted = clock.GetTimestamp();

                if (!current(frame))
                    continue;

                var checkFinished = clock.GetTimestamp();
                var age = clock.GetElapsedTime(frame.Captured).TotalMilliseconds;

                if (age > FreshnessLimitMilliseconds)
                {
                    // These phases separate waiting for delivery from capture-fence validation.
                    // Delivery waiting alone cannot distinguish GC pauses from worker scheduling.
                    var deliveryWait = clock.GetElapsedTime(frame.Captured, checkStarted).TotalMilliseconds;
                    var currentFrameCheck = clock.GetElapsedTime(checkStarted, checkFinished).TotalMilliseconds;

                    if (!NotifyFailure(frame, new VoiceCaptureDeliveryException("capture_stale_audio", QueueDepth, age, deliveryWait, currentFrameCheck)))
                        return;

                    continue;
                }

                try
                {
                    deliver(frame);
                }
                catch (Exception error)
                {
                    NotifyFailure(frame, error);

                    return;
                }
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // Stopping capture ends the queue consumer.
        }
        catch (Exception error)
        {
            diagnostics.Report(VoiceFailureComponent.Capture, error);

            if (active is { } frame)
                NotifyFailure(frame, error);
        }
    }

    private bool NotifyFailure(VoiceCaptureFrame frame, Exception error)
    {
        try
        {
            failed(frame, error);

            return true;
        }
        catch (Exception observer)
        {
            diagnostics.Report(VoiceFailureComponent.Cleanup, observer);

            return false;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;

        lifetime.Cancel();
        frames.Writer.TryComplete();
        _ = Completion.ContinueWith(_ => lifetime.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
