using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Controls;

internal sealed partial class MarkdownCodeChunk : UserControl
{
    internal MarkdownCodeChunk(MarkdownDisplayBlock block, TextBlock text, bool isSyntaxHighlightingEnabled)
    {
        InitializeComponent();

        const double radius = 8;
        double top = block.IsContinuation ? 0 : radius;
        double bottom = block.IsLastCodeChunk ? radius : 0;
        Surface.CornerRadius = new CornerRadius(top, top, bottom, bottom);
        Surface.BorderThickness = new Thickness(1, block.IsContinuation ? 0 : 1, 1, block.IsLastCodeChunk ? 1 : 0);
        text.Margin = new Thickness(14, block.IsContinuation ? 0 : 12, 14, block.IsLastCodeChunk ? 12 : 0);
        Grid.SetRow(text, 1);
        Surface.Children.Add(text);

        if (isSyntaxHighlightingEnabled && block.Syntax is { } syntax)
        {
            EnableHighlighting(syntax, text);
        }

        if (block.CodeHeader is { } header)
        {
            var toolbar = (Grid)FindName(nameof(Toolbar));
            LanguageLabel.Text = string.IsNullOrWhiteSpace(header.Language) ? "Plain text" : header.Language;
            var copy = new MarkdownCodeCopyButton(header.Body);
            Grid.SetColumn(copy, 1);
            toolbar.Children.Add(copy);
        }
    }
}
