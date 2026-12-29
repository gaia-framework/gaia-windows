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
    private const int VirtualizationThreshold = 48;
    private const double OverviewThreshold = 0.3;
    private readonly Canvas detailLayer = new();
    private readonly Canvas overviewLayer = new();
    private readonly Border overviewSelection = new() { IsHitTestVisible = false };
    private readonly Canvas highlightedWires = new() { IsHitTestVisible = false, UseLayoutRounding = false };
    private readonly Dictionary<string, List<Microsoft.UI.Xaml.Shapes.Polyline>> smallWires = [];
    private readonly Dictionary<string, WorkflowGraphNode> nodesById = [];
    private readonly Dictionary<string, Grid> detachedCards = [];
    private readonly Dictionary<string, List<(IReadOnlyList<WorkflowPoint> Route, Brush Color)>> routed = [];
    private readonly AutoSuggestBox findStep = new()
    {
        Header = "Find a step",
        PlaceholderText = "Step name or ID",
        QueryIcon = new SymbolIcon(Symbol.Find),
        Width = 210
    };
    private Rect? realizedArea;
    private string? entryId;
    private bool refreshQueued;
    private bool fitQueued;
    private bool LargeGraph => graph.Nodes.Count > VirtualizationThreshold;
    // Keep path bounds local so the compositor can skip off-screen regions at editing zoom.
    // A wire stays whole even when it spans several regions, preserving joins and arrow tips.
    private const double WireRegionSize = 1536;

    private sealed class WireBatch(Brush brush, Point origin)
    {
        public Point Origin { get; } = origin;
        public Brush Brush { get; } = brush;
        public PathGeometry Strokes { get; } = new();
        public PathGeometry Arrows { get; } = new();
        public GeometryGroup Markers { get; } = new();
        public Path? StrokeVisual { get; set; }

        public void Place(Canvas layer, Path path)
        {
            path.UseLayoutRounding = false;
            Canvas.SetLeft(path, Origin.X);
            Canvas.SetTop(path, Origin.Y);
            layer.Children.Add(path);
        }
    }

    private readonly Dictionary<(Windows.UI.Color Color, double Left, double Top), WireBatch> batches = [];
    private double wireThickness = 1.8;

    private void UpdateOutlines()
    {
        var accent = Theme("AccentFillColorDefaultBrush", Microsoft.UI.Colors.DodgerBlue);
        var stroke = CardStroke;
        foreach (var id in cards.Keys)
        {
            var border = outlines[id];
            border.BorderThickness = new Thickness(id == selected ? 2.5 : 1);
            border.BorderBrush = id == selected ? accent : stroke;
        }
    }

    private WireBatch Batch(Brush brush, double x, double y)
    {
        var color = (brush as SolidColorBrush)?.Color ?? Microsoft.UI.Colors.Transparent;
        var left = Math.Floor(x / WireRegionSize) * WireRegionSize;
        var top = Math.Floor(y / WireRegionSize) * WireRegionSize;
        var key = (color, left, top);
        if (!batches.TryGetValue(key, out var batch))
            batches[key] = batch = new WireBatch(brush, new Point(left, top));

        return batch;
    }

    private void ResetWireBatches()
    {
        overviewWires.Children.Clear();
        overviewWires.Visibility = Visibility.Collapsed;
        lines.Visibility = ports.Visibility = Visibility.Visible;
        batches.Clear();
        smallWires.Clear();
        wireThickness = 1.8;
    }

    private void BatchMarker(WorkflowPoint center, Brush brush, double diameter)
    {
        var batch = Batch(brush, center.X, center.Y);
        batch.Markers.Children.Add(new EllipseGeometry
        {
            Center = new Point(center.X - batch.Origin.X, center.Y - batch.Origin.Y),
            RadiusX = diameter / 2,
            RadiusY = diameter / 2
        });
    }

    private void BatchWire(IReadOnlyList<WorkflowPoint> route, Brush brush)
    {
        var batch = Batch(brush, route.Min(point => point.X), route.Min(point => point.Y));
        batch.Strokes.Figures.Add(WireFigure(route, batch.Origin));

        var end = route[^1];
        var tip = new Point(end.X - batch.Origin.X, end.Y - batch.Origin.Y);
        var arrow = new PathFigure { StartPoint = tip, IsFilled = true, IsClosed = true };
        arrow.Segments.Add(new LineSegment { Point = new Point(tip.X - 8, tip.Y - 4) });
        arrow.Segments.Add(new LineSegment { Point = new Point(tip.X - 8, tip.Y + 4) });
        batch.Arrows.Figures.Add(arrow);
    }

    private void FinishWireBatches()
    {
        foreach (var batch in batches.Values)
        {
            if (batch.Strokes.Figures.Count > 0)
            {
                batch.StrokeVisual = new Path
                {
                    Data = batch.Strokes,
                    Stroke = batch.Brush,
                    StrokeThickness = wireThickness,
                    StrokeLineJoin = PenLineJoin.Round
                };
                batch.Place(lines, batch.StrokeVisual);
                batch.Place(lines, new Path { Data = batch.Arrows, Fill = batch.Brush });
            }

            if (batch.Markers.Children.Count > 0)
                batch.Place(ports, new Path { Data = batch.Markers, Fill = batch.Brush });
        }
    }

    private void UpdateWireThickness(double stroke)
    {
        if (Math.Abs(wireThickness - stroke) <= 0.01) return;

        wireThickness = stroke;
        foreach (var batch in batches.Values)
            if (batch.StrokeVisual is { } path) path.StrokeThickness = stroke;
    }

    private void QueueDetailRefresh()
    {
        if (!LargeGraph || refreshQueued) return;

        refreshQueued = DispatcherQueue.TryEnqueue(() =>
        {
            refreshQueued = false;
            // Wait for ViewChanged to confirm the offsets before realizing nodes.
            // Intermediate bounds can include hundreds of off-screen controls.
            if (IsLoaded && nativeTarget is null) UpdateDetail();
        });
    }

    private void ConfigureDetail()
    {
        plot.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        plot.Tapped += OverviewTapped;
        viewport.ViewChanged += (_, args) =>
        {
            if (!args.IsIntermediate) ClearNativeTarget();
            if (summaryZoom != (int)Math.Round(EffectiveZoom * 100)) UpdateSummary();
            QueueDetailRefresh();
        };
        AutomationProperties.SetName(findStep, "Find a workflow step");
        findStep.DisplayMemberPath = nameof(WorkflowGraphNode.Name);
        findStep.TextMemberPath = nameof(WorkflowGraphNode.Name);
        findStep.TextChanged += (sender, args) =>
        {
            if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
            sender.ItemsSource = FindSuggestions(sender.Text);
        };
        findStep.QuerySubmitted += (sender, args) =>
        {
            var suggestion = args.ChosenSuggestion as WorkflowGraphNode;
            var requestedId = suggestion?.Id ?? args.QueryText;
            var chosen = FindStepById(requestedId);
            if (chosen is null)
            {
                var matches = FindSuggestions(args.QueryText);
                if (matches.Length != 1)
                {
                    sender.ItemsSource = matches;
                    sender.IsSuggestionListOpen = matches.Length > 0;
                    return;
                }
                chosen = matches[0];
            }
            RevealSearchResult(chosen.Id);
            sender.Text = string.Empty;
            sender.ItemsSource = Array.Empty<WorkflowGraphNode>();
            sender.IsSuggestionListOpen = false;
        };
    }

    private WorkflowGraphNode? FindStepById(string id) =>
        searchableNodes.FirstOrDefault(node => node.Id == id)
        ?? searchableNodes.FirstOrDefault(node => node.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private void RevealSearchResult(string id)
    {
        selected = id;
        if (hiddenByGroups.TryGetValue(id, out var parents))
        {
            foreach (var group in parents) viewedGroups[group] = false;
            focusAfterLayout = id;
            Draw(force: true);
            QueueFit();
            return;
        }
        Selection();
        FocusSelected();
    }

    private static bool MatchesSearch(WorkflowGraphNode node, string text) =>
        node.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || node.Id.Contains(text, StringComparison.OrdinalIgnoreCase);

    private WorkflowGraphNode[] FindSuggestions(string text) => string.IsNullOrWhiteSpace(text)
        ? [] : searchableNodes.Where(node => MatchesSearch(node, text)).Take(30).ToArray();

    private void ResetDetail()
    {
        detailLayer.Children.Clear();
        overviewLayer.Children.Clear();
        ClearOverview();
        detachedCards.Clear();
        realizedArea = null;
        nodesById.Clear();
        foreach (var node in graph.Nodes) nodesById[node.Id] = node;
        findStep.ItemsSource = FindSuggestions(findStep.Text);
        findStep.Visibility = searchableNodes.Count > VirtualizationThreshold || hiddenByGroups.Count > 0
            ? Visibility.Visible : Visibility.Collapsed;
        if (!LargeGraph)
        {
            detailLayer.Visibility = Visibility.Visible;
            overviewLayer.Visibility = Visibility.Collapsed;
            foreach (var node in graph.Nodes) Realize(node);
            return;
        }

        BuildOverviewCards();
        overviewSelection.BorderBrush = Theme("AccentFillColorDefaultBrush", Microsoft.UI.Colors.DodgerBlue);
        overviewSelection.BorderThickness = new Thickness(4);
        overviewLayer.Children.Add(overviewSelection);
        detailLayer.Visibility = Visibility.Collapsed;
        overviewLayer.Visibility = Visibility.Visible;
    }

    private Rect NodeRectangle(WorkflowGraphNode node)
    {
        var point = positions[node.Id];
        return new Rect(point.X - origin.X, point.Y - origin.Y, CardWidth, WorkflowDiagramLayout.CardHeight(node.Outcomes.Length));
    }

    private void OverviewTapped(object sender, TappedRoutedEventArgs args)
    {
        if (!LargeGraph || overviewLayer.Visibility != Visibility.Visible) return;
        var point = args.GetPosition(plot);
        var node = OverviewNodeAt(point);
        if (node is null) return;
        args.Handled = true;
        Choose(node.Id);
    }

    private void UpdateDetail()
    {
        if (!LargeGraph || !IsLoaded || viewport.ActualWidth <= 0 || EffectiveZoom <= 0) return;
        bool overviewMode = EffectiveZoom < OverviewThreshold;
        UpdateWireLayers();
        if (overviewMode) overviewSelection.BorderThickness = new Thickness(Math.Max(4, 1 / EffectiveZoom));
        overviewLayer.Visibility = overviewMode ? Visibility.Visible : Visibility.Collapsed;
        detailLayer.Visibility = overviewMode ? Visibility.Collapsed : Visibility.Visible;
        UpdateOverviewTypography(overviewMode);
        if (overviewMode) return;

        var view = VisibleWorldArea();
        if (Covers(realizedArea, view)) return;
        var area = Overscan(view);
        realizedArea = area;
        var visible = graph.Nodes.Where(n => Intersects(area, NodeRectangle(n))).Select(n => n.Id).ToHashSet();
        if (visible.Count == cards.Count && visible.IsSupersetOf(cards.Keys)) return;

        foreach (var id in cards.Keys.Where(id => !visible.Contains(id)).ToArray())
        {
            var card = cards[id];
            detailLayer.Children.Remove(card);
            cards.Remove(id);
            if (detachedCards.Count < 48) detachedCards[id] = card;
            else outlines.Remove(id);
        }
        foreach (var id in visible.Where(id => !cards.ContainsKey(id)))
            Realize(nodesById[id]);
        UpdateOutlines();
    }

    private static bool Intersects(Rect a, Rect b) =>
        a.Left <= b.Right && a.Right >= b.Left && a.Top <= b.Bottom && a.Bottom >= b.Top;

    private void Realize(WorkflowGraphNode node)
    {
        if (!detachedCards.Remove(node.Id, out var card)) card = CreateCard(node, node.Id == entryId);
        cards[node.Id] = card;
        detailLayer.Children.Add(card);
        Position(node.Id, positions[node.Id]);
    }

    private void UpdateOverviewSelection()
    {
        if (!LargeGraph || selected is null || !nodesById.TryGetValue(selected, out var node))
        {
            overviewSelection.Visibility = Visibility.Collapsed;
            return;
        }

        overviewSelection.Visibility = Visibility.Visible;
        var rect = NodeRectangle(node);
        Canvas.SetLeft(overviewSelection, rect.X);
        Canvas.SetTop(overviewSelection, rect.Y);
        overviewSelection.Width = rect.Width;
        overviewSelection.Height = rect.Height;
    }

    private void HighlightSelection()
    {
        highlightedWires.Children.Clear();
        if (!LargeGraph)
        {
            foreach (var (source, wires) in smallWires)
                foreach (var connection in wires) connection.StrokeThickness = source == selected ? 2.5 : 1.8;
            return;
        }
        if (selected is null || !routed.TryGetValue(selected, out var outgoing)) return;
        foreach (var (route, color) in outgoing)
        {
            var path = new PathGeometry();
            var offset = new Point(route.Min(p => p.X), route.Min(p => p.Y));
            path.Figures.Add(WireFigure(route, offset));
            var highlight = new Path
            {
                Data = path,
                Stroke = color,
                StrokeThickness = 2.5,
                StrokeLineJoin = PenLineJoin.Round,
                UseLayoutRounding = false
            };
            Canvas.SetLeft(highlight, offset.X);
            Canvas.SetTop(highlight, offset.Y);
            highlightedWires.Children.Add(highlight);
        }
    }

    private static PathFigure WireFigure(IReadOnlyList<WorkflowPoint> route, Point offset = default)
    {
        var path = new PathFigure { StartPoint = new Point(route[0].X - offset.X, route[0].Y - offset.Y), IsFilled = false };
        for (int i = 1; i < route.Count; i++) path.Segments.Add(new LineSegment { Point = new Point(route[i].X - offset.X, route[i].Y - offset.Y) });
        return path;
    }
}
