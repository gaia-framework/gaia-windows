using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Text.Json.Nodes;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using WrapPanel = CommunityToolkit.WinUI.Controls.WrapPanel;

namespace GaiaDesktop.WinUI.Views.Controls;

internal sealed class WorkflowDiagramRequest<T>(T value) : EventArgs
{
    public T Value { get; } = value;
}

public sealed partial class WorkflowDiagram : Grid
{
    private const double CardWidth = WorkflowDiagramLayout.CardWidth;
    private readonly Canvas plot = new() { UseLayoutRounding = false };
    private readonly ScaleTransform overview = new();
    private double EffectiveZoom => viewport.ZoomFactor * overview.ScaleX;
    private readonly Canvas lines = new() { IsHitTestVisible = false, UseLayoutRounding = false };
    private readonly Canvas ports = new() { IsHitTestVisible = false, UseLayoutRounding = false };
    private readonly Dictionary<string, Border> outlines = [];
    private readonly ScrollViewer viewport = new()
    {
        ZoomMode = ZoomMode.Enabled, MinZoomFactor = 0.1f, MaxZoomFactor = 3,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Enabled
    };
    private readonly TextBlock connectLabel = new();
    private readonly Button wire;
    private readonly Button inspect = Command("Inspect", "\uE70F");
    private readonly Button groups = Command("Groups", "\uE8F1");
    private readonly Dictionary<string, bool> viewedGroups = [];
    private readonly Dictionary<string, List<string>> hiddenByGroups = [];
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Dictionary<string, Grid> cards = [];
    private readonly Dictionary<string, Point> positions = [];
    private WorkflowGraphProjection graph = new([], []);
    private IReadOnlyList<WorkflowGraphNode> searchableNodes = [];
    private string? focusAfterLayout;
    private WorkflowsPageViewModel? model;
    private WorkflowsPageViewModel? renderedModel;
    private string? renderedDraft;
    private string? renderedWorkflowId;
    private bool renderedEditable;
    private int viewGeneration;
    private string? selected;
    private string? from;
    private string? outcome;
    private Point origin;

    internal event EventHandler<WorkflowDiagramRequest<string>>? InspectRequested;
    internal event EventHandler<WorkflowDiagramRequest<(string Kind, string? Selected)>>? AddRequested;
    internal event EventHandler<WorkflowDiagramRequest<string>>? RemoveRequested;

    public WorkflowDiagram()
    {
        wire = Command("Connect", "\uE71B", connectLabel);
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        var toolbar = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 4, Margin = new Thickness(0, 0, 0, 6) };
        var editing = new WrapPanel { HorizontalSpacing = 2, VerticalSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var navigation = new WrapPanel { HorizontalSpacing = 2, VerticalSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(toolbar, "Workflow designer commands");
        var add = Command("Add step", "\uE710");
        add.Click += (_, _) =>
        {
            if (model?.CanEdit != true) return;
            var menu = new MenuFlyout();
            foreach (var kind in model.AllowedKinds)
            {
                var entry = new MenuFlyoutItem { Text = kind };
                entry.Click += (_, _) => AddRequested?.Invoke(this, new((kind, selected)));
                menu.Items.Add(entry);
            }
            menu.ShowAt(add);
        };
        editing.Children.Add(add);
        editing.Children.Add(inspect);
        editing.Children.Add(wire);
        editing.Children.Add(groups);
        toolbar.Children.Add(editing);
        var separator = new Border { Width = 1, Height = 20, Background = CardStroke, VerticalAlignment = VerticalAlignment.Center };
        toolbar.Children.Add(separator);
        navigation.Children.Add(arrange);
        navigation.Children.Add(Tool("Fit", "Fit workflow to canvas", "\uE9A6", Fit));
        navigation.Children.Add(Tool("Zoom out", "Zoom out", "\uE71F", () => Zoom(EffectiveZoom / 1.25)));
        navigation.Children.Add(Tool("Zoom in", "Zoom in", "\uE8A3", () => Zoom(EffectiveZoom * 1.25)));
        navigation.Children.Add(Tool("100%", "Show selected step at 100%", "\uE9A6", FocusSelected));
        toolbar.Children.Add(navigation);
        toolbar.Children.Add(findStep);
        navigation.LayoutUpdated += (_, _) =>
        {
            if (!toolbar.IsLoaded || !navigation.IsLoaded) return;
            var secondRow = navigation.TransformToVisual(toolbar).TransformPoint(new Point()).Y > 1;
            var showSeparator = !secondRow;
            if ((separator.Opacity > 0.5) != showSeparator) separator.Opacity = showSeparator ? 1 : 0;
        };
        arrange.Click += (_, _) => Arrange();
        Children.Add(toolbar);
        plot.RenderTransform = overview;
        ConfigureDetail();
        ConfigureNavigation();
        plot.SizeChanged += (_, _) => QueueFit();
        ConfigureCanvas();
        ConfigureOverviewHint();
        AutomationProperties.SetName(viewport, "Workflow diagram");
        AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        inspect.Click += (_, _) =>
        {
            if (selected is { } id) InspectRequested?.Invoke(this, new(id));
        };
        wire.Click += (_, _) => ChoosePort();
        Loaded += (_, _) => Attach(DataContext as WorkflowsPageViewModel);
        Unloaded += (_, _) => Attach(null);
        DataContextChanged += (_, args) =>
        {
            if (IsLoaded) Attach(args.NewValue as WorkflowsPageViewModel);
        };
        ActualThemeChanged += (_, _) =>
        {
            if (IsLoaded) Draw(force: true);
        };
    }

    private static Button Tool(string label, string description, string glyph, Action perform)
    {
        var button = Command(label, glyph);
        AutomationProperties.SetName(button, description);
        ToolTipService.SetToolTip(button, description);
        button.Click += (_, _) => perform();
        return button;
    }

    private static Brush Theme(string name, Windows.UI.Color fallback) =>
        Application.Current.Resources.TryGetValue(name, out var resource) && resource is Brush brush ? brush : new SolidColorBrush(fallback);

    private void Attach(WorkflowsPageViewModel? value)
    {
        if (model is not null) model.PropertyChanged -= Changed;
        model = value;
        if (model is null) return;
        model.PropertyChanged += Changed;
        Draw();
    }

    private void Changed(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(WorkflowsPageViewModel.Draft) or nameof(WorkflowsPageViewModel.CanEdit)) Draw();
    }

    private void Draw(bool force = false)
    {
        if (model is null) return;
        if (!force && ReferenceEquals(model, renderedModel) && model.Draft == renderedDraft &&
            model.CanEdit == renderedEditable && model.Current?.Id == renderedWorkflowId) return;
        bool changedWorkflow = !ReferenceEquals(renderedModel, model) || renderedWorkflowId != model.Current?.Id;
        bool changedAccess = renderedEditable != model.CanEdit;
        if (changedWorkflow)
        {
            selected = null;
            focusAfterLayout = null;
            viewedGroups.Clear();
            findStep.Text = string.Empty;
            viewGeneration++;
        }
        renderedModel = model;
        renderedDraft = model.Draft;
        renderedEditable = model.CanEdit;
        renderedWorkflowId = model.Current?.Id;
        JsonObject definition;
        try { definition = WorkflowDraftEditor.Parse(model.Draft); }
        catch (Exception) { definition = new(); }
        graph = WorkflowGraphProjection.Read(definition);
        searchableNodes = graph.Nodes;
        ConfigureGroups(definition);
        if (hiddenByGroups.Count > 0)
        {
            graph = new(graph.Nodes.Where(n => !hiddenByGroups.ContainsKey(n.Id)).ToList(),
                graph.Edges.Where(edge => !hiddenByGroups.ContainsKey(edge.From) && !hiddenByGroups.ContainsKey(edge.To)).ToList());
        }
        if (changedWorkflow || changedAccess || !model.CanEdit ||
            !graph.Nodes.Any(n => n.Id == from && n.Outcomes.Contains(outcome)))
        {
            from = null;
            outcome = null;
        }
        entryId = definition["entry"]?.ToString();
        if (!graph.Nodes.Any(node => node.Id == selected))
            selected = graph.Nodes.FirstOrDefault(node => node.Id == entryId)?.Id;
        origin = new Point(Math.Min(0, graph.Nodes.Select(n => n.X).DefaultIfEmpty().Min()), Math.Min(0, graph.Nodes.Select(n => n.Y).DefaultIfEmpty().Min()));
        var fingerprint = model.Current?.Id + "|" + string.Join("|", graph.Nodes.Select(n => n.Id)) + "|" + string.Join("|", graph.Edges.Select(e => e.Label));
        var topologyChanged = fingerprint != topology;
        topology = fingerprint;
        arrange.IsEnabled = model.CanEdit && graph.Nodes.Count > 1;
        cards.Clear();
        outlines.Clear();
        positions.Clear();
        plot.Children.Clear();
        plot.Children.Add(guides);
        plot.Children.Add(lines);
        plot.Children.Add(highlightedWires);
        plot.Children.Add(overviewLayer);
        plot.Children.Add(detailLayer);
        foreach (var node in graph.Nodes)
            positions.Add(node.Id, new Point(node.X, node.Y));
        plot.Children.Add(ports);
        ResetDetail();
        Resize();
        DrawGuides();
        DrawLines();
        Selection();
        if (topologyChanged) QueueFit();
        else UpdateDetail();
    }

    private void ConfigureGroups(JsonObject definition)
    {
        hiddenByGroups.Clear();
        var menu = new MenuFlyout();
        var existing = WorkflowStepGroups.Read(definition);
        if (model?.CanEdit == true && definition["nodes"] is JsonArray) AddGroupCommands(menu, existing);
        foreach (var group in existing)
        {
            if (group["id"]?.ToString() is not { } id) continue;
            var collapsed = viewedGroups.GetValueOrDefault(id, group["collapsed"]?.GetValue<bool>() ?? false);
            var item = new MenuFlyoutItem { Text = (collapsed ? "Expand " : "Collapse ") + (group["label"]?.ToString() ?? id) };
            item.Click += (_, _) =>
            {
                if (model?.CanEdit == true)
                {
                    viewedGroups.Remove(id);
                    group["collapsed"] = !collapsed;
                    var draft = WorkflowDraftEditor.Show(definition);
                    if (model.Draft == draft) Draw(force: true);
                    else model.Draft = draft;
                }
                else
                {
                    viewedGroups[id] = !collapsed;
                    Draw(force: true);
                }
            };
            menu.Items.Add(item);
            if (collapsed && group["nodeIds"] is JsonArray ids)
            {
                foreach (var nodeId in ids.OfType<JsonValue>().Select(value => value.ToString()))
                {
                    if (!hiddenByGroups.TryGetValue(nodeId, out var parents)) hiddenByGroups[nodeId] = parents = [];
                    parents.Add(id);
                }
            }
        }
        groups.Visibility = menu.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        groups.Flyout = menu;
    }

    private Grid CreateCard(WorkflowGraphNode node, bool entry)
    {
        var headerHeight = WorkflowDiagramLayout.CardHeaderHeight(node.Outcomes.Length);
        var card = new Grid
        {
            Width = CardWidth, Height = WorkflowDiagramLayout.CardHeight(node.Outcomes.Length),
            CornerRadius = new CornerRadius(10), Background = CardFill
        };
        var select = new Button
        {
            Content = Header(node, entry), HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top, Height = headerHeight,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 26, 0), Padding = new Thickness(12, 4, 2, 4),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0)
        };
        AutomationProperties.SetName(select, node.Name + ", " + (entry ? "entry, " : "") + node.Kind);
        ToolTipService.SetToolTip(select, node.Name + "\n" + node.Id);
        select.Click += (_, _) => Choose(node.Id);
        var menu = new MenuFlyout();
        var edit = new MenuFlyoutItem { Text = "Inspect step" };
        edit.Click += (_, _) => InspectRequested?.Invoke(this, new(node.Id));
        menu.Items.Add(edit);
        if (model?.CanEdit == true)
        {
            var entryCommand = new MenuFlyoutItem { Text = "Set as entry" };
            entryCommand.Click += (_, _) => model?.SetEntry(node.Id);
            var remove = new MenuFlyoutItem { Text = "Remove step", IsEnabled = model?.Targets.Count > 1 };
            remove.Click += (_, _) => RemoveRequested?.Invoke(this, new(node.Id));
            menu.Items.Add(entryCommand);
            menu.Items.Add(remove);
        }
        select.ContextFlyout = menu;
        select.KeyDown += (_, e) => Keyboard(node, e);
        card.Children.Add(select);
        if (model?.CanEdit == true)
        {
            var grip = new Thumb
            {
                Width = 24, Height = 38, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, (headerHeight - 38) / 2, 3, 0),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0), Opacity = 0.02
            };
            AutomationProperties.SetName(grip, "Move " + node.Name);
            ToolTipService.SetToolTip(grip, "Drag to move. Use arrow keys on the step to adjust its position.");
            card.Children.Add(grip);
            var glyph = new FontIcon
            {
                Glyph = "\uE700", FontSize = 12, Opacity = 0.65, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Height = 18, Margin = new Thickness(0, (headerHeight - 18) / 2, 10, 0)
            };
            card.Children.Add(glyph);
            var start = new Point();
            grip.DragStarted += (_, _) =>
            {
                start = positions[node.Id];
                selected = node.Id;
                Selection();
            };
            grip.DragDelta += (_, e) =>
            {
                var now = positions[node.Id];
                Position(node.Id, new Point(now.X + e.HorizontalChange, now.Y + e.VerticalChange));
                DrawLines();
            };
            grip.DragCompleted += (_, e) =>
            {
                var point = positions[node.Id];
                if (e.Canceled)
                {
                    Position(node.Id, start);
                    DrawLines();
                }
                else if (point != start) model?.MoveStep(node.Id, point.X, point.Y);
            };
        }
        AddPortRows(card, node);
        var outline = new Border { CornerRadius = new CornerRadius(10), IsHitTestVisible = false };
        outlines.Add(node.Id, outline);
        card.Children.Add(outline);
        return card;
    }

    private void Choose(string id)
    {
        var focusOnSelection = from is null && EffectiveZoom < 0.65;
        if (from is not null && outcome is not null && model?.CanEdit == true)
        {
            if (from == id) return;
            model.Route(from, outcome, id);
            from = null;
            outcome = null;
        }
        selected = id;
        Selection();
        if (focusOnSelection) FocusSelected();
    }

    private void Selection()
    {
        UpdateOutlines();
        UpdateOverviewSelection();
        HighlightSelection();
        var node = graph.Nodes.FirstOrDefault(n => n.Id == selected);
        inspect.IsEnabled = node is not null;
        var action = from is null ? "Connect" : "Cancel connection";
        connectLabel.Text = action;
        AutomationProperties.SetName(wire, action);
        wire.IsEnabled = model?.CanEdit == true && (from is not null || node?.Outcomes.Length > 0);
        var stepCount = graph.Nodes.Count;
        var edgeCount = graph.Edges.Count;
        summary.Text = $"{stepCount} {(stepCount == 1 ? "step" : "steps")}  ·  {edgeCount} {(edgeCount == 1 ? "connection" : "connections")}";
        status.Text = from is not null ? "Select the destination for “" + outcome + "”."
            : node is not null ? "Selected · " + node.Name : "Select a step to inspect it.";
    }

    private void CancelConnection()
    {
        from = null;
        outcome = null;
        Selection();
    }

    private void ChoosePort()
    {
        if (from is not null)
        {
            CancelConnection();
            return;
        }
        var node = graph.Nodes.FirstOrDefault(n => n.Id == selected);
        if (node is null) return;
        var menu = new MenuFlyout();
        foreach (var port in node.Outcomes)
        {
            var choice = new MenuFlyoutItem { Text = port };
            choice.Click += (_, _) =>
            {
                from = node.Id;
                outcome = port;
                Selection();
            };
            menu.Items.Add(choice);
        }
        menu.ShowAt(wire);
    }

    private void Keyboard(WorkflowGraphNode node, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            CancelConnection();
            return;
        }
        if (model?.CanEdit != true) return;
        var (dx, dy) = e.Key switch { VirtualKey.Left => (-16, 0), VirtualKey.Right => (16, 0), VirtualKey.Up => (0, -16), VirtualKey.Down => (0, 16), _ => (0, 0) };
        if (dx == 0 && dy == 0) return;
        e.Handled = true;
        selected = node.Id;
        model.MoveStep(node.Id, node.X + dx, node.Y + dy);
        if (cards.TryGetValue(node.Id, out var card) && card.Children[0] is Button button) button.Focus(FocusState.Keyboard);
    }

    private void Position(string id, Point point)
    {
        positions[id] = point;
        Canvas.SetLeft(cards[id], point.X - origin.X);
        Canvas.SetTop(cards[id], point.Y - origin.Y);
    }

    private void Resize()
    {
        plot.Width = Math.Max(260, positions.Values.Select(p => p.X).DefaultIfEmpty().Max() - origin.X + CardWidth + 56);
        plot.Height = Math.Max(180, graph.Nodes.Select(n => positions[n.Id].Y + WorkflowDiagramLayout.CardHeight(n.Outcomes.Length)).DefaultIfEmpty().Max() - origin.Y + 54);
        detailLayer.Width = overviewLayer.Width = overviewLabels.Width = plot.Width;
        detailLayer.Height = overviewLayer.Height = overviewLabels.Height = plot.Height;
        ResizeWorkspace();
    }

    private void DrawLines()
    {
        lines.Children.Clear();
        ports.Children.Clear();
        routed.Clear();
        ResetWireBatches();
        var nodes = graph.Nodes.ToDictionary(n => n.Id);
        var rectangles = graph.Nodes.Select(n => new WorkflowCardBounds(positions[n.Id].X - origin.X, positions[n.Id].Y - origin.Y,
            CardWidth, WorkflowDiagramLayout.CardHeight(n.Outcomes.Length))).ToList();
        var router = new WorkflowWireRouter(rectangles);
        foreach (var node in graph.Nodes)
        {
            for (var port = 0; port < node.Outcomes.Length; port++)
                AddMarker(OutputPort(node.Id, port), PortColor(node.Outcomes[port]));
        }
        foreach (var incoming in graph.Edges.GroupBy(edge => edge.To))
        {
            var target = positions[incoming.Key];
            var edges = incoming.OrderBy(edge => positions[edge.From].Y).ThenBy(edge => Array.IndexOf(nodes[edge.From].Outcomes, edge.Outcome)).ToList();
            for (var i = 0; i < edges.Count; i++)
            {
                var edge = edges[i];
                var lane = Math.Max(0, Array.IndexOf(nodes[edge.From].Outcomes, edge.Outcome));
                var a = OutputPort(edge.From, lane);
                var spread = Math.Min(14, 40.0 / Math.Max(1, edges.Count - 1));
                var headerCenter = WorkflowDiagramLayout.CardHeaderHeight(nodes[incoming.Key].Outcomes.Length) / 2;
                var b = new WorkflowPoint(target.X - origin.X, target.Y - origin.Y + headerCenter + (i - (edges.Count - 1) / 2.0) * spread);
                var route = router.Route(a, b, lane);
                if (route.Count > 1) PaintWire(edge.From, route, PortColor(edge.Outcome));
                AddMarker(b, CardStroke, 7);
            }
        }
        FinishWireBatches();
        HighlightSelection();
    }

    private WorkflowPoint OutputPort(string id, int lane)
    {
        var source = positions[id];
        return new WorkflowPoint(source.X - origin.X + CardWidth, source.Y - origin.Y + WorkflowDiagramLayout.PortY(lane));
    }

    private void AddMarker(WorkflowPoint center, Brush fill, double diameter = 9)
    {
        if (LargeGraph)
        {
            BatchMarker(center, fill, diameter);
            return;
        }
        var marker = Port(fill, diameter);
        marker.UseLayoutRounding = false;
        Canvas.SetLeft(marker, center.X - diameter / 2);
        Canvas.SetTop(marker, center.Y - diameter / 2);
        ports.Children.Add(marker);
    }

    private void PaintWire(string sourceId, IReadOnlyList<WorkflowPoint> route, Brush brush)
    {
        if (!routed.TryGetValue(sourceId, out var source)) routed[sourceId] = source = [];
        source.Add((route, brush));
        if (LargeGraph)
        {
            BatchWire(route, brush);
            return;
        }
        var line = new Polyline
        {
            UseLayoutRounding = false,
            Stroke = brush, StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        foreach (var p in route) line.Points.Add(new Point(p.X, p.Y));
        lines.Children.Add(line);
        if (!smallWires.TryGetValue(sourceId, out var wires)) smallWires[sourceId] = wires = [];
        wires.Add(line);
        var end = route[^1];
        lines.Children.Add(new Polygon
        {
            Fill = brush,
            Points = [new Point(end.X, end.Y), new Point(end.X - 8, end.Y - 4), new Point(end.X - 8, end.Y + 4)]
        });
    }

    public void QueueFit()
    {
        if (fitQueued) return;
        fitQueued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            fitQueued = false;
            if (!IsLoaded || Visibility != Visibility.Visible || viewport.ActualWidth <= 0 || viewport.ActualHeight <= 0) return;
            var target = focusAfterLayout;
            focusAfterLayout = null;
            if (target is not null && target == selected) FocusSelected();
            else Fit();
        });
    }

    private void Fit()
    {
        if (plot.Width <= 0 || plot.Height <= 0 || viewport.ActualWidth <= 0 || viewport.ActualHeight <= 0) return;
        Zoom(Math.Min(1.52, FitScale()), new Point(plot.Width / 2, plot.Height / 2));
    }

    private double FitScale() => Math.Min((viewport.ActualWidth - 24) / plot.Width, (viewport.ActualHeight - 16) / plot.Height);

    private void FocusSelected()
    {
        if (selected is null || !nodesById.TryGetValue(selected, out var node)) return;
        var rect = NodeRectangle(node);
        Zoom(1, new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
    }

    private void Zoom(double scale, Point? center = null)
    {
        if (!double.IsFinite(scale) || viewport.ActualWidth <= 24 || viewport.ActualHeight <= 16) return;
        var left = Canvas.GetLeft(plot);
        var top = Canvas.GetTop(plot);
        var anchor = center ?? new Point(
            ((viewport.HorizontalOffset + viewport.ActualWidth / 2) / viewport.ZoomFactor - left) / overview.ScaleX,
            ((viewport.VerticalOffset + viewport.ActualHeight / 2) / viewport.ZoomFactor - top) / overview.ScaleY);
        var effective = Math.Clamp(scale, Math.Max(0.0001, Math.Min(viewport.MinZoomFactor, FitScale())), viewport.MaxZoomFactor);
        // The native ScrollViewer bottoms out at 10%. Scale only the overview to fit larger graphs.
        var nextScale = Math.Min(1, effective / viewport.MinZoomFactor);
        var extentChanged = Math.Abs(overview.ScaleX - nextScale) > 0.000001;
        if (extentChanged)
        {
            overview.ScaleX = overview.ScaleY = nextScale;
            ResizeWorkspace();
        }
        var zoom = (float)(effective / overview.ScaleX);
        var x = (left + anchor.X * overview.ScaleX) * zoom - viewport.ActualWidth / 2;
        var y = (top + anchor.Y * overview.ScaleY) * zoom - viewport.ActualHeight / 2;
        var generation = ++viewGeneration;
        viewport.ChangeView(x, y, zoom, true);
        if (LargeGraph) UpdateDetail();
        if (extentChanged && center.HasValue)
        {
            // The first change may be constrained by the previous scroll extent. Recenter once layout commits.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (generation != viewGeneration || !IsLoaded) return;
                viewport.UpdateLayout();
                viewport.ChangeView(x, y, zoom, true);
                UpdateDetail();
            });
        }
    }
}
