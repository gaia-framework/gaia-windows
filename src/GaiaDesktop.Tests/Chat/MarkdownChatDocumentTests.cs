using GaiaDesktop.WinUI.Controls;

namespace GaiaDesktop.Tests;

public sealed class MarkdownChatDocumentTests
{
    [Fact]
    public void ChatPresentsAnInstallGuideWithPreambleTwoBashSamplesAndSuffix()
    {
        const string reply = """
            Here is your guide.

            ```markdown
            # Quick start

            1. Install the tool:

               ```bash
               npm install gaia
               ```

            2. Start it:

               ```bash
               gaia start
               ```

            ## Navigation

            Visit [the dashboard](https://example.com).
            ```

            Ask for more details.
            """;
        var strict = MarkdownBlockParser.Parse(reply, default);
        Assert.Equal("markdown", strict[1].CodeHeader?.Language);

        var blocks = MarkdownBlockParser.Parse(reply, default, renderNestedMarkdown: true);
        Assert.Equal("Here is your guide.", Text(blocks[0]));
        Assert.Equal("Ask for more details.", Text(blocks[^1]));
        Assert.Equal(["Quick start", "Navigation"], blocks.Where(block => block.HeadingLevel > 0).Select(Text));
        var commands = blocks.Where(block => block.Kind == MarkdownBlockKind.Code).ToArray();
        Assert.Equal(2, commands.Length);
        Assert.All(commands, code =>
        {
            Assert.Equal("bash", code.CodeHeader?.Language);
            Assert.Equal(1, code.ListDepth);
        });
        Assert.Equal(["npm install gaia\n", "gaia start\n"],
            commands.Select(block => block.CodeHeader!.Body.ToString().ReplaceLineEndings("\n")));
    }

    [Theory]
    [InlineData("````MD", "````", "```bash", "```")]
    [InlineData("~~~markdown", "~~~", "```bash", "```")]
    [InlineData("~~~~markdown", "~~~~", "~~~", "~~~")]
    [InlineData("````markdown", "````", "```", "```")]
    [InlineData("```md", "```", "   ```", "   ```")]
    public void DistinctOrListIndentedSubfencesCanHaveAnOptionalLanguage(
        string opening, string closing, string sampleOpen, string sampleClose)
    {
        bool isListItem = sampleOpen.StartsWith(' ');
        string content = isListItem ? "1. Run this:\r\n\r\n" : "# Guide\r\n\r\n";
        string command = isListItem ? "   cmd  " : "cmd  ";
        string reply = $"{opening}\r\n{content}{sampleOpen}\r\n{command}\r\n{sampleClose}\r\n\r\nAfter.\r\n{closing}";
        var blocks = MarkdownBlockParser.Parse(reply, default, renderNestedMarkdown: true);
        var code = Assert.Single(blocks, block => block.Kind == MarkdownBlockKind.Code);
        Assert.Equal("cmd  \r\n", code.CodeHeader!.Body.ToString());
        Assert.Equal("After.", Text(blocks[^1]));
    }

    [Theory]
    [InlineData("```markdown\n# Literal example\n- a\n```")]
    [InlineData("```bash\necho markdown\n```")]
    [InlineData("```markdown\n# Literal\n```\n\n```bash\nls\n```")]
    [InlineData("```markdown\n# Guide\n```bash\nls\n```")]
    [InlineData("```markdown\n# Guide\n```bash\nls")]
    [InlineData("~~~~text\n```markdown\n# Guide\n```bash\nls\n```\n```\n~~~~")]
    [InlineData("```md\n# Guide\n```bash\nls\n```\nSome separate prose.\n```\nunrelated()\n```")]
    [InlineData("```md\n# Guide\n```\nls\n```\n```")]
    [InlineData("```md\nliteral text\n```bash\nls\n```\nSeparate prose.\n```")]
    public void ReturnsTheSameSourceForOrdinaryIncompleteOrAmbiguousFences(string reply)
    {
        Assert.Same(reply, MarkdownChatDocument.Project(reply, default));
    }

    [Fact]
    public void OrdinaryFencesSurroundingAWrapperKeepTheirCodeAndLineEndings()
    {
        const string reply = "```sh\nfirst\n```\n\n```markdown\n# Heading\n\n```bash\ninside\n```\n\n## Next\n```\n\n```csharp\r\n  last();  \r\n```";
        var blocks = MarkdownBlockParser.Parse(reply, default, renderNestedMarkdown: true);
        Assert.Equal(["first\n", "inside\n", "  last();  \r\n"],
            blocks.Where(block => block.Kind == MarkdownBlockKind.Code).Select(block => block.CodeHeader!.Body.ToString()));
    }

    [Theory]
    [InlineData("````MD", "````", "An example.\n\n")]
    [InlineData("~~~md", "~~~", "")]
    [InlineData("```markdown", "```", "This prose-only wrapper has two adjacent closing fences.\n\n")]
    public void CompleteUnambiguousWrappersMayContainOnlyProseAndCode(string open, string close, string intro)
    {
        string source = $"{open}\n{intro}```bash\nls -a\n```\n{close}";
        var blocks = MarkdownBlockParser.Parse(source, default, renderNestedMarkdown: true);
        var code = Assert.Single(blocks, block => block.Kind == MarkdownBlockKind.Code);
        Assert.Equal("bash", code.CodeHeader?.Language);
        Assert.Equal("ls -a\n", code.CodeHeader?.Body.ToString());
    }

    [Fact]
    public void MultiDigitListMarkerKeepsItsFourSpaceIndentedBashFence()
    {
        const string source = "```markdown\n10. Run the tool:\n\n    ```bash\n    gaia run\n    ```\n\nNext.\n```";
        var blocks = MarkdownBlockParser.Parse(source, default, renderNestedMarkdown: true);
        Assert.Equal("10.", blocks[0].ListMarker);
        var code = Assert.Single(blocks, block => block.Kind == MarkdownBlockKind.Code);
        Assert.Equal(1, code.ListDepth);
        Assert.Equal("gaia run\n", code.CodeHeader?.Body.ToString());
    }

    [Theory]
    [InlineData("````markdown", "````", "```", "", 2, 0)]
    [InlineData("~~~md", "~~~", "```", "", 1, 3)]
    [InlineData("~~~~md", "~~~~", "~~~", "10. Example:\n\n", 7, 4)]
    public void DistinctSampleAllowsMetadataAndIndependentClosingIndentation(
        string open, string close, string marker, string before, int openingIndent, int closingIndent)
    {
        string indent = new(' ', openingIndent);
        string body = $"{before}{indent}{marker}ts title=\"a.ts\"\n{indent}const value = 1;  \n{new string(' ', closingIndent)}{marker}\n";
        string source = $"{open}\n{body}{close}";
        var strict = Assert.Single(MarkdownBlockParser.Parse(source, default));
        Assert.Equal(body, strict.CodeHeader?.Body.ToString());

        var chat = MarkdownBlockParser.Parse(source, default, renderNestedMarkdown: true);
        var code = Assert.Single(chat, block => block.Kind == MarkdownBlockKind.Code);
        Assert.Equal("ts", code.CodeHeader?.Language);
        Assert.Equal("const value = 1;  \n", code.CodeHeader?.Body.ToString());
        Assert.Equal(before.Length == 0 ? 0 : 1, code.ListDepth);
    }

    [Fact]
    public void SimpleMarkdownSourceExampleRemainsOneCopyableBlockInChat()
    {
        const string body = "# Title\n\n    indented example\n\n- item\n";
        const string source = "````markdown\n" + body + "````";
        var block = Assert.Single(MarkdownBlockParser.Parse(source, default, renderNestedMarkdown: true));
        Assert.Equal("markdown", block.CodeHeader?.Language);
        Assert.Equal(body, block.CodeHeader?.Body.ToString());
    }


    private static string Text(MarkdownDisplayBlock block) => string.Concat(block.Runs.Select(run => run.Text));
}
