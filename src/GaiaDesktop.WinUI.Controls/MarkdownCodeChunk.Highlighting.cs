using System.Diagnostics;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace GaiaDesktop.WinUI.Controls;

internal sealed partial class MarkdownCodeChunk
{
    private MarkdownChunkSyntax? _syntax;
    private TextBlock? _codeText;
    private long _paletteToken;
    private Rect _viewport;
    private bool _highlightQueued;
    private CancellationTokenSource? _pending;
    private Dictionary<MarkdownSyntaxKind, (TextHighlighter Highlighter, IList<TextRange> Ranges)>? _colors;

    private void EnableHighlighting(MarkdownChunkSyntax syntax, TextBlock text)
    {
        _syntax = syntax;
        _codeText = text;
        Loaded += OnSyntaxLoaded;
        Unloaded += OnSyntaxUnloaded;
        EffectiveViewportChanged += (_, args) =>
        {
            _viewport = args.EffectiveViewport;
            UpdateHighlighting();
        };
        SizeChanged += (_, _) => UpdateHighlighting();
    }

    private void OnSyntaxLoaded(object sender, RoutedEventArgs args)
    {
        // The private surface gets its palette from XAML's active theme dictionary.
        // Its lifetime follows this visual, including after the host HWND is destroyed.
        _paletteToken = Surface.RegisterPropertyChangedCallback(TagProperty, (_, _) => RefreshPalette());
        UpdateHighlighting();
    }

    private void OnSyntaxUnloaded(object sender, RoutedEventArgs args)
    {
        Surface.UnregisterPropertyChangedCallback(TagProperty, _paletteToken);

        CancelHighlighting();
        _codeText!.TextHighlighters.Clear();
        _colors = null;
        _viewport = default;
    }

    private void RefreshPalette()
    {
        var palette = Surface.Tag as string;
        if (palette is not ("Dark" or "Light"))
        {
            CancelHighlighting();
            _codeText!.TextHighlighters.Clear();
            _colors = null;
        }
        else if (_colors is not null)
        {
            foreach (var (kind, color) in _colors)
            {
                color.Highlighter.Foreground = GetSyntaxBrush(kind, palette == "Dark");
            }
        }
        else
        {
            UpdateHighlighting();
        }
    }

    private void UpdateHighlighting()
    {
        // The repeater also realizes a cache band beyond the scroll viewport.
        // Keep it text-only until the user can see its code.
        if (!CanHighlight())
        {
            CancelHighlighting();
            return;
        }

        if (_colors is null && _pending is null && !_highlightQueued)
        {
            // Let pending input and layout settle before spending time on code
            // passed during a scroll. A stationary viewport needs no timer.
            _highlightQueued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, StartVisibleHighlight);
        }
    }

    private bool CanHighlight() =>
        IsLoaded && _viewport.Width > 0 && _viewport.Height > 0 &&
        _viewport.Right > 0 && _viewport.Bottom > 0 && _viewport.X < ActualWidth && _viewport.Y < ActualHeight &&
        Surface.Tag is ("Dark" or "Light");

    private void StartVisibleHighlight()
    {
        _highlightQueued = false;
        if (CanHighlight() && _colors is null && _pending is null)
        {
            _ = HighlightAsync();
        }
    }

    private void CancelHighlighting()
    {
        _pending?.Cancel();
        _pending = null;
    }

    private async Task HighlightAsync()
    {
        using var request = new CancellationTokenSource();
        _pending = request;
        try
        {
            var spans = await _syntax!.Document.GetSpansAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            ApplyHighlighting(spans);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // A newer document owns the highlighting spans.
        }
        catch (Exception ex)
        {
            // Syntax color is optional. Keep the original selectable text usable.
            Debug.WriteLine(ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_pending, request))
            {
                _pending = null;
            }
        }
    }

    private void ApplyHighlighting(IReadOnlyList<MarkdownSyntaxSpan> spans)
    {
        var text = _codeText!;
        int offset = _syntax!.Offset;
        int end = offset + text.Text.Length;
        int first = 0;
        int last = spans.Count;
        while (first < last)
        {
            int middle = first + (last - first) / 2;
            var span = spans[middle];
            if (span.Start + span.Length <= offset)
            {
                first = middle + 1;
            }
            else
            {
                last = middle;
            }
        }

        var colors = new Dictionary<MarkdownSyntaxKind, (TextHighlighter Highlighter, IList<TextRange> Ranges)>();
        var transparent = new SolidColorBrush(Colors.Transparent);
        bool dark = Surface.Tag is "Dark";
        for (int i = first; i < spans.Count && spans[i].Start < end; i++)
        {
            var span = spans[i];
            int from = Math.Max(offset, span.Start);
            int to = Math.Min(end, span.Start + span.Length);
            if (from >= to)
            {
                continue;
            }

            if (!colors.TryGetValue(span.Kind, out var color))
            {
                var highlighter = new TextHighlighter { Foreground = GetSyntaxBrush(span.Kind, dark), Background = transparent };
                // Resolve the native range collection once per color.
                color = (highlighter, highlighter.Ranges);
                colors.Add(span.Kind, color);
            }

            color.Ranges.Add(new TextRange { StartIndex = from - offset, Length = to - from });
        }

        foreach (var color in colors.Values)
        {
            text.TextHighlighters.Add(color.Highlighter);
        }

        _colors = colors;
    }

    private static SolidColorBrush GetSyntaxBrush(MarkdownSyntaxKind kind, bool useDarkPalette)
    {
        // Each color has a light and dark variant. Contrast themes use the
        // native TextBlock foreground and preserve the user's chosen colors.
        (int light, int dark) = kind switch
        {
            MarkdownSyntaxKind.Keyword => (0x71268C, 0xD5A5FA),
            MarkdownSyntaxKind.String => (0x276332, 0xA6DDA0),
            MarkdownSyntaxKind.Comment => (0x58636F, 0xA4B4C3),
            MarkdownSyntaxKind.Number => (0x8A3F0A, 0xF6BB88),
            MarkdownSyntaxKind.Type => (0x006669, 0x76D6D3),
            MarkdownSyntaxKind.Function => (0x124C91, 0x90C8FF),
            MarkdownSyntaxKind.Variable => (0x704115, 0xF0CF91),
            MarkdownSyntaxKind.Operator => (0x834375, 0xDEB1CB),
            MarkdownSyntaxKind.Punctuation => (0x4D5563, 0xBDC6D2),
            MarkdownSyntaxKind.Constant => (0x773658, 0xFAB2D1),
            _ => (0x155D75, 0x83D3E8)
        };
        int rgb = useDarkPalette ? dark : light;
        return new SolidColorBrush(ColorHelper.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }
}
