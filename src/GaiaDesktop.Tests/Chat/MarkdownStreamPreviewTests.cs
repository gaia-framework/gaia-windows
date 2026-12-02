using GaiaDesktop.WinUI.Controls;

namespace GaiaDesktop.Tests;

public sealed class MarkdownStreamPreviewTests
{
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void AppendingAfterATerminalNewlineUsesTheNextBlockAsTheVisualLineBreak(string separator)
    {
        var preview = new MarkdownStreamPreview();
        string line = new string('x', MarkdownRunChunks.MaxCharacters - separator.Length);
        string full = line + separator;
        preview.Update(full);
        Assert.Equal(full, MarkdownStreamPreview.DisplayText(Assert.Single(preview.Chunks), false));

        Assert.Equal(0, preview.Update(full + "next"));
        Assert.Equal(full + "next", string.Concat(preview.Chunks));
        Assert.Equal(line, MarkdownStreamPreview.DisplayText(preview.Chunks[0], true));
        Assert.Equal("next", MarkdownStreamPreview.DisplayText(preview.Chunks[1], false));
    }

    [Fact]
    public void RawChunkPreservesRepeatedLineBreaksAndDisplaysOnlyOneBoundarySeparator()
    {
        string raw = "line\r\n\r\n";
        Assert.Equal("line\r\n", MarkdownStreamPreview.DisplayText(raw, true));
        Assert.Equal(raw, MarkdownStreamPreview.DisplayText(raw, false));
    }

    [Fact]
    public void NewDeltaCanChangeTheLastGraphemeAtTheExactChunkBoundary()
    {
        var preview = new MarkdownStreamPreview();
        string filler = new('x', MarkdownRunChunks.MaxCharacters - 2);
        preview.Update(filler + "👩");
        preview.Update(filler + "👩‍👧" + "end");

        Assert.Equal(filler, preview.Chunks[0]);
        Assert.Equal("👩‍👧end", preview.Chunks[1]);
    }

    [Fact]
    public void ReplacementClearsObsoleteChunksAndAppendPreservesTheStablePrefix()
    {
        var preview = new MarkdownStreamPreview();
        string original = new('a', 9000);
        preview.Update(original);
        string first = preview.Chunks[0];

        Assert.Equal(2, preview.Update(original + "more"));
        Assert.Same(first, preview.Chunks[0]);
        Assert.Equal(0, preview.Update("replacement"));
        Assert.Equal("replacement", Assert.Single(preview.Chunks));
        preview.Update("");
        Assert.Empty(preview.Chunks);
        Assert.Equal(string.Empty, preview.Snapshot);
    }
}
