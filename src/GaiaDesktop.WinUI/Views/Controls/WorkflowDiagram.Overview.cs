using System;
using System.Collections.Generic;
using System.Linq;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using Windows.Foundation;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed partial class WorkflowDiagram
{
    private readonly Canvas overviewLabels = new();
    private readonly Dictionary<string, Grid> visibleLabels = [];
    private readonly Dictionary<(long X, long Y), List<WorkflowGraphNode>> buckets = [];
    private readonly TextBlock hintText = new() { TextWrapping = TextWrapping.WrapWholeWords, MaxWidth = 340, FontSize = 13 };
    private readonly Border hint = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
        IsHitTestVisible = false,
        CornerRadius = new CornerRadius(6),
        Margin = new Thickness(12),
        Padding = new Thickness(10, 6, 10, 6),
        BorderThickness = new Thickness(1),
        Visibility = Visibility.Collapsed
    };
    private Path? overviewCards;
    private string? hoverId;
    private Rect? labelArea;
    private bool labelsShown;

    private void ConfigureOverviewHint()
    {
        hint.Child = hintText;
        SetRow(hint, 1);
        Children.Add(hint);
        Canvas.SetZIndex(hint, 1);
        workspace.AddHandler(PointerMovedEvent, new PointerEventHandler(ShowOverviewHint), true);
        workspace.PointerExited += (_, args) =>
        {
            var bounds = new Rect(0, 0, viewport.ActualWidth, viewport.ActualHeight);
            if (!bounds.Contains(args.GetCurrentPoint(viewport).Position)) HideOverviewHint();
        };
    }

    private static (long X, long Y) Cell(Point point) =>
        ((long)Math.Floor(point.X / CardWidth), (long)Math.Floor(point.Y / 144));

    private WorkflowGraphNode? OverviewNodeAt(Point point) =>
        buckets.TryGetValue(Cell(point), out var nodes)
            ? nodes.LastOrDefault(node => NodeRectangle(node).Contains(point))
            : null;

    private void IndexNode(WorkflowGraphNode node, Rect rect)
    {
        var start = Cell(new Point(rect.Left, rect.Top));
        var end = Cell(new Point(rect.Right, rect.Bottom));
        for (long x = start.X; ; x++)
        {
            for (long y = start.Y; ; y++)
            {
                if (!buckets.TryGetValue((x, y), out var items)) buckets[(x, y)] = items = [];
                items.Add(node);
                if (y == end.Y) break;
            }
            if (x == end.X) break;
        }
    }

    private void ClearOverview()
    {
        visibleLabels.Clear();
        buckets.Clear();
        labelArea = null;
        overviewLabels.Children.Clear();
        overviewCards = null;
        HideOverviewHint();
    }

    private void BuildOverviewCards()
    {
        var bodies = new PathGeometry();
        var badges = new Dictionary<string, GeometryGroup>();
        foreach (var node in graph.Nodes)
        {
            var rect = NodeRectangle(node);
            IndexNode(node, rect);
            bodies.Figures.Add(RoundedCard(rect));
            if (!badges.TryGetValue(node.Kind, out var group)) badges[node.Kind] = group = new GeometryGroup();
            var y = rect.Top + WorkflowDiagramLayout.CardHeaderHeight(node.Outcomes.Length) / 2;
            group.Children.Add(new EllipseGeometry { Center = new Point(rect.Left + 21, y), RadiusX = 10, RadiusY = 10 });
        }
        overviewCards = new Path { Data = bodies, Fill = CardFill, Stroke = Theme("TextFillColorTertiaryBrush", Microsoft.UI.Colors.SlateGray), StrokeThickness = 2 };
        overviewLayer.Children.Add(overviewCards);
        foreach (var (kind, geometry) in badges)
            overviewLayer.Children.Add(new Path { Data = geometry, Fill = KindStyle(kind).Color });
        overviewLayer.Children.Add(overviewLabels);
        hint.Background = Theme("LayerFillColorDefaultBrush", Microsoft.UI.Colors.DimGray);
        hint.BorderBrush = CardStroke;
        HideOverviewHint();
    }

    private static PathFigure RoundedCard(Rect rect)
    {
        const double radius = 9;
        var left = rect.Left;
        var top = rect.Top;
        var right = rect.Right;
        var bottom = rect.Bottom;
        var shape = new PathFigure { StartPoint = new Point(left + radius, top), IsClosed = true, IsFilled = true };
        void Edge(double x, double y) => shape.Segments.Add(new LineSegment { Point = new Point(x, y) });
        void Corner(double x, double y, double endX, double endY) =>
            shape.Segments.Add(new QuadraticBezierSegment { Point1 = new Point(x, y), Point2 = new Point(endX, endY) });
        Edge(right - radius, top);
        Corner(right, top, right, top + radius);
        Edge(right, bottom - radius);
        Corner(right, bottom, right - radius, bottom);
        Edge(left + radius, bottom);
        Corner(left, bottom, left, bottom - radius);
        Edge(left, top + radius);
        Corner(left, top, left + radius, top);
        return shape;
    }

    private void ShowOverviewHint(object sender, PointerRoutedEventArgs args)
    {
        if (!LargeGraph || overviewLayer.Visibility != Visibility.Visible || draggingView) { HideOverviewHint(); return; }
        var node = OverviewNodeAt(args.GetCurrentPoint(plot).Position);
        if (node?.Id == hoverId) return;
        if (node is null) { HideOverviewHint(); return; }
        ShowCardName(node);
    }

    private void ShowCardName(WorkflowGraphNode node)
    {
        hoverId = node.Id;
        hintText.Text = node.Name + "  ·  " + Title(node.Kind);
        hint.Visibility = Visibility.Visible;
    }

    private void HideOverviewHint()
    {
        if (hoverId is null) return;
        hoverId = null;
        hint.Visibility = Visibility.Collapsed;
    }

    private Rect VisibleWorldArea() => new(
        (viewport.HorizontalOffset / viewport.ZoomFactor - Canvas.GetLeft(plot)) / overview.ScaleX,
        (viewport.VerticalOffset / viewport.ZoomFactor - Canvas.GetTop(plot)) / overview.ScaleY,
        viewport.ActualWidth / EffectiveZoom, viewport.ActualHeight / EffectiveZoom);

    private static bool Covers(Rect? area, Rect view) => area is Rect old &&
        old.Contains(new Point(view.Left, view.Top)) && old.Contains(new Point(view.Right, view.Bottom));

    private static Rect Overscan(Rect view) => new(view.X - view.Width / 2, view.Y - view.Height / 2, view.Width * 2, view.Height * 2);

    private void UpdateOverviewTypography(bool overviewMode)
    {
        if (overviewCards is null) return;
        if (!overviewMode) HideOverviewHint();
        var stroke = Math.Max(2, 0.75 / EffectiveZoom);
        if (Math.Abs(overviewCards.StrokeThickness - stroke) > 0.01) overviewCards.StrokeThickness = stroke;
        // At less than one physical pixel per character, the outline and kind accent carry the overview.
        bool show = overviewMode && EffectiveZoom >= 0.07;
        if (!overviewMode) return;
        if (labelsShown != show)
        {
            labelsShown = show;
            foreach (var card in visibleLabels.Values)
                card.Children[0].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }
        var view = VisibleWorldArea();
        if (Covers(labelArea, view)) return;
        var area = Overscan(view);
        labelArea = area;
        var inView = graph.Nodes.Where(n => Intersects(area, NodeRectangle(n))).ToArray();
        var ids = inView.Select(node => node.Id).ToHashSet();
        foreach (var id in visibleLabels.Keys.Where(id => !ids.Contains(id)).ToArray())
        {
            overviewLabels.Children.Remove(visibleLabels[id]);
            visibleLabels.Remove(id);
        }
        foreach (var node in inView)
        {
            if (visibleLabels.ContainsKey(node.Id)) continue;
            var rect = NodeRectangle(node);
            var label = new TextBlock
            {
                Text = node.Name,
                FontSize = 19,
                LineHeight = 21,
                MaxLines = 2,
                Width = CardWidth - 52,
                TextWrapping = TextWrapping.WrapWholeWords,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                IsHitTestVisible = false
            };
            AutomationProperties.SetAccessibilityView(label, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            label.Margin = new Thickness(39, 10, 0, 0);
            label.HorizontalAlignment = HorizontalAlignment.Left;
            label.VerticalAlignment = VerticalAlignment.Top;
            label.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            var target = new Grid
            {
                Width = rect.Width, Height = rect.Height,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
            };
            target.Children.Add(label);
            target.PointerEntered += (_, _) => ShowCardName(node);
            target.PointerMoved += (_, _) => { if (hoverId != node.Id) ShowCardName(node); };
            target.PointerExited += (_, _) => { if (hoverId == node.Id) HideOverviewHint(); };
            AutomationProperties.SetName(target, node.Name);
            ToolTipService.SetToolTip(target, node.Name);
            Canvas.SetLeft(target, rect.Left);
            Canvas.SetTop(target, rect.Top);
            overviewLabels.Children.Add(target);
            visibleLabels[node.Id] = target;
        }
    }
}
