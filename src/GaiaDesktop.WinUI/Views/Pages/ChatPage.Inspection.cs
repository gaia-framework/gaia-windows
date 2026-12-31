using Gaia.Sdk.Core;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.WinUI.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using System;
using System.ComponentModel;
using Windows.System;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ChatPage
{
    private IGaiaAuthorizationNotifications? _inspectionAuthorization;
    private Window? _measurementWindow;
    private double _inspectorWidth = 440;
    private bool _inspectionLoaded;

    private async void ActivateInspection(object sender, RoutedEventArgs args)
    {
        if (_inspectionLoaded || ChatViewModel.Inspector is not { } inspector)
            return;

        _inspectionLoaded = true;
        _inspectionAuthorization = App.Current.ServiceHost.Services.GetRequiredService<IGaiaTokenProvider>() as IGaiaAuthorizationNotifications;
        if (_inspectionAuthorization != null)
            _inspectionAuthorization.AuthorizationChanged += InspectionAuthorizationChanged;

        inspector.PropertyChanged += InspectionChanged;
        await ChatViewModel.InitializeInspectorAsync();

        if (_inspectionLoaded && ChatViewModel.RenderTimings?.Sampling == true)
        {
            if (_measurementWindow == null && App.MainWindow is { } window)
            {
                _measurementWindow = window;
                window.Activated += MeasurementWindowActivated;
            }

            ChatListView.LayoutUpdated -= ObserveRenderedRows;
            ChatListView.LayoutUpdated += ObserveRenderedRows;
        }
    }

    private void MeasurementWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        // A full trip to another app can occur between two layout passes.
        if (args.WindowActivationState == WindowActivationState.Deactivated)
            ChatViewModel.RenderTimings?.Reset();
    }

    private void DeactivateInspection(object sender, RoutedEventArgs args)
    {
        _inspectionLoaded = false;
        ChatListView.LayoutUpdated -= ObserveRenderedRows;
        ChatViewModel.RenderTimings?.Reset();

        if (_measurementWindow != null)
        {
            _measurementWindow.Activated -= MeasurementWindowActivated;
            _measurementWindow = null;
        }

        if (_inspectionAuthorization != null)
            _inspectionAuthorization.AuthorizationChanged -= InspectionAuthorizationChanged;

        if (ChatViewModel.Inspector is { } inspector)
        {
            inspector.PropertyChanged -= InspectionChanged;
            inspector.Close();
        }

        InspectionContent.Content = null;
        InspectionHost.Visibility = Visibility.Collapsed;
        ArrangeInspection();
    }

    private void InspectionAuthorizationChanged()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_inspectionLoaded && ChatViewModel.Inspector is { OwnerCurrent: false } inspector)
                inspector.Dispose();
        });
    }

    private async void InspectConversation(object sender, RoutedEventArgs args)
    {
        if (ChatViewModel.CanInspectConversation && ChatViewModel.Inspector is { } inspector &&
            ChatViewModel.CurrentConversation.Id is { } id)
            await inspector.OpenConversationAsync(id);
    }

    private async void InspectStatus(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: RunStatusViewModel row } && ChatViewModel.Inspector is { } inspector)
            await inspector.OpenAsync(row.RunId);
    }

    private void InspectionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is not RunInspectorViewModel inspector)
            return;

        if (args.PropertyName == nameof(inspector.IsOpen))
        {
            UpdateInspectionVisibility(inspector);
        }

        if (inspector.IsOpen && InspectionContent.Content is RunInspectorPane pane &&
            (args.PropertyName == nameof(inspector.IsOpen) ||
            args.PropertyName == nameof(inspector.IsConversation) ||
            args.PropertyName == nameof(inspector.Conversation) ||
            (args.PropertyName == nameof(inspector.Snapshot) && inspector.Snapshot == null)))
            DispatcherQueue.TryEnqueue(() =>
            {
                if (inspector.IsOpen && pane.IsLoaded)
                    pane.FocusHeader();
            });
    }

    private void UpdateInspectionVisibility(RunInspectorViewModel inspector)
    {
        if (inspector.IsOpen)
            InspectionContent.Content ??= new RunInspectorPane { DataContext = inspector };

        InspectionHost.Visibility = inspector.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        ArrangeInspection();
        if (!inspector.IsOpen)
            ChatListView.Focus(FocusState.Programmatic);
    }

    private void InspectorHostResized(object sender, SizeChangedEventArgs args) => ArrangeInspection();

    private void ResizeDragged(object sender, DragDeltaEventArgs args)
    {
        _inspectorWidth = InspectionHost.ActualWidth - args.HorizontalChange;
        ArrangeInspection();
    }

    private void ResizeKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is VirtualKey.Left or VirtualKey.Right)
        {
            _inspectorWidth = InspectionHost.ActualWidth + (args.Key == VirtualKey.Left ? 24 : -24);
            ArrangeInspection();
            args.Handled = true;
        }
    }

    private void ArrangeInspection()
    {
        if (InspectionHost == null)
            return;

        var narrow = ChatLayout.ActualWidth < 980;
        var cover = narrow && InspectionHost.Visibility == Visibility.Visible;
        if (cover)
            ChatViewModel.RenderTimings?.Reset();

        ChatSurface.Visibility = cover ? Visibility.Collapsed : Visibility.Visible;
        InspectionResize.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumn(InspectionHost, narrow ? 0 : 1);
        Grid.SetColumnSpan(InspectionHost, narrow ? 2 : 1);
        InspectionHost.Width = narrow ? double.NaN : Math.Clamp(_inspectorWidth, 384, ChatLayout.ActualWidth - 560);
    }

    // Inspect realized, on-screen containers after layout, never the transport's text deltas.
    private void ObserveRenderedRows(object? sender, object args)
    {
        if (ChatViewModel.RenderTimings is not { AwaitingRender: true } timings)
            return;

        if (!ChatViewModel.IsRunStatusViewVisible || !ChatViewModel.IsRenderWindowActive ||
            ChatSurface.Visibility != Visibility.Visible)
        {
            // Exclude time spent away from the app instead of charging it to rendering.
            timings.Reset();
            return;
        }

        if (ChatListView.ItemsPanelRoot is not ItemsStackPanel { FirstVisibleIndex: >= 0 } panel)
            return;

        for (var i = panel.FirstVisibleIndex; i <= panel.LastVisibleIndex && i < ChatListView.Items.Count; i++)
        {
            if (ChatListView.ContainerFromIndex(i) is not ListViewItem
                { ActualHeight: > 0, IsLoaded: true, Content: ChatMessageViewModel message } container)
                continue;

            ObserveRenderedRow(timings, message, container);
        }
    }

    private static void ObserveRenderedRow(GaiaDesktop.Shared.Services.Runs.RunRenderTimings timings,
        ChatMessageViewModel message, ListViewItem container)
    {
        if (!message.HasCompanion && message.RunStatus is { } status)
            timings.Rendered(status.RunId, false, false, null);

        if (message is ToolApprovalMessageViewModel { CanSubmitDecision: true } approval)
        {
            timings.Rendered(approval.RunId, false, false, approval.Approval.ApprovalRequestId);
            return;
        }

        if (timings.RunId == null || message.SourceRunId != timings.RunId || message.IsUser ||
            !message.HasMessageBody || message.IsIncomplete || message.IsErrorMessage)
            return;

        // Markdown parsing can finish on a later layout than the container or text delta.
        var text = message.HasTextContent && FindDescendant<MarkdownRenderer>(container) is
            { ActualHeight: > 0, ActualWidth: > 0, IsLoaded: true };
        var final = (text || message.HasMedia) && !message.IsTransientRunMessage &&
            !message.IsAwaitingResponse && !message.IsStreamingText;

        if (text || message.HasMedia || message.ShowTyping)
            timings.Rendered(message.SourceRunId, text, final, null, message);
    }
}
