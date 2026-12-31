using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using GaiaDesktop.WinUI.Controls;

namespace GaiaDesktop.Tests;

public sealed class MarkdownBlockParserTests
{
    [Fact]
    public void InlineStylesLinksEntitiesAndImagesPreserveTheirVisibleText()
    {
        const string source = """
            **before `git status` [*one*](https://example.com/#one)[two](https://example.com/#two)**
            ![diagram](https://example.com/image.png) &amp; <script> [file](file:///a)
            """;
        var paragraph = Assert.Single(Parse(source));
        Assert.Equal("before git status onetwo diagram & <script> file", Text(paragraph));
        var code = Assert.Single(paragraph.Runs, run => run.Text == "git status");
        Assert.Equal(MarkdownTextStyle.Bold | MarkdownTextStyle.Code, code.Style);
        var anchors = paragraph.Runs.Where(run => run.Link is not null).ToArray();
        Assert.Collection(anchors,
            first =>
            {
                Assert.Equal(MarkdownTextStyle.Bold | MarkdownTextStyle.Italic, first.Style);
                Assert.Equal("#one", first.Link!.Fragment);
            },
            second => Assert.Equal("#two", second.Link!.Fragment));
    }

    [Fact]
    public void LinksResolveAcrossBlocksAndMarkersBelongToTheCorrectListItem()
    {
        const string source = """
            > 3. [guide][ref]
            >    - **nested**
            > 4. next

            - [x] completed

            [ref]: https://example.com/guide
            """;
        var blocks = Parse(source);
        Assert.Collection(blocks,
            first =>
            {
                Assert.Equal("3.", first.ListMarker);
                Assert.Equal(1, first.QuoteDepth);
                Assert.Equal("https://example.com/guide", Assert.Single(first.Runs).Link!.AbsoluteUri);
            },
            nested =>
            {
                Assert.Equal(2, nested.ListDepth);
                Assert.Equal("•", nested.ListMarker);
                Assert.Equal(MarkdownTextStyle.Bold, Assert.Single(nested.Runs).Style);
            },
            next => Assert.Equal("4.", next.ListMarker),
            task =>
            {
                Assert.Equal("☑", task.ListMarker);
                Assert.Equal("completed", Text(task));
            });
    }

    [Fact]
    public void CSharpFencesRetainIndentationAndBlankLinesWithoutRenderingSpareCapacity()
    {
        const string source = """
            ```csharp
                first

                last
            ```
            """;
        var code = Assert.Single(Parse(source));
        Assert.Equal(MarkdownBlockKind.Code, code.Kind);
        Assert.Equal("csharp", code.CodeHeader?.Language);
        Assert.Equal("    first\n\n    last", Text(code));

        var longCode = Parse("```\n" + string.Concat(Enumerable.Repeat("x\n", 4000)));
        Assert.Equal(63, longCode.Count);
        Assert.All(longCode, block => Assert.InRange(Text(block).Count(character => character == '\n') + 1, 1, 64));
        Assert.Equal(string.Join('\n', Enumerable.Repeat("x", 4000)), string.Join('\n', longCode.Select(Text)));
    }

    [Fact]
    public void TablesRetainColumnAlignmentAndBoundTheNumberOfRealizedCellsPerRow()
    {
        string header = string.Join('|', Enumerable.Range(0, 25).Select(i => $"H{i}"));
        string separator = string.Join('|', Enumerable.Repeat("---:", 25));
        string values = string.Join('|', Enumerable.Range(0, 25).Select(i => $"**{i}**"));
        var rows = Parse($"|{header}|\n|{separator}|\n|{values}|");
        Assert.Equal(6, rows.Count);
        var bands = rows.Select(row => Assert.IsType<MarkdownTableRowBlock>(row).Band).ToArray();
        Assert.Same(bands[0], bands[1]);
        Assert.Same(bands[2], bands[3]);
        Assert.Same(bands[4], bands[5]);
        Assert.Equal(3, bands.Distinct().Count());
        Assert.All(rows, row => Assert.InRange(row.Cells.Count, 1, 12));
        var headers = rows.Where(row => row.IsHeader).SelectMany(row => row.Cells);
        var body = rows.Where(row => !row.IsHeader).SelectMany(row => row.Cells).ToList();
        Assert.Equal(Enumerable.Range(0, 25).Select(i => $"H{i}"), headers.Select(cell => Assert.Single(cell.Runs).Text));
        Assert.Equal(Enumerable.Range(0, 25).Select(i => i.ToString(CultureInfo.InvariantCulture)),
            body.Select(cell => Assert.Single(cell.Runs).Text));
        Assert.Equal(headers.Select(cell => Assert.Single(cell.Runs).Text), body.Select(cell => cell.Header));
        Assert.All(body, cell =>
        {
            Assert.Equal(MarkdownCellAlignment.Right, cell.Alignment);
            Assert.Equal(MarkdownTextStyle.Bold, Assert.Single(cell.Runs).Style);
        });
    }

    [Fact]
    public void QuotedListTableKeepsHeadersAndAlignmentOnSecondBandContinuations()
    {
        var prefix = string.Concat(Enumerable.Repeat("A|", 12));
        var columns = string.Concat(Enumerable.Repeat("---|", 12));
        var text = new string('界', MarkdownRunChunks.MaxCharacters + 1);
        var rows = Parse($"> - |{prefix}**Part** 数|End|\n>   |{columns}:---:|---:|\n>   |{prefix}**{text}**|last|");

        Assert.Equal(5, rows.Count);
        var band = Assert.IsType<MarkdownTableRowBlock>(rows[2]).Band;
        Assert.NotSame(Assert.IsType<MarkdownTableRowBlock>(rows[0]).Band, band);
        Assert.All(rows.Skip(2), row =>
        {
            Assert.Same(band, Assert.IsType<MarkdownTableRowBlock>(row).Band);
            Assert.Equal(1, row.ListDepth);
            Assert.Equal(1, row.QuoteDepth);
            Assert.Equal(MarkdownCellAlignment.Center, row.Cells[0].Alignment);
            Assert.Equal(MarkdownCellAlignment.Right, row.Cells[1].Alignment);
        });
        Assert.True(rows[4].IsContinuation);
        Assert.Equal("Part 数", rows[4].Cells[0].Header);
        Assert.Equal("End", rows[4].Cells[1].Header);
        Assert.Empty(rows[4].Cells[1].Runs);
        Assert.Equal(text, string.Concat(rows.Skip(3).SelectMany(row => row.Cells[0].Runs).Select(run => run.Text)));
    }

    [Fact]
    public void OversizedCellFlowsAcrossMatchingColumnsAndOrdinaryTablesScaleByRow()
    {
        string source = new('x', 10000);
        var rows = Parse($"|a|b|\n|---|---|\n|{source}|last|");
        Assert.Equal(4, rows.Count);
        var band = Assert.IsType<MarkdownTableRowBlock>(rows[0]).Band;
        Assert.All(rows, row => Assert.Same(band, Assert.IsType<MarkdownTableRowBlock>(row).Band));
        Assert.Equal(source, string.Concat(rows.Skip(1).SelectMany(row => row.Cells[0].Runs).Select(run => run.Text)));
        Assert.Equal("last", Assert.Single(rows[1].Cells[1].Runs).Text);
        Assert.All(rows.Skip(2), row =>
        {
            Assert.True(row.IsContinuation);
            Assert.Empty(row.Cells[1].Runs);
        });

        var large = Parse("|a|b|c|\n|---|---|---|\n" + string.Concat(Enumerable.Repeat("|1|2|3|\n", 5000)));
        Assert.Equal(5001, large.Count);
        Assert.All(large, row => Assert.Equal(3, row.Cells.Count));
    }

    [Fact]
    public void TripleMarkdownFenceClosesAtTheFirstTripleBacktickClosingLine()
    {
        const string source = "```markdown\n# Install\n\n```bash\nnpm install\n```\n\n## Usage\nRun the app.\n```";

        Assert.Collection(Parse(source),
            code =>
            {
                Assert.Equal(MarkdownBlockKind.Code, code.Kind);
                Assert.Equal("markdown", code.CodeHeader?.Language);
                Assert.Equal("# Install\n\n```bash\nnpm install\n", code.CodeHeader?.Body.ToString());
            },
            heading =>
            {
                Assert.Equal(2, heading.HeadingLevel);
                Assert.Equal("Usage", Text(heading));
            },
            paragraph => Assert.Equal("Run the app.", Text(paragraph)),
            emptyFence => Assert.Equal(string.Empty, emptyFence.CodeHeader?.Body.ToString()));
    }

    [Fact]
    public void FourBacktickMarkdownFenceCopiesTheEntireExampleIncludingTheNestedBashFence()
    {
        const string body = "# Install\n\n```bash\nnpm install\n```\n\n## Usage\nRun the app.\n";
        var block = Assert.Single(Parse("````markdown\n" + body + "````"));

        Assert.Equal(MarkdownBlockKind.Code, block.Kind);
        Assert.Equal("markdown", block.CodeHeader?.Language);
        Assert.Equal(body, block.CodeHeader?.Body.ToString());
        Assert.Equal(body[..^1], Text(block));
    }

    [Fact]
    public void ContiguousCodeBodyReferencesTheBoundSourceAtTheExactRange()
    {
        const string prefix = "Before.\r\n\r\n~~~markdown\r\n";
        const string body = "\r\n  content \r\nlast\n";
        string markdown = prefix + body + "~~~\n\nAfter.";
        var block = Assert.Single(Parse(markdown), block => block.Kind == MarkdownBlockKind.Code);

        var memory = Assert.IsType<MarkdownCodeHeader>(block.CodeHeader).Body;
        Assert.True(MemoryMarshal.TryGetString(memory, out string? backing, out int start, out int length));
        Assert.Same(markdown, backing);
        Assert.Equal(prefix.Length, start);
        Assert.Equal(body.Length, length);
        Assert.Equal(body, memory.ToString());
    }

    [Fact]
    public void NoncontiguousCodeBodyExcludesNestedListAndQuotePrefixes()
    {
        const string markdown = "> - ~~~text\r\n>     first\r\n>     second\n>   ~~~";
        var block = Assert.Single(Parse(markdown));
        var memory = Assert.IsType<MarkdownCodeHeader>(block.CodeHeader).Body;
        Assert.True(MemoryMarshal.TryGetString(memory, out string? backing, out _, out _));
        Assert.NotSame(markdown, backing);
        Assert.Equal("  first\r\n  second\n", memory.ToString());
    }

    [Theory]
    [InlineData("~~~csharp\r\n  int x = 2;  \r\n\t\r\n~~~", "  int x = 2;  \r\n\t\r\n")]
    [InlineData("~~~\n~~~", "")]
    [InlineData("~~~\n\n~~~", "\n")]
    [InlineData("~~~custom\nno trailing terminator", "no trailing terminator")]
    [InlineData("~~~\rone\rtwo\nthree\r\n~~~", "one\rtwo\nthree\r\n")]
    [InlineData("> ~~~js\r\n>   nested\r\n> ~~~", "  nested\r\n")]
    [InlineData("    indented\n      value", "indented\n  value")]
    public void CodeCopyPreservesTheLogicalBodyAndOriginalLineEndings(string markdown, string expected)
    {
        var block = Assert.Single(Parse(markdown));
        Assert.Equal(expected, block.CodeHeader?.Body.ToString());
        Assert.True(block.IsLastCodeChunk);
    }

    [Fact]
    public void FirstChunkCopiesTheEntireCodeBlockWithoutRealizingContinuations()
    {
        string body = string.Concat(Enumerable.Repeat("    longLine();\r\n", 1000)) + new string('x', 8200) + "\n";
        var blocks = Parse("~~~csharp\n" + body + "~~~\n\na paragraph");
        var code = blocks.Where(block => block.Kind == MarkdownBlockKind.Code).ToArray();
        Assert.True(code.Length > 16);
        Assert.Equal(body, code[0].CodeHeader?.Body.ToString());
        Assert.All(code.Skip(1), block => Assert.Null(block.CodeHeader));
        Assert.Same(code[^1], Assert.Single(blocks, block => block.IsLastCodeChunk));
        Assert.Null(blocks[^1].CodeHeader);
    }

    [Theory]
    [InlineData(417)]
    [InlineData(912)]
    public void ChunkBoundariesPreserveEveryCharacterAndGrapheme(int seed)
    {
        string[] pieces = ["e\u0301", "👩‍👩‍👧", "🇨🇦", "漢字", "a", " "];
        var random = new Random(seed);
        var builder = new StringBuilder("start");
        for (int i = 0; i < 16000; i++)
        {
            builder.Append(pieces[random.Next(pieces.Length)]);
        }
        builder.Append("end");

        string source = builder.ToString();
        var starts = StringInfo.ParseCombiningCharacters(source).ToHashSet();
        var blocks = Parse(source);
        Assert.Equal(source, string.Concat(blocks.Select(Text)));
        int offset = 0;
        foreach (var block in blocks)
        {
            Assert.Contains(offset, starts);
            int length = Text(block).Length;
            Assert.InRange(length, 1, 4096);
            offset += length;
        }
    }

    [Fact]
    public void InlineBreaksAndAutolinksRestoreTheSurroundingStyle()
    {
        var paragraph = Assert.Single(Parse("**one\ntwo  \n<person@example.com>** [plain](file:///tmp/file.txt)"));

        Assert.Equal("one two\nperson@example.com plain", Text(paragraph));
        var email = Assert.Single(paragraph.Runs, run => run.Link != null);
        Assert.Equal(MarkdownTextStyle.Bold, email.Style);
        Assert.Equal("mailto:person@example.com", email.Link!.AbsoluteUri);
        Assert.Equal(MarkdownTextStyle.None, paragraph.Runs[^1].Style);
    }

    [Fact]
    public void OversizedGraphemeGetsItsOwnChunkBetweenStyledRuns()
    {
        var chunks = new MarkdownRunChunks(default);
        string grapheme = "e" + new string('\u0301', MarkdownRunChunks.MaxCharacters);
        chunks.Append("before", MarkdownTextStyle.Bold);
        chunks.Append(grapheme + "after", MarkdownTextStyle.Bold);

        Assert.Collection(chunks.Finish(),
            first => Assert.Equal("before", Assert.Single(first).Text),
            middle => Assert.Equal(grapheme, Assert.Single(middle).Text),
            last => Assert.Equal("after", Assert.Single(last).Text));
    }

    [Fact]
    public void AtRunLimitOnlyTheSameLinkInstanceCanContinueTheLastRun()
    {
        var chunks = new MarkdownRunChunks(default);
        const string address = "https://example.com/same";
        for (int i = 0; i < 127; i++)
        {
            chunks.Append("x", MarkdownTextStyle.None, new Uri(address));
        }

        var link = new Uri(address);
        chunks.Append("a", MarkdownTextStyle.None, link);
        chunks.Append("b", MarkdownTextStyle.None, link);
        chunks.Append("c", MarkdownTextStyle.None, new Uri(address));

        var result = chunks.Finish();
        Assert.Equal(2, result.Count);
        Assert.Equal(128, result[0].Count);
        Assert.Same(link, result[0][^1].Link);
        Assert.Equal("ab", result[0][^1].Text);
        Assert.Equal("c", Assert.Single(result[1]).Text);
    }

    [Fact]
    public void EveryPrefixOfAMixedMarkdownReplyCanBeParsed()
    {
        const string reply = """
            # Reply

            Here is **nested _style_** with [a link](https://example.com/a "title").
            > - [x] completed
            > - pending

            | name | value |
            |---|---|
            | command | `dotnet build` |

            ```csharp
            var text = "Hello";
            ```
            """;
        for (int length = 0; length <= reply.Length; length++)
        {
            _ = Parse(reply[..length]);
        }

        var incomplete = Assert.Single(Parse("```cs\nstill typing"));
        Assert.Equal(MarkdownBlockKind.Code, incomplete.Kind);
        Assert.Equal("still typing", Text(incomplete));
    }

    [Fact]
    public void CancelledParseNeverPublishesEvenAnEmptyDocument()
    {
        Assert.Throws<OperationCanceledException>(() => MarkdownBlockParser.Parse("", new CancellationToken(canceled: true)));
    }

    private static IReadOnlyList<MarkdownDisplayBlock> Parse(string text) => MarkdownBlockParser.Parse(text, default);

    private static string Text(MarkdownDisplayBlock block) => string.Concat(block.Runs.Select(run => run.Text));
}
