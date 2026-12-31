using System.Globalization;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Helpers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace GaiaDesktop.WinUI.Controls;

internal static class MarkdownBlockParser
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UseAutoLinks()
        .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough | EmphasisExtraOptions.Subscript |
            EmphasisExtraOptions.Superscript | EmphasisExtraOptions.Inserted)
        .UsePipeTables(new PipeTableOptions { UseGfmRules = true })
        .UseTaskLists()
        .Build();

    internal static IReadOnlyList<MarkdownDisplayBlock> Parse(string text, CancellationToken cancellationToken, bool renderNestedMarkdown = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        string source = renderNestedMarkdown ? MarkdownChatDocument.Project(text, cancellationToken) : text;
        var document = Markdown.Parse(source, Pipeline);
        cancellationToken.ThrowIfCancellationRequested();
        var blocks = new List<MarkdownDisplayBlock>(document.Count);
        RenderChildren(document, blocks, null, 0, cancellationToken);
        return blocks;
    }

    private static void RenderChildren(ContainerBlock container, List<MarkdownDisplayBlock> blocks,
        MarkdownListLayout? layout, int quoteDepth, CancellationToken cancellationToken)
    {
        foreach (var child in container)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (child)
            {
                case LinkReferenceDefinitionGroup:
                    break;
                case QuoteBlock quote:
                    RenderChildren(quote, blocks, layout, quoteDepth + 1, cancellationToken);
                    break;
                case ListBlock list:
                    RenderList(list, blocks, layout, quoteDepth, cancellationToken);
                    break;
                case Table table:
                    RenderTable(table, blocks, layout, quoteDepth, cancellationToken);
                    break;
                case CodeBlock code:
                    RenderCode(code, blocks, layout, quoteDepth, cancellationToken);
                    break;
                case ThematicBreakBlock:
                    blocks.Add(new MarkdownDisplayBlock(MarkdownBlockKind.Rule) { ListLayout = layout, QuoteDepth = quoteDepth });
                    break;
                case ContainerBlock nested:
                    RenderChildren(nested, blocks, layout, quoteDepth, cancellationToken);
                    break;
                case LeafBlock { Inline: { } inline }:
                    var headingLevel = child is HeadingBlock heading ? heading.Level : 0;
                    var block = new MarkdownDisplayBlock(headingLevel == 0 ? MarkdownBlockKind.Paragraph : MarkdownBlockKind.Heading)
                    {
                        HeadingLevel = headingLevel,
                        ListLayout = layout,
                        QuoteDepth = quoteDepth
                    };
                    var runs = new MarkdownRunChunks(cancellationToken);
                    bool taskMarkerInGutter = inline.FirstChild is TaskList &&
                        child.Parent is ListItemBlock { Parent: ListBlock { IsOrdered: false } };
                    ReadInlines(inline, runs, cancellationToken, taskMarkerInGutter);
                    AddChunks(blocks, block, runs.Finish());
                    break;
            }
        }
    }

    private static void RenderList(ListBlock list, List<MarkdownDisplayBlock> blocks,
        MarkdownListLayout? parent, int quoteDepth, CancellationToken cancellationToken)
    {
        int.TryParse(list.OrderedStart, NumberStyles.None, CultureInfo.InvariantCulture, out int ordinal);
        // Virtualized siblings can be realized in any order. Give them the same native
        // marker sample, including the widest ordinal, before laying out any row.
        string markerSample = list.IsOrdered
            ? new string('0', (ordinal + list.Count - 1).ToString(CultureInfo.InvariantCulture).Length) + list.OrderedDelimiter
            : "☐";
        string[] ancestorSamples = parent?.MarkerSamples ?? [];
        int ancestorCount = Math.Min(ancestorSamples.Length, 6);
        string[] samples = new string[ancestorCount + 1];
        Array.Copy(ancestorSamples, samples, ancestorCount);
        samples[ancestorCount] = markerSample;
        var layout = new MarkdownListLayout((parent?.Depth ?? 0) + 1, samples);

        foreach (var item in list.OfType<ListItemBlock>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            int firstBlock = blocks.Count;
            RenderChildren(item, blocks, layout, quoteDepth, cancellationToken);

            // An empty item, or an item beginning with another list, needs its own marker.
            if (blocks.Count == firstBlock || blocks[firstBlock].ListDepth > layout.Depth)
            {
                blocks.Insert(firstBlock, new MarkdownDisplayBlock(MarkdownBlockKind.Paragraph)
                {
                    ListLayout = layout,
                    QuoteDepth = quoteDepth
                });
            }

            string marker = list.IsOrdered ? ordinal.ToString(CultureInfo.InvariantCulture) + list.OrderedDelimiter : "•";
            if (!list.IsOrdered && item.FirstOrDefault() is ParagraphBlock { Inline.FirstChild: TaskList task })
            {
                marker = task.Checked ? "☑" : "☐";
            }

            blocks[firstBlock] = blocks[firstBlock] with { ListMarker = marker };
            ordinal++;
        }
    }

    private static void RenderCode(CodeBlock code, List<MarkdownDisplayBlock> blocks,
        MarkdownListLayout? layout, int quoteDepth, CancellationToken cancellationToken)
    {
        int copyLength = 0;
        var firstLine = code.Lines.Count == 0 ? default : code.Lines.Lines[0].Slice;
        int bodyStart = firstLine.Start;
        string? language = (code as FencedCodeBlock)?.Info;
        string? grammar = code.Lines.Count <= MarkdownCodeTokenizer.MaxLines ? MarkdownCodeTokenizer.GetLanguageId(language) : null;
        List<int>? lineBreakChunks = null;
        string? contiguousSource = firstLine.Text;
        var runs = new MarkdownRunChunks(cancellationToken);
        for (int i = 0; i < code.Lines.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AppendCodeBreak(i, runs, grammar is not null, ref lineBreakChunks);

            ref readonly var line = ref code.Lines.Lines[i];
            // A fence can directly reference its source unless Markdown removed
            // indentation or quote/list prefixes between its logical lines.
            if (contiguousSource is not null &&
                (!ReferenceEquals(contiguousSource, line.Slice.Text) ||
                 line.Slice.Start != bodyStart + copyLength ||
                 !contiguousSource.AsSpan(line.Slice.Start + line.Slice.Length)
                     .StartsWith(line.NewLine.AsString(), StringComparison.Ordinal)))
            {
                contiguousSource = null;
            }

            copyLength += line.Slice.Length + line.NewLine.Length();
            if (copyLength > MarkdownCodeTokenizer.MaxCharacters || line.Slice.Length > MarkdownCodeTokenizer.MaxLineLength)
            {
                grammar = null;
            }
            runs.Append(line.Slice.AsSpan(), MarkdownTextStyle.Code);
        }

        var body = contiguousSource is not null
            ? contiguousSource.AsMemory(bodyStart, copyLength)
            : CopyCodeBody(code, copyLength, cancellationToken).AsMemory();
        var header = new MarkdownCodeHeader(language, body);
        var syntax = grammar is null || body.IsEmpty ? null : new MarkdownCodeSyntaxDocument(grammar, body);
        AddCodeChunks(blocks, new MarkdownDisplayBlock(MarkdownBlockKind.Code) { QuoteDepth = quoteDepth, ListLayout = layout },
            runs.Finish(), lineBreakChunks, header, syntax);
    }

    private static void AppendCodeBreak(int index, MarkdownRunChunks runs, bool highlight, ref List<int>? lineBreakChunks)
    {
        const int linesPerChunk = 64;
        if (index == 0) return;
        if (index % linesPerChunk != 0)
        {
            runs.Append("\n", MarkdownTextStyle.Code);
            return;
        }

        int nextChunk = runs.EndChunk();
        if (highlight)
        {
            (lineBreakChunks ??= []).Add(nextChunk);
        }
    }

    private static void AddCodeChunks(List<MarkdownDisplayBlock> blocks, MarkdownDisplayBlock template,
        List<IReadOnlyList<MarkdownTextRun>> chunks, List<int>? lineBreakChunks,
        MarkdownCodeHeader header, MarkdownCodeSyntaxDocument? syntax)
    {
        int offset = 0;
        int boundary = 0;
        for (int i = 0; i < chunks.Count; i++)
        {
            // A forced 64-line boundary displays its newline as layout between chunks.
            // A character-limit split retains every character of the line in its runs.
            if (lineBreakChunks is not null && boundary < lineBreakChunks.Count && lineBreakChunks[boundary] == i)
            {
                offset++;
                boundary++;
            }

            var chunk = syntax is null ? template : new MarkdownHighlightedCodeBlock(new MarkdownChunkSyntax(syntax, offset))
            {
                QuoteDepth = template.QuoteDepth,
                ListLayout = template.ListLayout
            };
            blocks.Add(chunk with
            {
                Runs = chunks[i],
                CodeHeader = i == 0 ? header : null,
                IsContinuation = i > 0,
                IsLastCodeChunk = i == chunks.Count - 1
            });

            if (syntax is not null && chunks[i].Count > 0)
            {
                // Code chunks contain one unlinked run with a uniform code style.
                offset += chunks[i][0].Text.Length;
            }
        }
    }

    private static string CopyCodeBody(CodeBlock code, int length, CancellationToken cancellationToken)
    {
        // Use Markdig's logical lines so nested Markdown container prefixes are excluded.
        // The original line endings belong to the copied body, including the last one.
        return string.Create(length, (code, cancellationToken), static (destination, state) =>
        {
            for (int i = 0; i < state.code.Lines.Count; i++)
            {
                state.cancellationToken.ThrowIfCancellationRequested();
                ref readonly var line = ref state.code.Lines.Lines[i];
                var content = line.Slice.AsSpan();
                content.CopyTo(destination);
                destination = destination[content.Length..];
                string ending = line.NewLine.AsString();
                ending.AsSpan().CopyTo(destination);
                destination = destination[ending.Length..];
            }
        });
    }

    private static void AddChunks(List<MarkdownDisplayBlock> blocks, MarkdownDisplayBlock block,
        List<IReadOnlyList<MarkdownTextRun>> chunks)
    {
        for (int i = 0; i < chunks.Count; i++)
        {
            blocks.Add(block with
            {
                Runs = chunks[i],
                IsContinuation = i > 0
            });
        }
    }

    private readonly record struct TableBandContext(int FirstColumn, MarkdownTableBand Band, string?[] Headers);

    private static void RenderTable(Table table, List<MarkdownDisplayBlock> blocks,
        MarkdownListLayout? layout, int quoteDepth, CancellationToken cancellationToken)
    {
        // Present wide tables in column bands. Each band includes its own matching header,
        // so even a single extremely wide row cannot create thousands of XAML children.
        const int maxColumnsPerBand = 12;
        int columnCount = table.ColumnDefinitions.Count;
        for (int first = 0; first < columnCount; first += maxColumnsPerBand)
        {
            int count = Math.Min(maxColumnsPerBand, columnCount - first);
            var band = new TableBandContext(first, new MarkdownTableBand(count), new string?[count]);
            foreach (var row in table.OfType<TableRow>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                RenderTableRow(table, row, band, layout, quoteDepth, blocks, cancellationToken);
            }
        }
    }

    private static void RenderTableRow(Table table, TableRow row, TableBandContext context, MarkdownListLayout? layout,
        int quoteDepth, List<MarkdownDisplayBlock> blocks, CancellationToken cancellationToken)
    {
        var (first, band, headers) = context;
        int count = headers.Length;
        var cells = new MarkdownTableCell[count];
        List<IReadOnlyList<MarkdownTextRun>>?[]? continuations = null;
        int chunkCount = 1;
        for (int i = 0; i < count; i++)
        {
            int column = first + i;
            var alignment = table.ColumnDefinitions[column].Alignment switch
            {
                TableColumnAlign.Center => MarkdownCellAlignment.Center,
                TableColumnAlign.Right => MarkdownCellAlignment.Right,
                _ => MarkdownCellAlignment.Left
            };

            var (firstChunk, chunks) = ReadTableCell(row, column, cancellationToken);
            if (chunks is { Count: > 1 })
            {
                continuations ??= new List<IReadOnlyList<MarkdownTextRun>>?[count];
                continuations[i] = chunks;
                chunkCount = Math.Max(chunkCount, chunks.Count);
            }

            if (row.IsHeader)
            {
                // Share column context even when the header scrolls out of the realized viewport.
                headers[i] = firstChunk.Count == 1 ? firstChunk[0].Text : string.Concat(firstChunk.Select(run => run.Text));
            }
            cells[i] = new MarkdownTableCell(firstChunk, alignment, row.IsHeader ? null : headers[i]);
        }

        var block = new MarkdownTableRowBlock(band)
        {
            Cells = cells,
            IsHeader = row.IsHeader,
            ListLayout = layout,
            QuoteDepth = quoteDepth
        };
        blocks.Add(block);
        if (continuations is not null)
        {
            AppendTableContinuations(block, continuations, chunkCount, blocks, cancellationToken);
        }
    }

    private static (IReadOnlyList<MarkdownTextRun> FirstChunk, List<IReadOnlyList<MarkdownTextRun>>? Chunks)
        ReadTableCell(TableRow row, int column, CancellationToken cancellationToken)
    {
        if (column >= row.Count || row[column] is not TableCell { Count: > 0 } cell ||
            cell[0] is not LeafBlock { Inline: { } inline })
        {
            return ([], null);
        }

        if (inline.FirstChild is LiteralInline { NextSibling: null } literal &&
            literal.Content.Length <= MarkdownRunChunks.MaxCharacters)
        {
            return (new[] { new MarkdownTextRun(literal.Content.ToString()) }, null);
        }

        var runs = new MarkdownRunChunks(cancellationToken);
        ReadInlines(inline, runs, cancellationToken);
        var chunks = runs.Finish();
        return (chunks[0], chunks);
    }

    private static void AppendTableContinuations(MarkdownTableRowBlock block, List<IReadOnlyList<MarkdownTextRun>>?[] continuations,
        int chunkCount, List<MarkdownDisplayBlock> blocks, CancellationToken cancellationToken)
    {
        for (int chunk = 1; chunk < chunkCount; chunk++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var next = new MarkdownTableCell[continuations.Length];
            for (int column = 0; column < next.Length; column++)
            {
                var parts = continuations[column];
                next[column] = block.Cells[column] with { Runs = parts is not null && chunk < parts.Count ? parts[chunk] : [] };
            }

            blocks.Add(block with { Cells = next, IsContinuation = true });
        }
    }

    private static void ReadInlines(ContainerInline container, MarkdownRunChunks runs, CancellationToken cancellationToken,
        bool taskMarkerInGutter = false)
    {
        var parents = new Stack<(Inline? Next, MarkdownTextStyle Style, Uri? Link)>();
        Inline? node = container.FirstChild;
        if (taskMarkerInGutter)
        {
            node = node!.NextSibling;
            if (node is LiteralInline first)
            {
                runs.Append(first.Content.AsSpan().TrimStart(' '), MarkdownTextStyle.None);
                node = first.NextSibling;
            }
        }

        var style = MarkdownTextStyle.None;
        Uri? link = null;

        while (node is not null || parents.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node is null)
            {
                (node, style, link) = parents.Pop();
                continue;
            }

            if (node is ContainerInline nested)
            {
                parents.Push((node.NextSibling, style, link));
                if (nested is EmphasisInline emphasis)
                {
                    style |= GetStyle(emphasis);
                }
                else if (nested is LinkInline markdownLink && !markdownLink.IsImage)
                {
                    link = GetLink(markdownLink.Url);
                }

                node = nested.FirstChild;
                continue;
            }

            AppendInline(node, runs, style, link);
            node = node.NextSibling;
        }
    }

    private static void AppendInline(Inline node, MarkdownRunChunks runs, MarkdownTextStyle style, Uri? link)
    {
        switch (node)
        {
            case LiteralInline literal:
                runs.Append(literal.Content.AsSpan(), style, link);
                break;
            case CodeInline code:
                runs.Append(code.Content, style | MarkdownTextStyle.Code, link);
                break;
            case LineBreakInline lineBreak:
                runs.Append(lineBreak.IsHard ? "\n" : " ", style, link);
                break;
            case HtmlEntityInline entity:
                runs.Append(entity.Transcoded.AsSpan(), style, link);
                break;
            case AutolinkInline autoLink:
                var uri = GetLink(autoLink.IsEmail ? "mailto:" + autoLink.Url : autoLink.Url);
                runs.Append(autoLink.Url, style, uri);
                break;
            case TaskList task:
                runs.Append(task.Checked ? "☑" : "☐", style, link);
                break;
        }
    }

    private static MarkdownTextStyle GetStyle(EmphasisInline emphasis) => emphasis.DelimiterChar switch
    {
        '*' or '_' => emphasis.DelimiterCount switch
        {
            1 => MarkdownTextStyle.Italic,
            2 => MarkdownTextStyle.Bold,
            _ => MarkdownTextStyle.Bold | MarkdownTextStyle.Italic
        },
        '~' when emphasis.DelimiterCount == 2 => MarkdownTextStyle.Strike,
        '~' => MarkdownTextStyle.Subscript,
        '^' => MarkdownTextStyle.Superscript,
        '+' => MarkdownTextStyle.Underline,
        _ => MarkdownTextStyle.None
    };

    private static Uri? GetLink(string? address)
    {
        return Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) &&
            uri.Scheme is "https" or "http" or "mailto" ? uri : null;
    }
}
