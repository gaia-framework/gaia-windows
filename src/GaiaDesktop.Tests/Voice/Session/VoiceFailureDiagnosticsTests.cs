using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;
using Gaia.Sdk.Contracts.Services.Voice;

namespace GaiaDesktop.Tests;

public sealed class VoiceFailureDiagnosticsTests
{
    [Fact]
    public void TypedDiagnosticsAreCappedRedactedAndResetForNextCall()
    {
        var logger = new Logger();
        var diagnostics = new VoiceFailureDiagnostics(logger);
        diagnostics.Reset();

        var error = new InvalidOperationException("audio=secret; bearer=token; https://private.invalid");

        for (var i = 0; i < 10; i++)
            diagnostics.Report(VoiceFailureComponent.Startup, error);

        Assert.Equal(4, logger.Lines.Count);
        Assert.All(logger.Lines, line =>
        {
            Assert.Contains("component=Startup", line);
            Assert.Contains("exception=InvalidOperationException", line);
            Assert.DoesNotContain("secret", line);
            Assert.DoesNotContain("token", line);
            Assert.DoesNotContain("https", line);
        });
        diagnostics.Reset();
        diagnostics.Report(VoiceFailureComponent.Capture, new VoiceCaptureDeliveryException("capture_stale_audio", 4, 161));

        Assert.Equal(5, logger.Lines.Count);
        Assert.Contains("queueDepth=4", logger.Lines[4]);
        Assert.Contains("ageMs=161.0", logger.Lines[4]);
    }

    [Fact]
    public void CaptureTimingPhasesAreNumericBoundedAndOptional()
    {
        var logger = new Logger();
        var diagnostics = new VoiceFailureDiagnostics(logger);
        diagnostics.Report(VoiceFailureComponent.Capture, new VoiceCaptureDeliveryException("capture_stale_audio", 2, 175, 120, 55));
        diagnostics.Report(VoiceFailureComponent.Capture, new VoiceCaptureDeliveryException("capture_stale_audio", 2, 175, double.MaxValue, -1));
        diagnostics.Report(VoiceFailureComponent.Capture, new VoiceCaptureDeliveryException("capture_stale_audio", 2, 175, double.NaN, double.PositiveInfinity));
        diagnostics.Report(VoiceFailureComponent.Capture, new VoiceCaptureDeliveryException("capture_stale_audio", 2, 175));

        Assert.Contains("deliveryWaitMs=120.0; currentFrameCheckMs=55.0", logger.Lines[0]);
        Assert.Contains("deliveryWaitMs=60000.0; currentFrameCheckMs=unknown", logger.Lines[1]);
        Assert.Contains("deliveryWaitMs=unknown; currentFrameCheckMs=unknown", logger.Lines[2]);
        Assert.Contains("deliveryWaitMs=unknown; currentFrameCheckMs=unknown", logger.Lines[3]);
    }

    [Fact]
    public void ExternalMetricValuesAndObserverErrorsCannotProduceUnboundedOrRawDiagnostics()
    {
        var logger = new Logger();
        var diagnostics = new VoiceFailureDiagnostics(logger);
        diagnostics.Report(VoiceFailureComponent.CaptureSend, new Metrics());

        var line = Assert.Single(logger.Lines);

        Assert.Contains("reason=unclassified", line);
        Assert.Contains("queueDepth=unknown", line);
        Assert.Contains("queuedBytes=1000000000", line);
        Assert.Contains("ageMs=unknown", line);
        Assert.DoesNotContain("private", line);
        logger.Throw = true;
        diagnostics.Report(VoiceFailureComponent.Cleanup, new IOException("private"));
    }

    private sealed class Metrics : IOException, IVoiceFailureMetrics
    {
        public string Reason => "private-token-url";

        public long? QueuedBytes => long.MaxValue;

        public int? QueueDepth => -1;

        public double? AgeMilliseconds => double.PositiveInfinity;
    }

    private sealed class Logger : ILoggerService
    {
        public List<string> Lines { get; } = new();

        public bool Throw;

        public void Warn(string message)
        {
            if (Throw)
                throw new InvalidOperationException();

            Lines.Add(message);
        }

        public void Debug(string message)
        {
        }

        public void Info(string message)
        {
        }

        public void Error(string message)
        {
        }

        public void Error(Exception error, string message)
        {
        }

        public void Fatal(string message)
        {
        }

        public void Fatal(Exception error, string message)
        {
        }
    }
}
