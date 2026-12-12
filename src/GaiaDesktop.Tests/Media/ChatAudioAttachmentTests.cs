using GaiaDesktop.Shared.Services.Files;

namespace GaiaDesktop.Tests;

public sealed class ChatAudioAttachmentTests
{
    [Theory]
    [InlineData("sound.WAV", "audio/wav")]
    [InlineData("sound.MP3", "audio/mpeg")]
    [InlineData("sound.m4a", "audio/mp4")]
    [InlineData("sound.ogg", "audio/ogg")]
    [InlineData("sound.webm", "audio/webm")]
    [InlineData("movie.mp4", null)]
    public void PickerAndWireUseTheCanonicalAudioMime(string file, string? mime) =>
        Assert.Equal(mime, ChatMediaAttachment.AudioMime(file));

    [Theory]
    [InlineData("85AE83838102", true)]
    [InlineData("85AE83838101", false)]
    [InlineData("8AAE83838102AE83838101", false)]
    [InlineData("85AE838381", false)]
    [InlineData("85AE83838002", false)]
    [InlineData("80", false)]
    public void WebmAudioRequiresAnAudioTrackAndExcludesVideo(string tracks, bool expected)
    {
        // EBML header (DocType=webm), unknown-sized Segment, then Tracks.
        using var stream = new MemoryStream(Convert.FromHexString("1A45DFA3874282847765626D18538067FF1654AE6B" + tracks));
        Assert.Equal(expected, WebmAudioTracks.IsAudioOnly(stream));
    }
}
