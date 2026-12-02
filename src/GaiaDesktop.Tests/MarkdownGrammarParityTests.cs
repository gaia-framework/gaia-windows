using GaiaDesktop.WinUI.Controls;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using Xunit;

namespace GaiaDesktop.Tests;

public sealed class MarkdownGrammarParityTests
{
    [Theory]
    [InlineData("bash", "git clone repo && custom-cli --flag='hello' | wc -l\n# done")]
    [InlineData("sh", "printf '%s\\n' \"$name\"\ncat <<'EOF'\r\n$literal\r\nEOF\n")]
    [InlineData("ts", "export const msg = `hello ${user.name ?? '🙂'}`;\r\n/* comment\r\ncontinued */ function ok<T>(n: T) { return /x+/gi.test(String(n)); }")]
    [InlineData("tsx", "const label = (p: {value: string}) => <span title={p.value}>{p.value}</span>;")]
    [InlineData("js", "function make(x) { return { a: `prefix ${x}`, b: 'a\\\\b' }; }")]
    [InlineData("cs", "/* first\nsecond */ public record Pair(string Key, int Value);")]
    [InlineData("html", "<style>.x { color: red; }</style><script>const name = \"hello\";</script>")]
    [InlineData("markdown", "# A heading\n\n**Text** with `code`\n\n```js\nconst n = 42;\n```")]
    public async Task CompactRangesMatchFullTextMateScopeStacks(string language, string source)
    {
        string id = MarkdownCodeTokenizer.GetLanguageId(language)!;
        var document = new MarkdownCodeSyntaxDocument(id, source.AsMemory());
        var actual = await document.GetSpansAsync(CancellationToken.None);

        // Exercise the package's normal JSON reader, eager dependency resolver and
        // full scope-stack API as a reference for the lightweight rendering path.
        var options = new ReferenceRegistryOptions();
        var grammar = new Registry(options).LoadGrammar(options.GetScopeByLanguageId(id));
        string normalized = source.ReplaceLineEndings("\n");
        var expected = new MarkdownSyntaxKind?[normalized.Length];
        var categories = new MarkdownGrammarRegistry();
        IStateStack? state = null;
        int offset = 0;
        foreach (string line in normalized.Split('\n'))
        {
            var result = grammar.TokenizeLine(line, state, TimeSpan.MaxValue);
            state = result.RuleStack;
            foreach (var token in result.Tokens)
            {
                MarkdownSyntaxKind? kind = null;
                foreach (string scope in token.Scopes)
                {
                    var rule = categories.ThemeMatch([scope])?.FirstOrDefault();
                    if (rule?.foreground > 0)
                    {
                        kind = (MarkdownSyntaxKind)(rule.foreground - 1);
                    }
                    else if (rule?.background > 0)
                    {
                        kind ??= MarkdownSyntaxKind.Punctuation;
                    }
                }

                int length = Math.Min(token.EndIndex, line.Length) - token.StartIndex;
                if (length > 0)
                {
                    Array.Fill(expected, kind, offset + token.StartIndex, length);
                }
            }
            offset += line.Length + 1;
        }

        var expectedSpans = new List<MarkdownSyntaxSpan>();
        for (int start = 0; start < expected.Length;)
        {
            int end = start + 1;
            while (end < expected.Length && expected[start] == expected[end])
            {
                end++;
            }
            if (expected[start] is { } kind)
            {
                expectedSpans.Add(new(start, end - start, kind));
            }
            start = end;
        }

        Assert.NotEmpty(expectedSpans);
        Assert.Equal(expectedSpans, actual);
    }

    private sealed class ReferenceRegistryOptions() : RegistryOptions(ThemeName.Dark), IRegistryOptions
    {
        IRawGrammar IRegistryOptions.GetGrammar(string scopeName)
        {
            if (scopeName != "source.shell")
            {
                return GetGrammar(scopeName);
            }
            using var stream = typeof(MarkdownGrammarParityTests).Assembly.GetManifestResourceStream("GaiaDesktop.Grammars.Shell")!;
            using var reader = new StreamReader(stream);
            return GrammarReader.ReadGrammarSync(reader);
        }
    }
}