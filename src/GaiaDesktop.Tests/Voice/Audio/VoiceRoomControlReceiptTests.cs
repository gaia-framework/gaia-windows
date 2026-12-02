using System.Text.Json;
using GaiaDesktop.WinUI.Services.Voice;

namespace GaiaDesktop.Tests;

public sealed class VoiceRoomControlReceiptTests
{
    private static JsonDocument Receipt(VoiceRoomControlReceipt.Request request, bool? enabled = null, long? revision = null) => JsonDocument.Parse(JsonSerializer.Serialize(new { generation = request.Generation, revision = revision ?? request.Revision, active = request.Active, microphoneMuted = request.MicrophoneMuted, outputMuted = request.OutputMuted, microphoneEnabled = enabled ?? (request.Active && !request.MicrophoneMuted), microphoneTrackMuted = !request.Active || request.MicrophoneMuted, effectiveOutputMuted = !request.Active || request.OutputMuted, }));

    [Fact]
    public void DelayedOldDispatchAndReceiptCannotOwnNewControls()
    {
        var gate = new VoiceRoomControlReceipt();
        var old = gate.Create(1, true, false, false);
        var current = gate.Create(1, true, true, false);

        Assert.False(gate.IsCurrent(old));
        Assert.True(gate.IsCurrent(current));

        using var oldReceipt = Receipt(old);

        Assert.Equal(VoiceRoomControlReceipt.Outcome.Stale, gate.Accept(oldReceipt.RootElement, out _));

        using var applied = Receipt(current);

        Assert.Equal(VoiceRoomControlReceipt.Outcome.Applied, gate.Accept(applied.RootElement, out var captured));
        Assert.Same(current, captured);
    }

    [Fact]
    public void EndAndReplacementFenceOldGenerationAndCallbacks()
    {
        var gate = new VoiceRoomControlReceipt();
        var old = gate.Create(1, true, false, false);
        gate.Clear();

        Assert.False(gate.IsCurrent(old));

        using var oldReceipt = Receipt(old);

        Assert.Equal(VoiceRoomControlReceipt.Outcome.Stale, gate.Accept(oldReceipt.RootElement, out _));

        var replacement = gate.Create(2, true, true, true);

        Assert.Equal(VoiceRoomControlReceipt.Outcome.Stale, gate.Accept(oldReceipt.RootElement, out _));
        Assert.True(gate.IsCurrent(replacement));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void EnabledCaptureWhileMutedOrInactiveFailsClosed(bool active, bool muted)
    {
        var gate = new VoiceRoomControlReceipt();
        var request = gate.Create(1, active, muted, false);
        using var receipt = Receipt(request, enabled: true);

        Assert.Equal(VoiceRoomControlReceipt.Outcome.Invalid, gate.Accept(receipt.RootElement, out _));
    }

    [Fact]
    public void FutureOrNonBooleanReceiptFailsClosed()
    {
        var gate = new VoiceRoomControlReceipt();
        var request = gate.Create(1, true, false, false);
        using var future = Receipt(request, revision: request.Revision + 1);

        Assert.Equal(VoiceRoomControlReceipt.Outcome.Invalid, gate.Accept(future.RootElement, out _));

        using var malformed = JsonDocument.Parse("{\"generation\":1,\"revision\":1,\"active\":\"true\"}");

        Assert.Equal(VoiceRoomControlReceipt.Outcome.Invalid, gate.Accept(malformed.RootElement, out _));
    }
}
