namespace GaiaDesktop.WinUI.Controls;

internal sealed class MarkdownIntrinsicWidth(double width, Dictionary<MarkdownTableBand, MarkdownColumnWidths>? tables)
{
    public double Width { get; } = width;
    internal MarkdownColumnWidths? Columns(MarkdownTableBand band) => tables?.GetValueOrDefault(band);
}

internal static class MarkdownWidthCalculator
{
    internal const double CellSpacing = 6;
    internal const double CellPadding = 7;
    internal const double RuleMinWidth = 32;

    internal static double HeadingFontSize(int level) => level switch
    {
        1 => 26,
        2 => 23,
        3 => 20,
        4 => 18,
        5 => 16,
        _ => 14
    };

    internal static MarkdownIntrinsicWidth Measure(IReadOnlyList<MarkdownDisplayBlock> blocks, MarkdownWidthFont font,
        double maxWidth, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var text = new MarkdownTextWidth(font);
        var body = new MarkdownTextWidth.Typeface(font.Size, font.Weight);
        var code = body with { Code = true };
        var label = new MarkdownTextWidth.Typeface(12, 600);
        var marker = body with { Tabular = true };
        Dictionary<MarkdownTableBand, double[]>? bands = null;
        double width = 0;
        foreach (var block in blocks)
        {
            token.ThrowIfCancellationRequested();
            if (width >= maxWidth && block.Kind != MarkdownBlockKind.TableRow)
            {
                continue;
            }

            double indent = MeasureIndent(block, text, marker);
            double content = block.Kind switch
            {
                MarkdownBlockKind.Code => MeasureCode(block, text, font, code, label),
                MarkdownBlockKind.Rule => RuleMinWidth,
                MarkdownBlockKind.TableRow when block is MarkdownTableRowBlock table =>
                    MeasureTableRow(table, text, body, Math.Max(0, maxWidth - indent), bands ??= []),
                MarkdownBlockKind.Heading => text.Measure(block.Runs, new MarkdownTextWidth.Typeface(HeadingFontSize(block.HeadingLevel), 600)),
                _ => text.Measure(block.Runs, body)
            };

            width = Math.Min(maxWidth, Math.Max(width, indent + content));
        }

        Dictionary<MarkdownTableBand, MarkdownColumnWidths>? columns = null;
        if (bands is not null)
        {
            columns = new(bands.Count);
            foreach (var (band, values) in bands)
            {
                token.ThrowIfCancellationRequested();
                columns.Add(band, new MarkdownColumnWidths(values));
            }
        }
        return new MarkdownIntrinsicWidth(width, columns);
    }

    private static double MeasureIndent(MarkdownDisplayBlock block, MarkdownTextWidth text, MarkdownTextWidth.Typeface marker)
    {
        double indent = Math.Clamp(block.QuoteDepth - 1, 0, 6) * 8 + (block.QuoteDepth > 0 ? 12 : 0);
        if (block.ListLayout is not { } list)
        {
            return indent;
        }

        indent += 8;
        for (int column = 0; column < list.MarkerSamples.Length; column++)
        {
            double gutter = text.Measure(list.MarkerSamples[column], marker);
            if (column == list.MarkerSamples.Length - 1 && block.ListMarker is { } actual)
            {
                gutter = Math.Max(gutter, text.Measure(actual, marker));
            }

            indent += gutter + 3;
        }

        return indent;
    }

    private static double MeasureCode(MarkdownDisplayBlock block, MarkdownTextWidth text, MarkdownWidthFont font,
        MarkdownTextWidth.Typeface code, MarkdownTextWidth.Typeface label)
    {
        double content = 30 + text.Measure(block.Runs, code);
        if (block.CodeHeader is not { } header)
        {
            return content;
        }

        // 2 DIP surface stroke, 18 DIP toolbar padding, 8 DIP spacing,
        // and the icon button (15 DIP glyph, 16 padding, 2 stroke).
        string language = string.IsNullOrWhiteSpace(header.Language) ? "Plain text" : header.Language;
        double toolbar = 28 + Math.Max(32, 18 + font.RoundUp(15 * font.Scale)) + text.Measure(language, label);
        return Math.Max(content, toolbar);
    }

    private static double MeasureTableRow(MarkdownTableRowBlock table, MarkdownTextWidth text, MarkdownTextWidth.Typeface body,
        double available, Dictionary<MarkdownTableBand, double[]> bands)
    {
        if (!bands.TryGetValue(table.Band, out var sizes))
        {
            sizes = new double[table.Band.ColumnCount];
            bands.Add(table.Band, sizes);
        }

        var cellFace = table.IsHeader ? body with { Weight = 600 } : body;
        double content = CellSpacing * (sizes.Length - 1);
        for (int i = 0; i < table.Cells.Count; i++)
        {
            if (sizes[i] < available)
            {
                double preferred = 2 * CellPadding + text.Measure(table.Cells[i].Runs, cellFace);
                sizes[i] = Math.Min(available, Math.Max(sizes[i], preferred));
            }

            content += sizes[i];
        }

        return content;
    }

    internal static double MeasurePlainText(ReadOnlyMemory<char> source, MarkdownWidthFont font, double maxWidth, CancellationToken token,
        MarkdownTextWidth? shared = null)
    {
        token.ThrowIfCancellationRequested();
        using var local = shared is null ? new MarkdownTextWidth(font) : null;
        var text = shared ?? local!;
        var face = new MarkdownTextWidth.Typeface(font.Size, font.Weight);
        double width = 0;
        while (!source.IsEmpty && width < maxWidth)
        {
            token.ThrowIfCancellationRequested();
            if (PrefixReachesLimit(source, text, face, maxWidth))
                return maxWidth;

            int end = source.Span.IndexOfAny('\r', '\n');
            if (end < 0)
            {
                width = Math.Max(width, text.Measure(source, face));
                break;
            }
            width = Math.Max(width, text.Measure(source[..end], face));
            int newlineLength = source.Span[end] == '\r' && end + 1 < source.Length && source.Span[end + 1] == '\n' ? 2 : 1;
            source = source[(end + newlineLength)..];
        }
        return Math.Min(width, maxWidth);
    }

    private static bool PrefixReachesLimit(ReadOnlyMemory<char> source, MarkdownTextWidth text, MarkdownTextWidth.Typeface face, double maxWidth)
    {
        // A complete word can establish the cap before shaping the growing streaming suffix.
        if (!double.IsFinite(maxWidth) || source.Length <= 1024) return false;

        var prefix = source.Span[..1024];
        return prefix.IndexOfAny('\r', '\n') < 0 && prefix.LastIndexOfAny(' ', '\t') is > 0 and var boundary
            && text.Measure(source[..boundary], face) >= maxWidth;
    }
}
