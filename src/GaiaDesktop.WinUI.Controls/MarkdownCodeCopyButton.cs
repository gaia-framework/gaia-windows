using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace GaiaDesktop.WinUI.Controls;

internal sealed partial class MarkdownCodeCopyButton : Button
{
    private readonly ReadOnlyMemory<char> _code;
    private readonly FontIcon _icon = new() { Glyph = "\uE8C8", FontSize = 15 };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
    private DispatcherQueueTimer? _feedbackTimer;

    internal MarkdownCodeCopyButton(ReadOnlyMemory<char> code)
    {
        _code = code;
        MinWidth = 32;
        MinHeight = 32;
        Padding = new Thickness(8, 3, 8, 3);
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Center;

        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        content.Children.Add(_icon);
        content.Children.Add(_status);
        Content = content;
        AutomationProperties.SetAutomationId(this, "CopyMarkdownCode");
        AutomationProperties.SetName(this, "Copy code");
        ToolTipService.SetToolTip(this, "Copy code");
        _status.Visibility = Visibility.Collapsed;

        Click += OnClick;
        Unloaded += OnUnloaded;
    }

    internal Action<string> WriteText { get; set; } = CopyToClipboard;

    private static void CopyToClipboard(string code)
    {
        var data = new DataPackage();
        data.SetText(code);
        Clipboard.SetContent(data);
        try
        {
            Clipboard.Flush();
        }
        catch (Exception ex)
        {
            // SetContent already succeeded. The data can still be pasted while the app is running.
            Debug.WriteLine(ex.Message);
        }
    }

    private void OnClick(object sender, RoutedEventArgs args)
    {
        bool copied;
        try
        {
            WriteText(_code.ToString());
            copied = true;
        }
        catch (Exception ex)
        {
            // Clipboard access can fail when another process holds it.
            Debug.WriteLine(ex.Message);
            copied = false;
        }

        string message = copied ? "Copied" : "Copy failed";
        _icon.Glyph = copied ? "\uE73E" : "\uE7BA";
        _status.Text = message;
        _status.Visibility = Visibility.Visible;
        var peer = FrameworkElementAutomationPeer.FromElement(this);
        peer?.RaiseNotificationEvent(
            copied ? AutomationNotificationKind.ActionCompleted : AutomationNotificationKind.ActionAborted,
            AutomationNotificationProcessing.MostRecent,
            message,
            "MarkdownCodeCopy");

        if (_feedbackTimer is null)
        {
            _feedbackTimer = DispatcherQueue.CreateTimer();
            _feedbackTimer.Interval = TimeSpan.FromSeconds(2);
            _feedbackTimer.IsRepeating = false;
            _feedbackTimer.Tick += OnFeedbackElapsed;
        }

        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private void OnFeedbackElapsed(DispatcherQueueTimer sender, object args) => ResetFeedback();

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        if (_feedbackTimer is not null)
        {
            _feedbackTimer.Stop();
            _feedbackTimer.Tick -= OnFeedbackElapsed;
            _feedbackTimer = null;
        }

        ResetFeedback();
    }

    private void ResetFeedback()
    {
        _icon.Glyph = "\uE8C8";
        _status.Text = string.Empty;
        _status.Visibility = Visibility.Collapsed;
    }
}
