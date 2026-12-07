using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Projects;
using Gaia.Sdk.Speech;
using GaiaDesktop.Services.Audio;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Tests.Projects;

public sealed class WorkspaceParityTests
{
    [Theory]
    [InlineData("document_ocr_required", false)]
    [InlineData("document_no_text", false)]
    [InlineData("document_invalid_pdf", false)]
    [InlineData("document_too_much_text", false)]
    [InlineData("document_too_many_pages", false)]
    [InlineData("processing_interrupted", true)]
    public void OnlyRepairableFailuresOfferARetry(string code, bool retry)
    {
        var doc = new ProjectEntry("ref", "notes.pdf", "failed") { ErrorCode = code };
        Assert.Equal(retry, KnowledgeImportStatus.CanRetry(doc));
        Assert.False(KnowledgeImportStatus.CanRetry(doc with { Status = "queued" }));
    }

    [Fact]
    public void SourcesGroupCitedPagesAndIgnoreUnsafeLinks()
    {
        var sources = new MessageWebSourcesDto { Entries = [
            new() { Url = "https://example.com/b", ObservedKind = "extracted_page" },
            new() { Url = "https://example.com/a", ObservedKind = "search_result" },
            new() { Url = "https://example.com/a#part", ObservedKind = "extracted_page", CitedInAnswer = true },
            new() { Url = "file:///C:/hidden.txt", ObservedKind = "extracted_page", CitedInAnswer = true }
        ] };
        var visible = sources.Clone().GetDisplayEntries();
        Assert.Collection(visible, cited => Assert.True(cited.CitedInAnswer), other => Assert.False(other.CitedInAnswer));
        Assert.Equal(4, sources.Entries.Count);
    }

    [Theory]
    [InlineData("https://gaia.example.test/v1", false, "wss://gaia.example.test/realtime/transcriptions?authRenewal=1")]
    [InlineData("https://gaia.example.test/v1/", true, "wss://gaia.example.test/realtime/translations?authRenewal=1")]
    [InlineData("http://localhost:3001/api/v1", false, "ws://localhost:3001/realtime/transcriptions?authRenewal=1")]
    public void LiveSpeechUsesRootWebSocketRoutes(string apiBaseUrl, bool translation, string expected)
    {
        Assert.Equal(expected, LiveSpeechSession.BuildWebSocketUri(apiBaseUrl, translation).AbsoluteUri);
    }

    [Fact]
    public void WordTimingsUseOnlyReturnedOffsets()
    {
        var plain = new Transcript("Hello world", null, null, null);
        Assert.Empty(SpeechTranscript.WordTimings(plain));

        var annotated = plain with { Words = [
            new("Hello", null, 0, 0.24),
            new("there", null, null, null),
            new("world", null, 1.04, null)
        ] };
        var rows = SpeechTranscript.WordTimings(annotated);
        Assert.Collection(rows,
            first => Assert.Equal(new SpeechTranscript.TimedWord("Hello", $"{0:F2}–{0.24:F2} s"), first),
            last => Assert.Equal(new SpeechTranscript.TimedWord("world", $"From {1.04:F2} s"), last));
    }

    [Fact]
    public void TranscriptDownloadUsesSpeakerAndTimingWhenAvailable()
    {
        var plain = new Transcript("Notebook", null, null, null);
        Assert.Equal("Notebook", SpeechTranscript.FormatFile(plain));
        var segmented = plain with { Segments = [
            new("a", "First", "A", 1.2, 3.45),
            new("b", "", null, null, null),
            new("c", "Second", null, 5, null)
        ] };
        Assert.Equal($"[1.20–3.45s] Speaker A: First{Environment.NewLine}[5.00–…s] Second",
            SpeechTranscript.FormatFile(segmented));
    }

    [Fact]
    public void TranscriptHonorsLatePredecessorsAndPreservesFinalText()
    {
        var state = new SpeechTranscript();
        string Apply(string json)
        {
            using var frame = JsonDocument.Parse(json);
            return state.Apply(frame.RootElement);
        }
        Apply("""{"type":"transcription.final","itemId":"b","text":"Second"}""");
        Apply("""{"type":"transcription.committed","itemId":"b","previousItemId":"a"}""");
        Apply("""{"type":"transcription.final","itemId":"a","text":"First"}""");
        Assert.Equal($"First{Environment.NewLine}Second",
            Apply("""{"type":"transcription.partial","itemId":"a","text":"stale"}"""));
    }
}
