using Gaia.Sdk.Contracts.Services.Common;
using System.Globalization;

namespace Gaia.Sdk.Contracts.Services.Voice;

public enum VoiceFailureComponent
{
    Capture,
    CaptureSend,
    Startup,
    Receive,
    Playback,
    Presentation,
    Cleanup
}

public interface IVoiceFailureMetrics
{
    string Reason { get; }

    long? QueuedBytes => null;

    int? QueueDepth => null;

    double? AgeMilliseconds => null;

    double? DeliveryWaitMilliseconds => null;

    double? CurrentFrameCheckMilliseconds => null;
}

/// <summary>At most four typed diagnostics per call. Never formats exception messages or payloads.</summary>
public sealed class VoiceFailureDiagnostics(ILoggerService? logger)
{
    private readonly System.Threading.Lock gate = new();
    private int count;
    private long generation;

    private static string Bound(long? value, long maximum) => value is >= 0 ? Math.Min(value.Value, maximum).ToString(CultureInfo.InvariantCulture) : "unknown";

    private static string BoundMilliseconds(double? value) => value is { } elapsed && double.IsFinite(elapsed) && elapsed >= 0 ? Math.Min(elapsed, 60000).ToString("F1", CultureInfo.InvariantCulture) : "unknown";

    public void Reset()
    {
        lock (gate)
        {
            count = 0;
            generation++;
        }
    }

    public void Report(VoiceFailureComponent component, Exception error)
    {
        lock (gate)
        {
            if (count >= 4 || logger == null)
                return;

            count++;

            try
            {
                var metrics = error as IVoiceFailureMetrics;
                var reason = metrics?.Reason is "capture_queue_capacity" or "capture_stale_audio" or "queue_capacity" or "stale_audio" ? metrics.Reason : "unclassified";
                var type = new string(error.GetType().Name.Where(c => char.IsLetterOrDigit(c) || c == '_').Take(64).ToArray());
                var age = BoundMilliseconds(metrics?.AgeMilliseconds);
                // Logging failures must never interrupt microphone cleanup.
                logger.Warn($"Live native failure: component={component}; generation={generation}; exception={type}; hresult={error.HResult}; reason={reason}; queueDepth={Bound(metrics?.QueueDepth, 1000000)}; queuedBytes={Bound(metrics?.QueuedBytes, 1000000000)}; ageMs={age}; deliveryWaitMs={BoundMilliseconds(metrics?.DeliveryWaitMilliseconds)}; currentFrameCheckMs={BoundMilliseconds(metrics?.CurrentFrameCheckMilliseconds)}");
            }
            catch
            {
                // Diagnostics are best effort during microphone cleanup.
            }
        }
    }
}
