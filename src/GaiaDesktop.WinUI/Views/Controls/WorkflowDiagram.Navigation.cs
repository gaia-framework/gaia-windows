using System;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed partial class WorkflowDiagram
{
    private readonly Canvas workspace = new() { Background = new SolidColorBrush(Colors.Transparent) };
    private uint? rightPointer;
    private Point pointerStart;
    private Point offsetStart;
    private bool draggingView;

    private void ConfigureNavigation()
    {
        ConfigureZoom();
        viewport.Content = workspace;
        viewport.SizeChanged += (_, _) =>
        {
            ResizeWorkspace();
            QueueFit();
        };
        workspace.AddHandler(PointerPressedEvent, new PointerEventHandler(StartPan), true);
        workspace.AddHandler(PointerMovedEvent, new PointerEventHandler(MovePan), true);
        workspace.AddHandler(PointerReleasedEvent, new PointerEventHandler(EndPan), true);
        workspace.PointerCaptureLost += (_, args) =>
        {
            if (ReferenceEquals(args.OriginalSource, workspace)) ClearPan(args.Pointer.PointerId);
        };
        workspace.PointerCanceled += (_, args) => ClearPan(args.Pointer.PointerId);
        AutomationProperties.SetHelpText(viewport, "Right-drag to pan. Ctrl + wheel zooms around the pointer. Fit centers the workflow.");
    }

    private void ResizeWorkspace()
    {
        if (!double.IsFinite(plot.Width) || !double.IsFinite(plot.Height)) return;
        // Leave a viewport of scrollable space on each side, even at minimum zoom.
        var horizontal = Math.Max(64, viewport.ActualWidth / viewport.MinZoomFactor);
        var vertical = Math.Max(64, viewport.ActualHeight / viewport.MinZoomFactor);
        Canvas.SetLeft(plot, horizontal);
        Canvas.SetTop(plot, vertical);
        workspace.Width = plot.Width * overview.ScaleX + horizontal * 2;
        workspace.Height = plot.Height * overview.ScaleY + vertical * 2;
        zoomLayer.Width = workspace.Width;
        zoomLayer.Height = workspace.Height;
    }

    private void StartPan(object sender, PointerRoutedEventArgs args)
    {
        CommitZoom();
        if (rightPointer is not null || args.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
        var point = args.GetCurrentPoint(viewport);
        if (!point.Properties.IsRightButtonPressed || point.Properties.IsLeftButtonPressed) return;
        rightPointer = args.Pointer.PointerId;
        pointerStart = point.Position;
        offsetStart = requestedOffset ?? new Point(viewport.HorizontalOffset, viewport.VerticalOffset);
        ClearNativeTarget();
    }

    private void MovePan(object sender, PointerRoutedEventArgs args)
    {
        if (rightPointer != args.Pointer.PointerId) return;
        var point = args.GetCurrentPoint(viewport);
        if (!point.Properties.IsRightButtonPressed)
        {
            ClearPan(args.Pointer.PointerId);
            return;
        }
        var dx = point.Position.X - pointerStart.X;
        var dy = point.Position.Y - pointerStart.Y;
        if (!draggingView)
        {
            if (dx * dx + dy * dy < 16) return;
            workspace.CapturePointer(args.Pointer);
            draggingView = true;
        }
        viewport.ChangeView(offsetStart.X - dx, offsetStart.Y - dy, null, true);
        args.Handled = true;
    }

    private void EndPan(object sender, PointerRoutedEventArgs args)
    {
        if (rightPointer != args.Pointer.PointerId) return;
        if (draggingView)
        {
            args.Handled = true;
            workspace.ReleasePointerCapture(args.Pointer);
        }
        ClearPan(args.Pointer.PointerId);
    }

    private void ClearPan(uint pointerId)
    {
        if (rightPointer != pointerId) return;
        rightPointer = null;
        draggingView = false;
    }
}
