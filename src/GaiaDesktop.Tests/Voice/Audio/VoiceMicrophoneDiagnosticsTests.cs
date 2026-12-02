using System.Text.Json;
using GaiaDesktop.WinUI.Services.Voice;

namespace GaiaDesktop.Tests;

public sealed class VoiceMicrophoneDiagnosticsTests
{
    private static JsonDocument Payload(long revision = 1, int mediaGeneration = 1, double? level = null) => JsonDocument.Parse(JsonSerializer.Serialize(new Dictionary<string, object?> { ["generation"] = 1, ["mediaGeneration"] = mediaGeneration, ["revision"] = revision, ["active"] = true, ["microphoneMuted"] = true, ["microphoneEnabled"] = false, ["microphoneTrackMuted"] = true, ["microphonePublished"] = true, ["microphoneTrackLive"] = true, }.Concat(level.HasValue ? new Dictionary<string, object?> { ["captureLevel"] = level.Value } : []).ToDictionary(pair => pair.Key, pair => pair.Value)));

    [Fact]
    public void MissingCaptureStatisticsStayUnavailableAndLogsContainOnlyApprovedFields()
    {
        var controls = new VoiceRoomControlReceipt();
        controls.Create(1, true, true, false);

        using var payload = Payload();

        Assert.True(VoiceMicrophoneDiagnostics.TryRead(payload.RootElement, 1, controls, out var value));
        Assert.Null(value!.CaptureSeconds);
        Assert.Null(value.CaptureEnergy);
        Assert.Null(value.CaptureLevel);
        Assert.Contains("captureSeconds=unavailable", value.LogMessage);
        Assert.Contains("microphonePublished=True", value.LogMessage);
        Assert.DoesNotContain("trackId", value.LogMessage);
        Assert.DoesNotContain("room=", value.LogMessage);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 1)]
    [InlineData(1, 2)]
    public void OtherRevisionOrMediaGenerationCannotDescribeCurrentMute(long revision, int mediaGeneration)
    {
        var controls = new VoiceRoomControlReceipt();
        controls.Create(1, true, true, false);

        using var payload = Payload(revision, mediaGeneration);

        Assert.False(VoiceMicrophoneDiagnostics.TryRead(payload.RootElement, 1, controls, out _));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1.01)]
    public void InvalidNumericLevelIsIgnoredWithoutChangingControls(double level)
    {
        var controls = new VoiceRoomControlReceipt();
        var request = controls.Create(1, true, true, false);
        using var payload = Payload(level: level);

        Assert.False(VoiceMicrophoneDiagnostics.TryRead(payload.RootElement, 1, controls, out _));
        Assert.True(controls.IsCurrent(request));
    }

    [Fact]
    public void MalformedIdentityDoesNotThrowOrChangeControls()
    {
        var controls = new VoiceRoomControlReceipt();
        var request = controls.Create(1, true, true, false);
        using var payload = JsonDocument.Parse("{\"generation\":\"1\",\"mediaGeneration\":1,\"revision\":1}");

        Assert.False(VoiceMicrophoneDiagnostics.TryRead(payload.RootElement, 1, controls, out _));
        Assert.True(controls.IsCurrent(request));
    }

    [Fact]
    public void EndedControlsRejectObservationsAndLoggingIsBounded()
    {
        var controls = new VoiceRoomControlReceipt();
        controls.Create(1, true, true, false);

        using var payload = Payload();

        Assert.True(VoiceMicrophoneDiagnostics.TryRead(payload.RootElement, 1, controls, out var value));
        controls.Clear();

        Assert.False(VoiceMicrophoneDiagnostics.TryRead(payload.RootElement, 1, controls, out _));

        var limiter = new VoiceMicrophoneDiagnostics();

        Assert.True(limiter.ShouldLog(value!, 0));
        Assert.False(limiter.ShouldLog(value!, 4_999));
        Assert.True(limiter.ShouldLog(value!, 5_000));
        Assert.True(limiter.ShouldLog(value! with { Revision = 2 }, 5_001));

        for (var index = 3; index < 180; index++)
            Assert.True(limiter.ShouldLog(value! with { Revision = index }, 5_002));

        Assert.False(limiter.ShouldLog(value! with { Revision = 999 }, 99_999));
    }

    [Fact]
    public void ThrowingDiagnosticSinkDoesNotChangeActiveControls()
    {
        var controls = new VoiceRoomControlReceipt();
        var request = controls.Create(1, true, false, false);
        using var payload = Payload();
        var diagnostic = new VoiceMicrophoneDiagnostics();
        var calls = 0;
        diagnostic.Observe(payload.RootElement, 1, controls, 0, _ =>
        {
            calls++;
            throw new IOException("Optional sink unavailable");
        });

        Assert.Equal(1, calls);
        Assert.True(controls.IsCurrent(request));
        Assert.True(request.Active);
        Assert.False(request.MicrophoneMuted);
        diagnostic.Observe(payload.RootElement, 1, controls, 5_000, _ => calls++);

        Assert.Equal(2, calls);
        Assert.True(controls.IsCurrent(request));
    }

    [Fact]
    public void MalformedOptionalObservationCannotThrowOrInvokeSink()
    {
        var controls = new VoiceRoomControlReceipt();
        var request = controls.Create(1, true, false, false);
        using var payload = JsonDocument.Parse("{\"generation\":\"wrong\"}");
        new VoiceMicrophoneDiagnostics().Observe(payload.RootElement, 1, controls, 0, _ => throw new InvalidOperationException("Must not be called"));

        Assert.True(controls.IsCurrent(request));
    }
}
