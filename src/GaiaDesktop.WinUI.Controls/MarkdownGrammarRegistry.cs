using System.Reflection;
using System.Text.Json;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars;
using TextMateSharp.Internal.Grammars.Parser;
using TextMateSharp.Internal.Types;
using TextMateSharp.Themes;

namespace GaiaDesktop.WinUI.Controls;

/// <summary>Resolves embedded TextMate grammars on demand and emits palette-independent syntax categories.</summary>
internal sealed class MarkdownGrammarRegistry : IGrammarRepository, IThemeProvider
{
    private const string EntityScope = "entity";

    // A compiled grammar owns its cloned rules. Share raw sources for embedded
    // languages without retaining another complete grammar graph after collection.
    private readonly Dictionary<string, WeakReference<IRawGrammar>> _sources = new(StringComparer.Ordinal);
    private static readonly ThemeTrieElementRule Default = new("", 0, null, FontStyle.None, 0, 0);
    private static readonly List<ThemeTrieElementRule>[] Rules = Enum.GetValues<MarkdownSyntaxKind>().Select(CreateRule).ToArray();

    private static List<ThemeTrieElementRule> CreateRule(MarkdownSyntaxKind kind)
    {
        int semantic = kind == MarkdownSyntaxKind.Punctuation ? 0 : (int)kind + 1;
        int punctuation = kind == MarkdownSyntaxKind.Punctuation ? 1 : 0;
        return [new ThemeTrieElementRule("", 0, null, FontStyle.NotSet, semantic, punctuation)];
    }

    private static class Catalog
    {
        private const string GrammarPrefix = "TextMateSharp.Grammars.Resources.Grammars.";
        private const string ManifestSuffix = "package.json";
        internal static readonly Assembly GrammarAssembly = typeof(RegistryOptions).Assembly;
        internal static readonly Dictionary<string, string> Resources = new(StringComparer.Ordinal);

        internal static readonly Dictionary<string, string> LanguageScopes = new(StringComparer.Ordinal);
        static Catalog()
        {
            foreach (string name in GrammarAssembly.GetManifestResourceNames())
            {
                if (!name.StartsWith(GrammarPrefix, StringComparison.Ordinal) || !name.EndsWith(ManifestSuffix, StringComparison.Ordinal))
                {
                    continue;
                }

                using var stream = GrammarAssembly.GetManifestResourceStream(name)!;
                using var package = JsonDocument.Parse(stream, new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip
                });
                if (!package.RootElement.GetProperty("contributes").TryGetProperty("grammars", out var grammars))
                {
                    continue;
                }

                string folder = name[..^ManifestSuffix.Length];
                foreach (var grammar in grammars.EnumerateArray())
                {
                    string scope = grammar.GetProperty("scopeName").GetString()!;
                    string path = grammar.GetProperty("path").GetString()!;
                    Resources.TryAdd(scope, folder + path.TrimStart('.', '/').Replace('/', '.'));
                    if (grammar.TryGetProperty("language", out var language))
                    {
                        LanguageScopes.TryAdd(language.GetString()!, scope);
                    }
                }
            }
        }
    }

    internal IGrammar? LoadLanguage(string languageId)
    {
        string? scope = languageId == "shellscript" ? "source.shell" : Catalog.LanguageScopes.GetValueOrDefault(languageId);
        if (scope is null || Lookup(scope) is not { } raw)
        {
            return null;
        }

        return new TextMateSharp.Internal.Grammars.Grammar(scope, raw, 0, null, null, null, this, this);
    }

    public IRawGrammar? Lookup(string scopeName)
    {
        if (_sources.TryGetValue(scopeName, out var source) && source.TryGetTarget(out var cached))
        {
            return cached;
        }

        // The package's older shell grammar leaves external commands unscoped.
        // The pinned VS Code shell grammar also recognizes arbitrary CLI names.
        using var stream = scopeName switch
        {
            "source.shell" => typeof(MarkdownGrammarRegistry).Assembly.GetManifestResourceStream("GaiaDesktop.Grammars.Shell"),
            _ when Catalog.Resources.TryGetValue(scopeName, out var resource) => Catalog.GrammarAssembly.GetManifestResourceStream(resource),
            _ => null
        };
        if (stream is null)
        {
            return null;
        }

        using var grammar = JsonDocument.Parse(stream, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
        var raw = (Raw)ReadGrammarValue(grammar.RootElement)!;
        _sources[scopeName] = new WeakReference<IRawGrammar>(raw);
        return raw;
    }

    // Materialize the grammar once. The package reader first constructs an entire
    // temporary string DOM and then translates it into this same Raw tree.
    private static object? ReadGrammarValue(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var rule = new Raw();
                foreach (var property in element.EnumerateObject())
                {
                    if (ReadGrammarValue(property.Value) is { } value)
                    {
                        rule[property.Name] = value;
                    }
                }
                return rule;
            case JsonValueKind.Array:
                var values = new List<object>(element.GetArrayLength());
                foreach (var item in element.EnumerateArray())
                {
                    if (ReadGrammarValue(item) is { } value)
                    {
                        values.Add(value);
                    }
                }
                return values;
            case JsonValueKind.String:
                return element.GetString();
            default:
                // The pinned TextMate grammar reader accepts strings, arrays and objects.
                return null;
        }
    }

    public ICollection<string>? Injections(string targetScope) => null;

    public ThemeTrieElementRule GetDefaults() => Default;

    public List<ThemeTrieElementRule>? ThemeMatch(IList<string> scopeNames) =>
        Classify(scopeNames[^1].AsSpan()) is { } kind ? Rules[(int)kind] : null;

    // Semantic scopes inherit the foreground slot. Punctuation inherits a separate
    // flag, so e.g. a string delimiter retains its parent string's color.
    internal static MarkdownSyntaxKind? DecodeKind(int attributes)
    {
        int kind = EncodedTokenAttributes.GetForeground(attributes);
        if (kind != 0)
        {
            return (MarkdownSyntaxKind)(kind - 1);
        }

        return EncodedTokenAttributes.GetBackground(attributes) != 0 ? MarkdownSyntaxKind.Punctuation : null;
    }

    private static MarkdownSyntaxKind? Classify(ReadOnlySpan<char> scope)
    {
        int dot = scope.IndexOf('.');
        if (dot < 0)
        {
            return null;
        }

        var detail = scope[(dot + 1)..];
        return scope[..dot] switch
        {
            "comment" => MarkdownSyntaxKind.Comment,
            "constant" when detail.StartsWith("numeric") => MarkdownSyntaxKind.Number,
            "constant" => MarkdownSyntaxKind.Constant,
            "keyword" when detail.StartsWith("operator") => MarkdownSyntaxKind.Operator,
            "keyword" when detail.StartsWith("type.") => MarkdownSyntaxKind.Type,
            "keyword" => MarkdownSyntaxKind.Keyword,
            "storage" when detail.StartsWith("type.primitive") => MarkdownSyntaxKind.Type,
            "storage" => MarkdownSyntaxKind.Keyword,
            "string" => MarkdownSyntaxKind.String,
            "variable" when detail.StartsWith("other.property") => MarkdownSyntaxKind.Property,
            "variable" when detail.StartsWith("function") => MarkdownSyntaxKind.Function,
            "variable" => MarkdownSyntaxKind.Variable,
            "support" when detail.StartsWith("type.property-name") => MarkdownSyntaxKind.Property,
            "support" when detail.StartsWith("function") => MarkdownSyntaxKind.Function,
            "support" when detail.StartsWith("type") || detail.StartsWith("class") => MarkdownSyntaxKind.Type,
            EntityScope when detail.StartsWith("name.command") || detail.StartsWith("name.function") => MarkdownSyntaxKind.Function,
            EntityScope when detail.StartsWith("name.type") || detail.StartsWith("name.class") => MarkdownSyntaxKind.Type,
            EntityScope when detail.StartsWith("name.variable") => MarkdownSyntaxKind.Variable,
            EntityScope when detail.StartsWith("other.attribute-name") => MarkdownSyntaxKind.Property,
            EntityScope when detail.StartsWith("name.section") => MarkdownSyntaxKind.Keyword,
            "meta" when detail.StartsWith("object-literal.key") => MarkdownSyntaxKind.Property,
            "markup" when detail.StartsWith("heading") => MarkdownSyntaxKind.Keyword,
            "markup" when detail.StartsWith("inline.raw") => MarkdownSyntaxKind.String,
            "punctuation" => MarkdownSyntaxKind.Punctuation,
            _ => null
        };
    }
}
