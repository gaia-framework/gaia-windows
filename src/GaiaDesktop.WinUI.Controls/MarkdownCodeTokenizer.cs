using System.Diagnostics;
using TextMateSharp.Grammars;

namespace GaiaDesktop.WinUI.Controls;

internal enum MarkdownSyntaxKind
{
    Keyword,
    String,
    Comment,
    Number,
    Type,
    Function,
    Variable,
    Operator,
    Punctuation,
    Constant,
    Property
}

internal readonly record struct MarkdownSyntaxSpan(int Start, int Length, MarkdownSyntaxKind Kind);

/// <summary>Shares one lazily computed set of normalized UTF-16 ranges across a fence's virtualized chunks.</summary>
internal sealed class MarkdownCodeSyntaxDocument(string languageId, ReadOnlyMemory<char> body)
{
    private SemaphoreSlim? _gate;
    private IReadOnlyList<MarkdownSyntaxSpan>? _spans;

    internal async Task<IReadOnlyList<MarkdownSyntaxSpan>> GetSpansAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _spans) is { } cached)
        {
            return cached;
        }

        var gate = LazyInitializer.EnsureInitialized(ref _gate, static () => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_spans is null)
            {
                var spans = await MarkdownCodeTokenizer.TokenizeAsync(languageId, body, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                Volatile.Write(ref _spans, spans);
            }

            return _spans;
        }
        finally
        {
            gate.Release();
        }
    }
}

internal static class MarkdownCodeTokenizer
{
    internal const int MaxCharacters = 64 * 1024;
    internal const int MaxLines = 2048;
    internal const int MaxLineLength = 4096;
    private const int MaxSpans = 8192;
    private static readonly TimeSpan LineBudget = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan DocumentBudget = TimeSpan.FromSeconds(2);

    // TextMate's registry and compiled grammars share mutable state. Keep all access
    // on one worker at a time, including cold grammar loads, away from the UI thread.
    private static readonly SemaphoreSlim Worker = new(1, 1);
    private static readonly Dictionary<string, IGrammar?> Grammars = new(StringComparer.Ordinal);
    private static MarkdownGrammarRegistry? _registry;

    internal static string? GetLanguageId(string? info)
    {
        if (info is null || info.Length is 0 or > 32)
        {
            return null;
        }

        return ResolveLanguageAlias(info.ToLowerInvariant());
    }

    private static string? ResolveLanguageAlias(string alias)
    {
        return alias switch
        {
            "bash" or "sh" or "shell" or "shellscript" or "zsh" => "shellscript",
            "ts" or "typescript" => "typescript",
            "tsx" => "typescriptreact",
            "js" or "javascript" or "mjs" or "cjs" => "javascript",
            "jsx" => "javascriptreact",
            "cs" or "c#" or "csharp" => "csharp",
            "ps" or "ps1" or "pwsh" or "powershell" => "powershell",
            "py" or "python" => "python",
            "yml" or "yaml" => "yaml",
            "go" or "golang" => "go",
            "md" or "markdown" => "markdown",
            "rs" or "rust" => "rust",
            "rb" or "ruby" => "ruby",
            "c++" or "cpp" => "cpp",
            "json" or "jsonc" or "xml" or "html" or "css" or "scss" or "sql" or "c" or "java" or "php" or "diff" => alias,
            _ => null
        };
    }

    internal static async Task<IReadOnlyList<MarkdownSyntaxSpan>> TokenizeAsync(string languageId, ReadOnlyMemory<char> body,
        CancellationToken cancellationToken)
    {
        await Worker.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Tokenize(languageId, body, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            // Syntax coloring is optional. A missing native runtime or an unsupported
            // grammar must still leave the full, selectable source in the presenter.
            Debug.WriteLine($"Markdown syntax highlighting failed for {languageId}: {error}");
            return [];
        }
        finally
        {
            Worker.Release();
        }
    }

    private static MarkdownSyntaxSpan[] Tokenize(string languageId, ReadOnlyMemory<char> body, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Grammars.TryGetValue(languageId, out var grammar))
        {
            _registry ??= new MarkdownGrammarRegistry();
            grammar = _registry.LoadLanguage(languageId);
            // Grammar compilation is lazy and can exceed a normal line budget.
            // Warm it using an empty line before timing any user-provided text.
            grammar?.TokenizeLine2(ReadOnlyMemory<char>.Empty);
            Grammars.Add(languageId, grammar);
        }

        if (grammar is null)
        {
            return [];
        }

        long started = Stopwatch.GetTimestamp();
        var spans = new List<MarkdownSyntaxSpan>();
        IStateStack? state = null;
        int offset = 0;
        while (!body.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int end = body.Span.IndexOfAny('\r', '\n');
            var line = end < 0 ? body : body[..end];
            long lineStarted = Stopwatch.GetTimestamp();
            var result = grammar.TokenizeLine2(line, state, LineBudget);
            if (Stopwatch.GetElapsedTime(lineStarted) >= LineBudget || Stopwatch.GetElapsedTime(started) >= DocumentBudget)
            {
                return [];
            }

            state = result.RuleStack;
            if (!AppendSpans(result.Tokens, line.Length, offset, spans))
            {
                return [];
            }

            if (end < 0)
            {
                break;
            }

            int ending = body.Span[end] == '\r' && end + 1 < body.Length && body.Span[end + 1] == '\n' ? 2 : 1;
            body = body[(end + ending)..];
            offset += line.Length + 1;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return spans.ToArray();
    }

    // TextMate emits sorted pairs of UTF-16 line starts and inherited attributes.
    private static bool AppendSpans(int[] tokens, int lineLength, int offset, List<MarkdownSyntaxSpan> spans)
    {
        for (int i = 0; i < tokens.Length; i += 2)
        {
            int column = tokens[i];
            int next = i + 2 < tokens.Length ? Math.Min(tokens[i + 2], lineLength) : lineLength;
            var kind = MarkdownGrammarRegistry.DecodeKind(tokens[i + 1]);
            if (next <= column || kind is null)
            {
                continue;
            }

            int start = offset + column;
            int length = next - column;
            if (spans.Count > 0 && spans[^1] is var last && last.Kind == kind && last.Start + last.Length == start)
            {
                spans[^1] = last with { Length = last.Length + length };
            }
            else if (spans.Count < MaxSpans)
            {
                spans.Add(new(start, length, kind.Value));
            }
            else
            {
                return false;
            }
        }
        return true;
    }
}
