using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed partial class WorkflowDiagram
{
    private readonly Canvas guides = new() { IsHitTestVisible = false };
    private readonly TextBlock summary = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border surface = new() { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10) };
    private readonly Button arrange = Command("Auto arrange", "\uE8FD");
    private string? topology;

    private static Button Command(string title, string glyph, TextBlock? heading = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 15 });
        heading ??= new TextBlock();
        heading.Text = title;
        content.Children.Add(heading);
        var button = new Button { Content = content, Padding = new Thickness(8, 6, 8, 6) };
        if (Application.Current.Resources.TryGetValue("SubtleButtonStyle", out var style) && style is Style subtle)
            button.Style = subtle;
        AutomationProperties.SetName(button, title);
        return button;
    }

    private SolidColorBrush ColorBrush(uint light, uint dark)
    {
        var value = ActualTheme == ElementTheme.Light ? light : dark;
        return new SolidColorBrush(Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value));
    }

    private Brush CanvasFill => new AccessibilitySettings().HighContrast
        ? Theme("SystemControlBackgroundBaseLowBrush", Colors.Black) : ColorBrush(0xf3f5f8, 0x20242c);

    private Brush CardFill => new AccessibilitySettings().HighContrast
        ? Theme("SystemControlBackgroundBaseLowBrush", Colors.Black) : ColorBrush(0xffffff, 0x303641);

    private Brush CardStroke => Theme("ControlStrokeColorDefaultBrush", ActualTheme == ElementTheme.Light ? Colors.SlateGray : Colors.LightSlateGray);

    private static string Title(string value) => value.Length == 0 ? "" : char.ToUpperInvariant(value[0]) + value[1..];

    private (string Glyph, Brush Color) KindStyle(string kind) => kind switch
    {
        "decision" or "condition" => ("\uE8A7", ColorBrush(0x8d5d16, 0xf4c46e)),
        "agent" => ("\uE99A", ColorBrush(0x7846a4, 0xd5b4ff)),
        "tool" or "device" => ("\uE90F", ColorBrush(0x176895, 0x81cafa)),
        "notification" => ("\uEA8F", ColorBrush(0x9a4a68, 0xffb2d1)),
        "timer" => ("\uE916", ColorBrush(0x956123, 0xf2c17f)),
        "parallel" or "forEach" or "subworkflow" => ("\uE8FD", ColorBrush(0x5365a1, 0xb5bfff)),
        "output" => ("\uE8B8", ColorBrush(0x20735c, 0x79dac1)),
        _ => ("\uE71D", ColorBrush(0x346d90, 0x9bcaed))
    };

    private SolidColorBrush PortColor(string outcome) => outcome switch
    {
        "true" or "approve" => ColorBrush(0x217757, 0x80cfad),
        "false" or "reject" => ColorBrush(0xa74d47, 0xf4a69d),
        "timeout" => ColorBrush(0x946020, 0xebbe79),
        _ => ColorBrush(0x426d91, 0x99b9d7)
    };

    private Grid Header(WorkflowGraphNode node, bool entry)
    {
        var heading = new Grid { ColumnSpacing = 10, HorizontalAlignment = HorizontalAlignment.Stretch };
        heading.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        heading.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        var (glyph, tint) = KindStyle(node.Kind);
        var icon = new Border
        {
            Width = 32, Height = 32, CornerRadius = new CornerRadius(8),
            Background = ColorBrush(0xeef1f5, 0x424956),
            Child = new FontIcon { Glyph = glyph, Foreground = tint, FontSize = 17 }
        };
        heading.Children.Add(icon);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        text.Children.Add(new TextBlock
        {
            Text = entry ? Title(node.Kind) + "  ·  Entry" : Title(node.Kind), Foreground = tint,
            FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        text.Children.Add(new TextBlock
        {
            Text = node.Name, FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.WrapWholeWords, TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 2, LineHeight = 17
        });
        SetColumn(text, 1);
        heading.Children.Add(text);
        return heading;
    }

    private static Ellipse Port(Brush fill, double size = 9) =>
        new() { Width = size, Height = size, Fill = fill, IsHitTestVisible = false };

    private void AddPortRows(Grid card, WorkflowGraphNode node)
    {
        if (node.Outcomes.Length == 0) return;
        var rows = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, WorkflowDiagramLayout.HeaderHeight, 0, 0) };
        var separator = new Border { Height = 1, Background = CardStroke, Opacity = 0.65 };
        rows.Children.Add(separator);
        foreach (var outcomeName in node.Outcomes)
        {
            var outcomeRow = new Grid { Height = WorkflowDiagramLayout.PortSpacing };
            var foreground = PortColor(outcomeName);
            var label = new Button
            {
                Content = Title(outcomeName), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right,
                HorizontalContentAlignment = HorizontalAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(12, 0, 14, 0), Height = WorkflowDiagramLayout.PortSpacing - 1,
                Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0),
                Foreground = foreground, IsEnabled = model?.CanEdit == true
            };
            AutomationProperties.SetName(label, "Connect " + outcomeName + " from " + node.Name);
            ToolTipService.SetToolTip(label, "Choose the destination for " + outcomeName);
            label.Click += (_, _) =>
            {
                selected = node.Id;
                from = node.Id;
                outcome = outcomeName;
                Selection();
            };
            outcomeRow.Children.Add(label);
            rows.Children.Add(outcomeRow);
        }
        card.Children.Add(rows);
    }

    private int summaryZoom = -1;

    private void UpdateSummary()
    {
        var steps = graph.Nodes.Count;
        var connections = graph.Edges.Count;
        summaryZoom = (int)Math.Round(EffectiveZoom * 100);
        var zoom = summaryZoom > 0 ? $"{summaryZoom}%" : "<1%";
        summary.Text = $"{steps} {(steps == 1 ? "step" : "steps")}  ·  {connections} {(connections == 1 ? "connection" : "connections")}  ·  {zoom} zoom";
    }

    private void ConfigureCanvas()
    {
        surface.Background = CanvasFill;
        surface.BorderBrush = CardStroke;
        surface.Child = viewport;
        SetRow(surface, 1);
        Children.Add(surface);
        plot.Children.Add(guides);
        var footer = new Grid { Margin = new Thickness(4, 7, 4, 0), ColumnSpacing = 16 };
        footer.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        summary.TextWrapping = TextWrapping.WrapWholeWords;
        footer.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        summary.Opacity = 0.8;
        footer.Children.Add(summary);
        SetColumn(status, 1);
        status.FontSize = 12;
        status.HorizontalAlignment = HorizontalAlignment.Right;
        footer.Children.Add(status);
        SetRow(footer, 2);
        Children.Add(footer);
    }

    private void DrawGuides()
    {
        surface.Background = CanvasFill;
        guides.Children.Clear();
        if (LargeGraph) return;
        var marks = new PathGeometry();
        var step = Math.Max(24.0, 24 * Math.Ceiling(Math.Max(plot.Width, plot.Height) / 2400));
        for (var x = 12.0; x < plot.Width; x += step)
        {
            for (var y = 12.0; y < plot.Height; y += step)
            {
                var figure = new PathFigure { StartPoint = new Point(x, y), IsFilled = false };
                figure.Segments.Add(new LineSegment { Point = new Point(x + 1.3, y) });
                marks.Figures.Add(figure);
            }
        }
        guides.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = marks, Stroke = ColorBrush(0xd2d8e1, 0x38404b), StrokeThickness = 1.4
        });
    }

    private void Arrange()
    {
        if (model?.CanEdit != true) return;
        var definition = WorkflowDraftEditor.Parse(model.Draft);
        var layout = definition["layout"] as JsonObject ?? new JsonObject();
        if (definition["layout"] is not JsonObject) definition["layout"] = layout;
        foreach (var (id, point) in WorkflowDiagramLayout.Arrange(definition))
        {
            if (layout[id] is not JsonObject) layout[id] = new JsonObject();
            layout[id]!["x"] = point.X;
            layout[id]!["y"] = point.Y;
        }
        model.Draft = WorkflowDraftEditor.Show(definition);
        Fit();
    }
}
