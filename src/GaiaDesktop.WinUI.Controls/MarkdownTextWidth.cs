using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Globalization;
using Vortice.DirectWrite;
using Windows.Globalization.Fonts;
using Windows.UI.ViewManagement;

namespace GaiaDesktop.WinUI.Controls;

internal readonly record struct MarkdownWidthFont(
    string Family, double Size, ushort Weight, int Style, int Stretch, int CharacterSpacing,
    double Scale, double RasterizationScale, string Language, bool RightToLeft)
{
    private static readonly UISettings Settings = new();

    internal static MarkdownWidthFont Capture(Control host)
    {
        string language = host.Language;
        if (string.IsNullOrWhiteSpace(language))
        {
            language = CultureInfo.CurrentUICulture.Name;
        }

        string family = host.FontFamily.Source;
        if (string.IsNullOrEmpty(family) || family.Equals("XamlAutoFontFamily", StringComparison.OrdinalIgnoreCase))
        {
            if (language is "ko" or "ko-KR" or "ja" or "ja-JP")
                family = new LanguageFontGroup(language).UITextFont.FontFamily;
            else if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                family = "Segoe UI Variable Text";
            else
                family = "Segoe UI";
        }

        return new(family, host.FontSize, host.FontWeight.Weight, (int)host.FontStyle, (int)host.FontStretch,
            host.CharacterSpacing, host.IsTextScaleFactorEnabled ? Settings.TextScaleFactor : 1,
            host.XamlRoot?.RasterizationScale ?? 1, language, host.FlowDirection == Microsoft.UI.Xaml.FlowDirection.RightToLeft);
    }

    internal double RoundUp(double width) => Math.Ceiling(width * RasterizationScale) / RasterizationScale;
}

/// <summary>Shapes CPU-only DirectWrite layouts on the worker. No XAML elements or graphics device are created.</summary>
internal sealed class MarkdownTextWidth(MarkdownWidthFont font) : IDisposable
{
    private static readonly Lazy<IDWriteFactory> Factory = new(() => DWrite.DWriteCreateFactory<IDWriteFactory>());
    private readonly Dictionary<Typeface, IDWriteTextFormat> _formats = [];
    private readonly Dictionary<FontFeatureTag, IDWriteTypography> _features = [];
    // Small four-way per-job caches avoid retaining conversation text globally. Every
    // hit compares actual text and style, so collisions only evict previous widths.
    private readonly (Typeface Face, string? Text, double Width)[] _plain = new (Typeface, string?, double)[256];
    private (Typeface Face, IReadOnlyList<MarkdownTextRun>? Runs, double Width)[]? _rich;

    private const int CacheWays = 4;
    private int _replacement;

    internal readonly record struct Typeface(double Size, ushort Weight, bool Code = false, bool Tabular = false, bool Italic = false);

    internal double Measure(IReadOnlyList<MarkdownTextRun> runs, Typeface face)
    {
        if (runs.Count == 0)
        {
            return 0;
        }

        if (runs.Count == 1 && (runs[0].Style & (MarkdownTextStyle.Superscript | MarkdownTextStyle.Subscript)) == 0)
        {
            var run = runs[0];
            return Measure(run.Text, RunTypeface(face, run.Style));
        }

        var hash = new HashCode();
        hash.Add(face);
        for (int i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            hash.Add(run.Text, StringComparer.Ordinal);
            hash.Add(run.Style);
        }

        _rich ??= new (Typeface, IReadOnlyList<MarkdownTextRun>?, double)[128];
        int bucket = hash.ToHashCode() & (_rich.Length - CacheWays);
        int target = bucket + (_replacement & (CacheWays - 1));
        for (int index = bucket; index < bucket + CacheWays; index++)
        {
            ref var cached = ref _rich[index];
            if (cached.Runs is null)
            {
                target = index;
                break;
            }
            if (cached.Face == face && SameRuns(cached.Runs, runs))
            {
                return cached.Width;
            }
        }

        string text = runs.Count == 1 ? runs[0].Text : string.Concat(runs.Select(run => run.Text));
        using var layout = MakeLayout(text, face);
        ApplyRunStyles(layout, runs);

        double width = font.RoundUp(layout.Metrics.WidthIncludingTrailingWhitespace);
        _rich[target] = (face, runs, width);
        _replacement++;
        return width;
    }

    internal double Measure(string text, Typeface face) => Measure(text.AsMemory(), face);

    internal double Measure(ReadOnlyMemory<char> text, Typeface face)
    {
        if (text.IsEmpty)
        {
            return 0;
        }

        bool cacheable = text.Length <= MarkdownRunChunks.MaxCharacters;
        int target = 0;
        if (cacheable)
        {
            int hash = HashCode.Combine(face, string.GetHashCode(text.Span, StringComparison.Ordinal));
            int bucket = hash & (_plain.Length - CacheWays);
            target = bucket + (_replacement & (CacheWays - 1));
            for (int index = bucket; index < bucket + CacheWays; index++)
            {
                ref var entry = ref _plain[index];
                if (entry.Text is null)
                {
                    target = index;
                    break;
                }
                if (entry.Face == face && text.Span.SequenceEqual(entry.Text))
                {
                    return entry.Width;
                }
            }
        }

        string source = text.ToString();
        using var layout = MakeLayout(source, face);
        double width = font.RoundUp(layout.Metrics.WidthIncludingTrailingWhitespace);
        if (cacheable)
        {
            _plain[target] = (face, source, width);
            _replacement++;
        }
        return width;
    }

    private static Typeface RunTypeface(Typeface face, MarkdownTextStyle style) => face with
    {
        Weight = (style & MarkdownTextStyle.Bold) != 0 ? (ushort)700 : face.Weight,
        Italic = (style & MarkdownTextStyle.Italic) != 0 || face.Italic,
        Code = (style & MarkdownTextStyle.Code) != 0 || face.Code
    };

    private void ApplyRunStyles(IDWriteTextLayout layout, IReadOnlyList<MarkdownTextRun> runs)
    {
        uint start = 0;
        for (int i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            var range = new TextRange(start, (uint)run.Text.Length);
            start += range.Length;
            if ((run.Style & MarkdownTextStyle.Bold) != 0)
            {
                layout.SetFontWeight(FontWeight.Bold, range);
            }
            if ((run.Style & MarkdownTextStyle.Italic) != 0)
            {
                layout.SetFontStyle(FontStyle.Italic, range);
            }
            if ((run.Style & MarkdownTextStyle.Code) != 0)
            {
                layout.SetFontFamilyName("Consolas", range);
            }
            if ((run.Style & MarkdownTextStyle.Superscript) != 0)
            {
                layout.SetTypography(Feature(FontFeatureTag.Superscript), range);
            }
            else if ((run.Style & MarkdownTextStyle.Subscript) != 0)
            {
                layout.SetTypography(Feature(FontFeatureTag.Subscript), range);
            }
        }
    }

    private static bool SameRuns(IReadOnlyList<MarkdownTextRun> left, IReadOnlyList<MarkdownTextRun> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }
        for (int i = 0; i < left.Count; i++)
        {
            if (left[i].Style != right[i].Style || left[i].Text != right[i].Text)
            {
                return false;
            }
        }
        return true;
    }

    private IDWriteTextLayout MakeLayout(string text, Typeface face)
    {
        if (!_formats.TryGetValue(face, out var format))
        {
            format = Factory.Value.CreateTextFormat(face.Code ? "Consolas" : font.Family, null,
                (FontWeight)face.Weight, face.Italic ? FontStyle.Italic : (FontStyle)font.Style,
                (FontStretch)font.Stretch, (float)(face.Size * font.Scale), font.Language);
            format.WordWrapping = WordWrapping.NoWrap;
            format.ReadingDirection = font.RightToLeft ? ReadingDirection.RightToLeft : ReadingDirection.LeftToRight;
            _formats.Add(face, format);
        }

        var layout = Factory.Value.CreateTextLayout(text, format, 1_000_000, 1_000_000);
        try
        {
            var range = new TextRange(0, (uint)text.Length);
            if (face.Tabular)
            {
                layout.SetTypography(Feature(FontFeatureTag.TabularFigures), range);
            }
            if (font.CharacterSpacing != 0)
            {
                using var spacing = layout.QueryInterface<IDWriteTextLayout1>();
                spacing.SetCharacterSpacing(0, (float)(font.CharacterSpacing * face.Size * font.Scale / 1000), 0, range);
            }
            return layout;
        }
        catch
        {
            layout.Dispose();
            throw;
        }
    }

    private IDWriteTypography Feature(FontFeatureTag tag)
    {
        if (!_features.TryGetValue(tag, out var typography))
        {
            typography = Factory.Value.CreateTypography();
            typography.AddFontFeature(new FontFeature { NameTag = tag, Parameter = 1 });
            _features.Add(tag, typography);
        }
        return typography;
    }

    public void Dispose()
    {
        foreach (var format in _formats.Values)
        {
            format.Dispose();
        }
        foreach (var feature in _features.Values)
        {
            feature.Dispose();
        }
    }
}