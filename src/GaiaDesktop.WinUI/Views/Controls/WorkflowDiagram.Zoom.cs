using System;
using System.Numerics;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed partial class WorkflowDiagram
{
    // The ScrollViewer owns native pan and pinch. During a wheel or button burst, scale
    // its child on the compositor, then rasterize once at the final native zoom.
    private readonly Canvas zoomLayer = new();
    private readonly DispatcherTimer zoomIdle = new() { Interval = TimeSpan.FromMilliseconds(110) };
    private WorkflowZoomView? preview;
    private WorkflowZoomView? nativeTarget;
    private Point? requestedOffset;
    private bool commitQueued;
    private double RequestedZoom => preview?.Scale ?? nativeTarget?.Scale ?? EffectiveZoom;

    private void ConfigureZoom()
    {
        zoomLayer.Children.Add(plot);
        workspace.Children.Add(zoomLayer);
        zoomIdle.Tick += (_, _) => CommitZoom();
        workspace.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(WheelZoom), true);
    }

    private void WheelZoom(object sender, PointerRoutedEventArgs args)
    {
        if (!LargeGraph || args.Handled || !args.KeyModifiers.HasFlag(VirtualKeyModifiers.Control))
        {
            CommitZoom();
            return;
        }

        var point = args.GetCurrentPoint(viewport);
        var delta = point.Properties.MouseWheelDelta;
        if (delta == 0 || point.Properties.IsHorizontalMouseWheel || draggingView) return;

        args.Handled = true;
        Zoom(RequestedZoom * Math.Pow(1.25, delta / 120.0), pointer: point.Position);
    }

    private void Zoom(double scale, Point? center = null, Point? pointer = null)
    {
        if (!double.IsFinite(scale) || viewport.ActualWidth <= 24 || viewport.ActualHeight <= 16) return;

        var minimum = Math.Max(0.0001, Math.Min(viewport.MinZoomFactor, FitScale()));
        var target = Math.Clamp(scale, minimum, viewport.MaxZoomFactor);
        if (center is { } focus)
        {
            ApplyZoom(target, focus);
            return;
        }

        var halfWidth = viewport.ActualWidth / 2;
        var halfHeight = viewport.ActualHeight / 2;
        var offset = pointer is { } cursor
            ? new WorkflowPoint(cursor.X - halfWidth, cursor.Y - halfHeight)
            : default;
        var middle = new WorkflowPoint(
            (viewport.HorizontalOffset + halfWidth) / viewport.ZoomFactor,
            (viewport.VerticalOffset + halfHeight) / viewport.ZoomFactor);
        var rendered = new WorkflowZoomView(EffectiveZoom, new WorkflowPoint(
            (middle.X - Canvas.GetLeft(plot)) / overview.ScaleX,
            (middle.Y - Canvas.GetTop(plot)) / overview.ScaleY));
        var next = (preview ?? nativeTarget ?? rendered).ZoomAt(target, offset);
        if (!LargeGraph || !IsLoaded)
        {
            ApplyZoom(next.Scale, new Point(next.Center.X, next.Center.Y));
            return;
        }

        preview = next;
        if (nativeTarget is null && CanPreview(next))
        {
            ElementCompositionPreview.GetElementVisual(zoomLayer).TransformMatrix =
                next.PreviewFrom(rendered, middle, viewport.ZoomFactor);
            zoomIdle.Stop();
            zoomIdle.Start();
            return;
        }

        // Combine wheel ticks arriving before the next layout. Reading the ScrollViewer's
        // old offsets between these ticks would lose both scale and the pointer anchor.
        if (commitQueued) return;
        commitQueued = DispatcherQueue.TryEnqueue(() =>
        {
            commitQueued = false;
            CommitZoom();
        });
        if (!commitQueued) CommitZoom();
    }

    private bool CanPreview(WorkflowZoomView next)
    {
        // Commit when switching detail levels or stretching the current rendering too far.
        var ratio = next.Scale / EffectiveZoom;
        var hasLabels = EffectiveZoom is >= LabelThreshold and < OverviewThreshold;
        if (ratio < 0.55 || ratio > (hasLabels ? 2.5 : 1.8)) return false;
        if (EffectiveZoom >= OverviewThreshold && next.Scale < OverviewThreshold) return false;
        if (next.Scale < LabelThreshold || EffectiveZoom < LabelThreshold)
            return next.Scale < LabelThreshold && EffectiveZoom < LabelThreshold;

        var area = EffectiveZoom < OverviewThreshold ? labelArea : realizedArea;
        var width = viewport.ActualWidth / next.Scale;
        var height = viewport.ActualHeight / next.Scale;
        return Covers(area, new Rect(next.Center.X - width / 2, next.Center.Y - height / 2, width, height));
    }

    private void CommitZoom()
    {
        if (preview is { } next)
            ApplyZoom(next.Scale, new Point(next.Center.X, next.Center.Y));
    }

    private void ApplyZoom(double effective, Point anchor)
    {
        ResetZoomPreview();

        // ScrollViewer stops at 10%. Below that the overview supplies the extra scale.
        var scale = Math.Min(1, effective / viewport.MinZoomFactor);
        var zoom = (float)(effective / scale);
        var resize = Math.Abs(overview.ScaleX - scale) > 0.000001;

        if (resize)
        {
            overview.ScaleX = overview.ScaleY = scale;
            ResizeWorkspace();
        }

        var x = (Canvas.GetLeft(plot) + anchor.X * overview.ScaleX) * zoom - viewport.ActualWidth / 2;
        var y = (Canvas.GetTop(plot) + anchor.Y * overview.ScaleY) * zoom - viewport.ActualHeight / 2;

        // Only force a layout if the old extent would clip the requested center.
        // The normal Fit path can let Windows size and scroll in one pass.
        if (resize && (x + viewport.ActualWidth > viewport.ExtentWidth * zoom ||
                       y + viewport.ActualHeight > viewport.ExtentHeight * zoom))
            viewport.UpdateLayout();

        nativeTarget = new WorkflowZoomView(effective, new WorkflowPoint(anchor.X, anchor.Y));
        requestedOffset = new Point(x, y);
        if (!viewport.ChangeView(x, y, zoom, true) || AtTarget(x, y, zoom)) ClearNativeTarget();
        QueueDetailRefresh();
    }

    private bool AtTarget(double x, double y, float zoom) =>
        Math.Abs(viewport.ZoomFactor - zoom) < 0.000001 &&
        Math.Abs(viewport.HorizontalOffset - x) < 0.5 &&
        Math.Abs(viewport.VerticalOffset - y) < 0.5;

    private void ResetZoomState()
    {
        ResetZoomPreview();
        ClearNativeTarget();
    }

    private void ClearNativeTarget()
    {
        nativeTarget = null;
        requestedOffset = null;
    }

    private void ResetZoomPreview()
    {
        if (preview is null) return;

        zoomIdle.Stop();
        preview = null;
        ElementCompositionPreview.GetElementVisual(zoomLayer).TransformMatrix = Matrix4x4.Identity;
    }
}
