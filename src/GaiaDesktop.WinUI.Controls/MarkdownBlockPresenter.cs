using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using Windows.UI.Text;

namespace GaiaDesktop.WinUI.Controls;

internal static class MarkdownBlockPresenter
{
    public static FrameworkElement Create(
        MarkdownDisplayBlock block,
        MarkdownDisplayBlock? previous,
        bool isTextSelectionEnabled,
        bool isSyntaxHighlightingEnabled,
        Action<Uri> onLinkInvoked,
        MarkdownIntrinsicWidth? intrinsicWidth = null)
    {
        FrameworkElement content = block.Kind switch
        {
            MarkdownBlockKind.Rule => CreateRule(),
            MarkdownBlockKind.TableRow => CreateTableRow(block, isTextSelectionEnabled, onLinkInvoked, intrinsicWidth),
            MarkdownBlockKind.Code => CreateCode(block, isTextSelectionEnabled, isSyntaxHighlightingEnabled, onLinkInvoked),
            _ => CreateParagraph(block, isTextSelectionEnabled, onLinkInvoked)
        };

        if (block.ListLayout is { } layout)
        {
            content = CreateListRow(layout, block.ListMarker, content, isTextSelectionEnabled);
        }

        double top = GetTopSpacing(block, previous);
        if (block.QuoteDepth > 0)
        {
            // Keep the stripe continuous across paragraphs within the quotation.
            double inside = previous?.QuoteDepth == block.QuoteDepth ? top : 0;
            var quote = new Grid();
            var stripe = CreateDivider();
            stripe.Width = 3;
            stripe.HorizontalAlignment = HorizontalAlignment.Left;
            content.Margin = new Thickness(12, inside, 0, 0);
            quote.Children.Add(stripe);
            quote.Children.Add(content);
            content = quote;
            top -= inside;
        }

        double indent = Math.Clamp(block.QuoteDepth - 1, 0, 6) * 8 + (block.ListDepth > 0 ? 8 : 0);

        content.Margin = new Thickness(indent, top, 0, 0);
        return content;
    }

    private static Grid CreateListRow(
        MarkdownListLayout layout, string? marker, FrameworkElement content, bool isTextSelectionEnabled)
    {
        var row = new Grid { ColumnSpacing = 3 };
        for (int column = 0; column < layout.MarkerSamples.Length; column++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // Auto measures the same native font at the user's text scale in every row.
            // Hidden samples participate in layout only; the actual marker is selectable.
            var sample = new TextBlock { Text = layout.MarkerSamples[column], Height = 0, Opacity = 0, IsHitTestVisible = false };
            Typography.SetNumeralAlignment(sample, FontNumeralAlignment.Tabular);
            AutomationProperties.SetAccessibilityView(sample, AccessibilityView.Raw);
            Grid.SetColumn(sample, column);
            row.Children.Add(sample);
        }

        if (marker is not null)
        {
            var label = CreateText(isTextSelectionEnabled);
            label.Text = marker;
            label.TextWrapping = TextWrapping.NoWrap;
            label.HorizontalAlignment = HorizontalAlignment.Right;
            Typography.SetNumeralAlignment(label, FontNumeralAlignment.Tabular);
            Grid.SetColumn(label, layout.MarkerSamples.Length - 1);
            row.Children.Add(label);
        }

        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(content, layout.MarkerSamples.Length);
        row.Children.Add(content);
        return row;
    }

    private static double GetTopSpacing(MarkdownDisplayBlock block, MarkdownDisplayBlock? previous)
    {
        if (previous is null || block.IsContinuation)
        {
            return 0;
        }

        if (block.Kind == MarkdownBlockKind.TableRow && previous.Kind == MarkdownBlockKind.TableRow && !block.IsHeader)
        {
            return 0;
        }

        if (block.Kind == MarkdownBlockKind.Heading)
        {
            return block.HeadingLevel <= 2 ? 20 : 16;
        }

        if (previous.Kind == MarkdownBlockKind.Heading)
        {
            return 8;
        }

        if (block.QuoteDepth != previous.QuoteDepth)
        {
            return 12;
        }

        return ParagraphSpacing(block, previous);
    }

    private static double ParagraphSpacing(MarkdownDisplayBlock block, MarkdownDisplayBlock previous)
    {
        if (block.ListDepth > 0 && previous.ListDepth > 0)
        {
            return block.Kind == MarkdownBlockKind.Paragraph && previous.Kind == MarkdownBlockKind.Paragraph ? 4 : 8;
        }

        if (block.ListDepth != previous.ListDepth ||
            block.Kind != MarkdownBlockKind.Paragraph || previous.Kind != MarkdownBlockKind.Paragraph)
        {
            return 12;
        }

        return block.QuoteDepth > 0 ? 6 : 10;
    }

    private static TextBlock CreateParagraph(
        MarkdownDisplayBlock block,
        bool isTextSelectionEnabled,
        Action<Uri> onLinkInvoked)
    {
        var text = CreateText(isTextSelectionEnabled);
        if (block.Kind == MarkdownBlockKind.Heading)
        {
            int level = Math.Clamp(block.HeadingLevel, 1, 6);
            text.FontSize = MarkdownWidthCalculator.HeadingFontSize(level);
            text.LineHeight = Math.Ceiling(text.FontSize * 1.3);
            text.FontWeight = FontWeights.SemiBold;
            AutomationProperties.SetHeadingLevel(text, (AutomationHeadingLevel)level);
        }

        AddRuns(text, block.Runs, onLinkInvoked);
        return text;
    }

    private static MarkdownCodeChunk CreateCode(
        MarkdownDisplayBlock block,
        bool isTextSelectionEnabled,
        bool isSyntaxHighlightingEnabled,
        Action<Uri> onLinkInvoked)
    {
        var text = CreateText(isTextSelectionEnabled);
        text.FontFamily = new FontFamily("Consolas");
        text.LineHeight = 21;
        if (block.Runs.Count == 1)
        {
            text.Text = block.Runs[0].Text;
        }
        else
        {
            AddRuns(text, block.Runs, onLinkInvoked);
        }

        return new MarkdownCodeChunk(block, text, isSyntaxHighlightingEnabled);
    }

    private static MarkdownTableRowPanel CreateTableRow(
        MarkdownDisplayBlock block,
        bool isTextSelectionEnabled,
        Action<Uri> onLinkInvoked,
        MarkdownIntrinsicWidth? intrinsicWidth)
    {
        var columns = block is MarkdownTableRowBlock table ? intrinsicWidth?.Columns(table.Band) : null;
        var row = new MarkdownTableRowPanel(block.Cells.Count, columns) { HorizontalAlignment = HorizontalAlignment.Left };
        for (int column = 0; column < block.Cells.Count; column++)
        {
            var cell = block.Cells[column];
            var text = CreateText(isTextSelectionEnabled);
            text.LineHeight = 20;
            text.Padding = new Thickness(MarkdownWidthCalculator.CellPadding, 5, MarkdownWidthCalculator.CellPadding, 5);
            text.TextAlignment = cell.Alignment switch
            {
                MarkdownCellAlignment.Center => TextAlignment.Center,
                MarkdownCellAlignment.Right => TextAlignment.Right,
                _ => TextAlignment.Left
            };

            if (block.IsHeader)
            {
                text.FontWeight = FontWeights.SemiBold;
            }
            else if (cell.Header is { Length: > 0 } header)
            {
                AutomationProperties.SetHelpText(text, header);
            }

            AddRuns(text, cell.Runs, onLinkInvoked);
            row.Children.Add(text);
        }

        var line = CreateDivider((TextBlock)row.Children[0]);
        line.Height = 1;
        line.VerticalAlignment = VerticalAlignment.Bottom;
        row.Children.Add(line);
        return row;
    }

    internal static void UpdateTableWidth(FrameworkElement? content, MarkdownTableRowBlock table, MarkdownIntrinsicWidth? intrinsicWidth)
    {
        // A quote or list wrapper always places the actual row after its gutter.
        // Leave the realized text, hyperlinks and selection untouched during a fit.
        while (content is Grid { Children.Count: > 0 } wrapper)
        {
            content = wrapper.Children[^1] as FrameworkElement;
        }
        if (content is MarkdownTableRowPanel panel)
        {
            panel.SetColumns(intrinsicWidth?.Columns(table.Band));
        }
    }

    private static Border CreateRule()
    {
        var line = CreateDivider();
        line.Height = 1;
        line.MinWidth = MarkdownWidthCalculator.RuleMinWidth;
        return line;
    }

    private static Border CreateDivider(TextBlock? foregroundSource = null)
    {
        // The presenter can be hosted in windows with different themes. A native
        // TextBlock's inherited Foreground follows ThemeResource changes and High Contrast.
        var border = new Border { IsHitTestVisible = false, Opacity = 0.35 };
        if (foregroundSource is null)
        {
            foregroundSource = new TextBlock();
            AutomationProperties.SetAccessibilityView(foregroundSource, AccessibilityView.Raw);
            border.Child = foregroundSource;
        }

        border.SetBinding(Border.BackgroundProperty, new Binding
        {
            Source = foregroundSource,
            Path = new PropertyPath(nameof(TextBlock.Foreground)),
            Mode = BindingMode.OneWay
        });
        return border;
    }

    private static TextBlock CreateText(bool isTextSelectionEnabled) => new()
    {
        TextWrapping = TextWrapping.Wrap,
        LineStackingStrategy = LineStackingStrategy.MaxHeight,
        LineHeight = 22,
        IsTextSelectionEnabled = isTextSelectionEnabled
    };

    private static void AddRuns(
        TextBlock text,
        IReadOnlyList<MarkdownTextRun> runs,
        Action<Uri> onLinkInvoked)
    {
        if (runs.Count == 1 && runs[0] is { Link: null, Style: MarkdownTextStyle.None } plain)
        {
            text.Text = plain.Text;
            return;
        }

        Uri? currentLink = null;
        Hyperlink? hyperlink = null;
        foreach (var part in runs)
        {
            var run = new Run { Text = part.Text };
            ApplyStyle(run, part.Style);

            if (part.Link is { } target)
            {
                if (hyperlink is null || !ReferenceEquals(currentLink, target))
                {
                    hyperlink = new Hyperlink();
                    hyperlink.Click += (_, _) => onLinkInvoked(target);
                    ToolTipService.SetToolTip(hyperlink, target.AbsoluteUri);
                    text.Inlines.Add(hyperlink);
                    currentLink = target;
                }

                hyperlink.Inlines.Add(run);
            }
            else
            {
                hyperlink = null;
                currentLink = null;
                text.Inlines.Add(run);
            }
        }
    }

    private static void ApplyStyle(Run run, MarkdownTextStyle style)
    {
        if (style.HasFlag(MarkdownTextStyle.Bold))
        {
            run.FontWeight = FontWeights.Bold;
        }

        if (style.HasFlag(MarkdownTextStyle.Italic))
        {
            run.FontStyle = FontStyle.Italic;
        }

        if (style.HasFlag(MarkdownTextStyle.Code))
        {
            run.FontFamily = new FontFamily("Consolas");
        }

        var decorations = TextDecorations.None;
        if (style.HasFlag(MarkdownTextStyle.Underline))
        {
            decorations |= TextDecorations.Underline;
        }

        if (style.HasFlag(MarkdownTextStyle.Strike))
        {
            decorations |= TextDecorations.Strikethrough;
        }

        if (decorations != TextDecorations.None)
        {
            run.TextDecorations = decorations;
        }

        if (style.HasFlag(MarkdownTextStyle.Superscript))
        {
            Typography.SetVariants(run, FontVariants.Superscript);
        }
        else if (style.HasFlag(MarkdownTextStyle.Subscript))
        {
            Typography.SetVariants(run, FontVariants.Subscript);
        }
    }
}
