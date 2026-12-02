using GaiaDesktop.Shared.Services.Audio;

namespace GaiaDesktop.Tests;

public sealed class AudioPlaybackReceiptTests
{
    private static AudioReplayContext Context() => new(Guid.NewGuid().ToString("D"), "session", "entry", 2, "media", new string('a', 64), 128, "partial");

    [Theory]
    [InlineData("actual_media_ended")]
    [InlineData("cancelled")]
    [InlineData("media_failed")]
    public void OnlyFirstTerminalObservationIsRetainedWithoutChangingItsIdentity(string outcome)
    {
        var context = Context();
        var receipts = new List<AudioPlaybackReceipt>();
        var owner = new object();
        var observation = new AudioPlaybackReceiptObservation(context, 7, owner, receipts.Add);
        observation.Report(owner, outcome);
        observation.Report(owner, "actual_media_ended");

        var receipt = Assert.Single(receipts);

        Assert.Same(context, receipt.Replay);
        Assert.Equal(7, receipt.Generation);
        Assert.Equal(outcome, receipt.Outcome);
    }

    [Fact]
    public void ThrowingDiagnosticAndUnobservedPlaybackCannotCreateSuccessClaims()
    {
        var invoked = 0;
        var owner = new object();
        var observation = new AudioPlaybackReceiptObservation(Context(), 1, owner, _ =>
        {
            invoked++;
            throw new InvalidOperationException();
        });
        observation.Report(owner, "cancelled");
        observation.Report(owner, "actual_media_ended");

        Assert.Equal(1, invoked);
        new AudioPlaybackReceiptObservation(null, 2, owner, _ => throw new InvalidOperationException("Must not emit")).Report(owner, "actual_media_ended");
    }

    [Fact]
    public void LateCallbackFromPreviousPlayerCannotClaimReplacementAttempt()
    {
        var oldOwner = new object();
        var currentOwner = new object();
        var receipts = new List<AudioPlaybackReceipt>();
        var old = new AudioPlaybackReceiptObservation(Context(), 1, oldOwner, receipts.Add);
        var current = new AudioPlaybackReceiptObservation(Context(), 2, currentOwner, receipts.Add);
        old.Report(oldOwner, "cancelled");
        current.Report(oldOwner, "actual_media_ended");
        old.Report(oldOwner, "actual_media_ended");

        Assert.Single(receipts);
        current.Report(currentOwner, "actual_media_ended");

        Assert.Equal(2, receipts.Count);
        Assert.Equal(2, receipts[1].Generation);
        Assert.Equal("actual_media_ended", receipts[1].Outcome);
    }
}
