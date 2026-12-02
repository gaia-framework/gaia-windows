using GaiaDesktop.WinUI.Controls;
using Xunit;

namespace GaiaDesktop.Tests;

public sealed class MarkdownCodeTokenizerTests
{
    [Theory]
    [InlineData("bash", "git clone sample && npm install", "git", "Function")]
    [InlineData("sh", "git clone sample && npm install", "npm", "Function")]
    [InlineData("shell", "cd example", "cd", "Function")]
    [InlineData("bash", "custom-cli --version", "custom-cli", "Function")]
    [InlineData("typescript", "const label: string = \"hello\";", "string", "Type")]
    [InlineData("js", "function hello() { return 42; }", "hello", "Function")]
    [InlineData("C#", "public record Box(int Value);", "Box", "Type")]
    [InlineData("json", "{\"emoji\": \"🙂\", \"value\": 42}", "42", "Number")]
    [InlineData("ps1", "# comment", "# comment", "Comment")]
    [InlineData("golang", "// hello", "// hello", "Comment")]
    [InlineData("md", "# A heading", "A heading", "Keyword")]
    public async Task KnownFencesUseGrammarScopes(string language, string source, string term, string expectedKind)
    {
        var block = Assert.Single(ParseFence(language, source));
        var syntax = Assert.IsType<MarkdownChunkSyntax>(block.Syntax);
        var spans = await syntax.Document.GetSpansAsync(CancellationToken.None);
        AssertScope(spans, source, term, Enum.Parse<MarkdownSyntaxKind>(expectedKind));
    }

    [Fact]
    public async Task NormalizedUtf16RangesPreserveLexicalStateAcrossBothChunkBoundaries()
    {
        // The first physical chunk boundary cuts through the comment by character count.
        // Later, the 64-line boundary omits a displayed newline between two native blocks.
        string content = string.Join("\r\n", Enumerable.Range(0, 140).Select(i => i switch
        {
            0 => "/*",
            130 => "*/",
            131 => "let value = \"🙂\"; let result = 827;",
            _ => $"comment {i:D3} {new string('x', 90)}"
        }));
        var blocks = ParseFence("ts", content);
        Assert.True(blocks.Count >= 5);
        var document = blocks[0].Syntax!.Document;
        string normalized = content.ReplaceLineEndings("\n");
        var requests = blocks.Select(block => block.Syntax!.Document.GetSpansAsync(CancellationToken.None)).ToArray();
        var results = await Task.WhenAll(requests);
        var spans = results[0];
        Assert.All(results, result => Assert.Same(spans, result));
        Assert.All(blocks, block =>
        {
            var syntax = Assert.IsType<MarkdownChunkSyntax>(block.Syntax);
            Assert.Same(document, syntax.Document);
            string text = string.Concat(block.Runs.Select(run => run.Text));
            Assert.Equal(text, normalized.Substring(syntax.Offset, text.Length));
        });
        int end = 0;
        foreach (var span in spans)
        {
            Assert.InRange(span.Start, end, normalized.Length - span.Length);
            Assert.True(span.Length > 0);
            end = span.Start + span.Length;
        }

        AssertScope(spans, normalized, "comment 064", MarkdownSyntaxKind.Comment);
        AssertScope(spans, normalized, "comment 129", MarkdownSyntaxKind.Comment);
        AssertScope(spans, normalized, "827", MarkdownSyntaxKind.Number);
        Assert.Equal(content + "\r\n", blocks[0].CodeHeader!.Body.ToString());
    }

    [Theory]
    [InlineData("not-a-language")]
    [InlineData("plaintext")]
    [InlineData("")]
    public void UnknownAndPlainFencesKeepOnlyTheSource(string language)
    {
        var block = Assert.Single(ParseFence(language, "git status"));
        Assert.Null(block.Syntax);
        Assert.Equal("git status\r\n", block.CodeHeader!.Body.ToString());
    }

    [Fact]
    public void OversizedSourcesRemainSelectableAndCopyableWithoutGrammarWork()
    {
        var cases = new[]
        {
            new string('x', MarkdownCodeTokenizer.MaxLineLength + 1),
            string.Join('\n', Enumerable.Repeat("echo ok", MarkdownCodeTokenizer.MaxLines + 1)),
            string.Join('\n', Enumerable.Repeat(new string('x', 512), 130))
        };

        foreach (string content in cases)
        {
            var blocks = ParseFence("bash", content);
            Assert.All(blocks, block => Assert.Null(block.Syntax));
            Assert.Equal(content + "\r\n", blocks[0].CodeHeader!.Body.ToString());
        }
    }

    [Fact]
    public async Task CanceledConsumerDoesNotPoisonTheSharedFence()
    {
        var document = Assert.Single(ParseFence("bash", "npm install")).Syntax!.Document;
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => document.GetSpansAsync(canceled.Token));
        var spans = await document.GetSpansAsync(CancellationToken.None);
        AssertScope(spans, "npm install", "npm", MarkdownSyntaxKind.Function);
        Assert.Same(spans, await document.GetSpansAsync(CancellationToken.None));
    }

    private static IReadOnlyList<MarkdownDisplayBlock> ParseFence(string language, string code) =>
        MarkdownBlockParser.Parse($"```{language}\r\n{code}\r\n```", CancellationToken.None);

    private static void AssertScope(IReadOnlyList<MarkdownSyntaxSpan> spans, string source, string term, MarkdownSyntaxKind kind)
    {
        int position = source.IndexOf(term, StringComparison.Ordinal);
        Assert.Contains(spans, span => span.Kind == kind && span.Start <= position && span.Start + span.Length >= position + term.Length);
    }
}