using GaiaDesktop.WinUI.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Common.Behaviors;

/// <summary>Keeps a form's scrolling region inside its window, including after a resize.</summary>
public sealed class DialogViewportBehavior : DependencyObject
{
    public static readonly DependencyProperty ContentWidthProperty = DependencyProperty.RegisterAttached(
        "ContentWidth", typeof(double), typeof(DialogViewportBehavior), new PropertyMetadata(0d, OnContentWidthChanged));

    public static readonly DependencyProperty ContentHeightProperty = DependencyProperty.RegisterAttached(
        "ContentHeight", typeof(double), typeof(DialogViewportBehavior), new PropertyMetadata(640d, OnContentHeightChanged));

    private static readonly DependencyProperty SubscriptionProperty = DependencyProperty.RegisterAttached(
        "Subscription", typeof(DialogViewportBehavior), typeof(DialogViewportBehavior), new PropertyMetadata(null));

    private readonly ContentDialog _dialog;
    private XamlRoot? _root;

    private DialogViewportBehavior(ContentDialog dialog)
    {
        _dialog = dialog;
    }

    public static double GetContentWidth(DependencyObject element) => (double)element.GetValue(ContentWidthProperty);

    public static void SetContentWidth(DependencyObject element, double value) => element.SetValue(ContentWidthProperty, value);

    public static double GetContentHeight(DependencyObject element) => (double)element.GetValue(ContentHeightProperty);

    public static void SetContentHeight(DependencyObject element, double value) => element.SetValue(ContentHeightProperty, value);

    private static void OnContentWidthChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not ContentDialog dialog)
        {
            return;
        }

        dialog.Loaded -= OnLoaded;
        dialog.Unloaded -= OnUnloaded;
        dialog.Opened -= OnOpened;
        dialog.Closed -= OnClosed;

        if (dialog.GetValue(SubscriptionProperty) is DialogViewportBehavior previous)
        {
            previous.Detach();
        }

        dialog.ClearValue(SubscriptionProperty);

        if ((double)args.NewValue > 0)
        {
            dialog.Loaded += OnLoaded;
            dialog.Unloaded += OnUnloaded;
            dialog.Opened += OnOpened;
            dialog.Closed += OnClosed;

            if (dialog.IsLoaded)
            {
                Attach(dialog);
            }
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs args) => Attach((ContentDialog)sender);

    private static void OnContentHeightChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender.GetValue(SubscriptionProperty) is DialogViewportBehavior subscription)
        {
            subscription.Resize();
        }
    }

    private static void OnOpened(ContentDialog dialog, ContentDialogOpenedEventArgs args) => Attach(dialog);

    private static void OnClosed(ContentDialog dialog, ContentDialogClosedEventArgs args) => Release(dialog);

    private static void Attach(ContentDialog dialog)
    {
        if (dialog.GetValue(SubscriptionProperty) is DialogViewportBehavior existing)
        {
            if (existing._root == dialog.XamlRoot)
            {
                existing.Resize();
                return;
            }

            existing.Detach();
        }

        var subscription = new DialogViewportBehavior(dialog) { _root = dialog.XamlRoot };
        dialog.SetValue(SubscriptionProperty, subscription);

        if (subscription._root != null)
        {
            subscription._root.Changed += subscription.OnRootChanged;
        }

        subscription.Resize();
    }

    private static void OnUnloaded(object sender, RoutedEventArgs args)
    {
        Release((ContentDialog)sender);
    }

    private static void Release(ContentDialog dialog)
    {
        if (dialog.GetValue(SubscriptionProperty) is DialogViewportBehavior subscription)
        {
            subscription.Detach();
            dialog.ClearValue(SubscriptionProperty);
        }
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Resize();

    private void Resize()
    {
        if (_root == null || _dialog.Content is not FrameworkElement content)
        {
            return;
        }

        var bounds = DialogViewport.Constrain(
            _root.Size.Width, _root.Size.Height, GetContentWidth(_dialog), GetContentHeight(_dialog));
        content.Width = bounds.Width;
        content.MaxHeight = bounds.Height;
    }

    private void Detach()
    {
        if (_root != null)
        {
            _root.Changed -= OnRootChanged;
            _root = null;
        }
    }
}
