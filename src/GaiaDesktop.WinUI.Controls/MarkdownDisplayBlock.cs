namespace GaiaDesktop.WinUI.Controls;

internal enum MarkdownBlockKind
{
    Paragraph,
    Heading,
    Code,
    Rule,
    TableRow
}

[Flags]
internal enum MarkdownTextStyle
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Strike = 4,
    Code = 8,
    Underline = 16,
    Subscript = 32,
    Superscript = 64
}

internal enum MarkdownCellAlignment
{
    Left,
    Center,
    Right
}

internal readonly record struct MarkdownTextRun(string Text, MarkdownTextStyle Style = MarkdownTextStyle.None, Uri? Link = null);

internal readonly record struct MarkdownTableCell(IReadOnlyList<MarkdownTextRun> Runs, MarkdownCellAlignment Alignment, string? Header = null);

internal sealed record MarkdownCodeHeader(string? Language, ReadOnlyMemory<char> Body);

internal sealed record MarkdownListLayout(int Depth, string[] MarkerSamples);

internal sealed class MarkdownTableBand(int columnCount)
{
    public int ColumnCount { get; } = columnCount;
}

internal sealed record MarkdownTableRowBlock(MarkdownTableBand Band) : MarkdownDisplayBlock(MarkdownBlockKind.TableRow);

internal sealed record MarkdownChunkSyntax(MarkdownCodeSyntaxDocument Document, int Offset);

internal sealed record MarkdownHighlightedCodeBlock(MarkdownChunkSyntax Chunk) : MarkdownDisplayBlock(MarkdownBlockKind.Code);

internal record MarkdownDisplayBlock(MarkdownBlockKind Kind)
{
    public IReadOnlyList<MarkdownTextRun> Runs { get; init; } = [];
    public IReadOnlyList<MarkdownTableCell> Cells { get; init; } = [];
    public int HeadingLevel { get; init; }
    public int QuoteDepth { get; init; }
    public MarkdownListLayout? ListLayout { get; init; }
    public int ListDepth => ListLayout?.Depth ?? 0;
    public string? ListMarker { get; init; }
    public MarkdownCodeHeader? CodeHeader { get; init; }
    public MarkdownChunkSyntax? Syntax => (this as MarkdownHighlightedCodeBlock)?.Chunk;
    public bool IsLastCodeChunk { get; init; }
    public bool IsHeader { get; init; }
    public bool IsContinuation { get; init; }
}
