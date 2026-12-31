using GaiaDesktop.WinUI.Controls;

namespace GaiaDesktop.Tests;

public sealed class MarkdownProjectionTests
{
    [Theory]
    [InlineData(63, "", "")]
    [InlineData(64, "> ", "> ")]
    [InlineData(65, "- ", "  ")]
    public void FenceCopyPreservesMixedEndingsAndDisplayUsesNormalizedOffsets(int count, string opener, string continuation)
    {
        var lines = Enumerable.Range(1, count).Select(i => $"let x = {i};" + (i % 2 == 0 ? "\r\n" : "\n")).ToArray();
        string body = string.Concat(lines);
        string source = opener + "```js\n" + string.Concat(lines.Select(line => continuation + line)) + continuation + "```";
        var blocks = MarkdownBlockParser.Parse(source, default);
        Assert.Equal(body, blocks[0].CodeHeader!.Body.ToString());
        Assert.Equal(count == 65 ? 2 : 1, blocks.Count);
        string normalized = body.ReplaceLineEndings("\n");
        foreach (var block in blocks)
        {
            string text = string.Concat(block.Runs.Select(run => run.Text));
            Assert.Equal(text, normalized.Substring(block.Syntax!.Offset, text.Length));
        }
    }

    [Theory]
    [InlineData("```md", "```", "```")]
    [InlineData("````markdown", "```", "````")]
    [InlineData("~~~md", "```", "~~~")]
    public void OnlyUnambiguousWrapperLinesAreBlanked(string opener, string inner, string closer)
    {
        string body = $"\r\n1. Steps\r\n   - Next\r\n     {inner}js\r\n     42\r\n     {inner}\r\n";
        string source = opener + body + closer;
        Assert.Equal(new string(' ', opener.Length) + body + new string(' ', closer.Length), MarkdownChatDocument.Project(source, default));
        string incomplete = opener + body;
        Assert.Same(incomplete, MarkdownChatDocument.Project(incomplete, default));
    }
}
