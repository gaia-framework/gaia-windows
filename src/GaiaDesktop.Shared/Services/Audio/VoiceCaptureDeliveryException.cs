using Gaia.Sdk.Contracts.Services.Voice;

namespace GaiaDesktop.Shared.Services.Audio;

public sealed class VoiceCaptureDeliveryException(
    string reason,
    int queueDepth,
    double ageMilliseconds = 0,
    double? deliveryWaitMilliseconds = null,
    double? currentFrameCheckMilliseconds = null) : InvalidOperationException(reason == "capture_stale_audio" ? "Stale microphone audio was discarded." : "Microphone delivery exceeded its bounded queue."), IVoiceFailureMetrics
{
    public string Reason { get; } = reason;

    public int? QueueDepth { get; } = queueDepth;

    public double? AgeMilliseconds { get; } = ageMilliseconds;

    public double? DeliveryWaitMilliseconds { get; } = deliveryWaitMilliseconds;

    public double? CurrentFrameCheckMilliseconds { get; } = currentFrameCheckMilliseconds;
}
