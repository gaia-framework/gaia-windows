using Gaia.Sdk.Contracts.Services.ConnectedDevices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class RealtimeMediaDialog : ContentDialog, IDisposable
{
    private const string ViewerOrigin = "https://gaia-realtime.local";
    private readonly IRealtimeMediaService _client;
    private readonly string _sessionId;
    private readonly CancellationTokenSource _lifetime = new();
    private bool _closed;
    private bool _disposed;
    private bool _connecting;
    private bool _reconnectPending;
    private bool _viewerReady;
    private bool _suspended;
    private bool _resumePending;
    private int _generation;
    private int _attempts;

    public RealtimeMediaDialog(string sessionId, string title)
    {
        InitializeComponent();
        _sessionId = sessionId;
        _client = App.Current.ServiceHost.Services.GetRequiredService<IRealtimeMediaService>();
        DeviceTitle.Text = title;
        Loaded += Dialog_Loaded;
        Closed += Dialog_Closed;
    }

    private async void Dialog_Loaded(object sender, RoutedEventArgs e)
    {
        ResizeViewer();
        if (XamlRoot != null) XamlRoot.Changed += Root_Changed;
        try
        {
            await Viewer.EnsureCoreWebView2Async();
            if (_closed) return;
            var core = Viewer.CoreWebView2;
            var settings = core.Settings;
            settings.AreDevToolsEnabled = false;
            settings.AreDefaultContextMenusEnabled = false;
            settings.AreHostObjectsAllowed = false;
            settings.IsStatusBarEnabled = false;
            settings.AreBrowserAcceleratorKeysEnabled = false;
            settings.IsBuiltInErrorPageEnabled = false;
            core.NavigationStarting += (_, args) => { if (!IsAllowedViewerNavigation(args.Uri)) args.Cancel = true; };
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.WebMessageReceived += Viewer_WebMessageReceived;
            core.SetVirtualHostNameToFolderMapping("gaia-realtime.local", Path.Combine(AppContext.BaseDirectory, "RealtimeViewer"), CoreWebView2HostResourceAccessKind.DenyCors);
            await NavigateAsync(core);
            _viewerReady = true;
            _suspended = XamlRoot?.IsHostVisible == false;
            await ConnectAsync();
            await MonitorSessionAsync();
        }
        catch (OperationCanceledException) when (_closed)
        {
            // The viewer closed during initialization.
        }
        catch { if (!_closed) StatusText.Text = "The live viewer could not connect. Close and reopen View to retry."; }
    }

    private async void Root_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        ResizeViewer();
        var suspended = !sender.IsHostVisible;
        if (_closed || suspended == _suspended) return;
        _suspended = suspended;
        if (suspended)
        {
            DisconnectViewer("viewer paused");
            return;
        }
        try
        {
            _attempts = 0;
            if (_connecting) _resumePending = true;
            else await ConnectAsync();
        }
        catch (OperationCanceledException) when (_closed)
        {
            // Closing the viewer cancels reconnection.
        }
        catch { if (!_closed) StatusText.Text = "The live viewer could not reconnect. Close and reopen View to retry."; }
    }
    private void ResizeViewer()
    {
        ViewerLayout.Width = Math.Max(260, Math.Min(880, (XamlRoot?.Size.Width ?? 1000) - 96));
        VideoBorder.Height = Math.Max(160, Math.Min(ViewerLayout.Width * 9 / 16, (XamlRoot?.Size.Height ?? 800) - 230));
    }

    private async Task NavigateAsync(CoreWebView2 core)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Finished(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            if (args.IsSuccess) completion.TrySetResult();
            else completion.TrySetException(new InvalidOperationException("Local viewer navigation failed."));
        }
        core.NavigationCompleted += Finished;
        try
        {
            Viewer.Source = new Uri($"{ViewerOrigin}/index.html");
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(15), _lifetime.Token);
        }
        finally { core.NavigationCompleted -= Finished; }
    }

    private async Task ConnectAsync()
    {
        if (_closed || _connecting || _suspended || !_viewerReady) return;
        _connecting = true;
        var generation = _generation;
        try
        {
            var session = await _client.GetSessionAsync(_sessionId, _lifetime.Token);
            if (ConnectionExpired(generation))
                return;
            if (session.State is not ("starting" or "live" or "reconnecting")) { DisconnectViewer(session.State); return; }
            var grant = await _client.CreateViewerGrantAsync(_sessionId, _lifetime.Token);
            if (ConnectionExpired(generation))
                return;
            if (grant.ExpiresAt <= DateTimeOffset.UtcNow || !Uri.TryCreate(grant.WebsocketUrl, UriKind.Absolute, out var url) || url.Scheme is not ("ws" or "wss"))
                throw new InvalidOperationException("Viewer grant is unavailable.");
            _generation++;
            Viewer.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "connect", generation = _generation, serverUrl = grant.WebsocketUrl, token = grant.Token }));
            StatusText.Text = "Waiting for the device video track...";
        }
        finally
        {
            _connecting = false;
            if (_resumePending)
            {
                _resumePending = false;
                if (!_closed && !_suspended) await ConnectAsync();
            }
        }
    }

    private bool ConnectionExpired(int generation)
    {
        return _closed || _suspended || generation != _generation;
    }

    private async Task MonitorSessionAsync()
    {
        while (!_closed)
        {
            await Task.Delay(5_000, _lifetime.Token);
            try
            {
                var session = await _client.GetSessionAsync(_sessionId, _lifetime.Token);
                if (_closed) return;
                if (session.State is "stopped" or "failed" or "expired") { DisconnectViewer(session.State); return; }
            }
            catch (OperationCanceledException) when (_closed) { return; }
            catch { if (!_closed) StatusText.Text = "Could not refresh stream status."; }
        }
    }

    private void DisconnectViewer(string state)
    {
        _generation++;
        Viewer.CoreWebView2?.PostWebMessageAsJson("{\"type\":\"disconnect\"}");
        StatusText.Text = $"Stream {state}.";
    }

    private async void Viewer_WebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_closed || _suspended || !IsAllowedViewerNavigation(args.Source)) return;
        try
        {
            using var message = JsonDocument.Parse(args.WebMessageAsJson);
            var root = message.RootElement;
            if (!root.TryGetProperty("generation", out var generation) || !generation.TryGetInt32(out var value) || value != _generation) return;
            if (!root.TryGetProperty("type", out var type)) return;
            if (type.GetString() == "state" && root.TryGetProperty("state", out var state))
            {
                UpdateViewerState(state.GetString());
                return;
            }
            if (type.GetString() is not ("disconnected" or "stalled") || _connecting || _reconnectPending) return;
            await RetryConnectionAsync(value);
        }
        catch (OperationCanceledException) when (_closed)
        {
            // A closed viewer no longer needs the pending response.
        }
        catch { if (!_closed) StatusText.Text = "Live viewer disconnected. Close and reopen View to retry."; }
    }

    private async Task RetryConnectionAsync(int value)
    {
        if (_attempts >= 5) { StatusText.Text = "Live viewer disconnected. Close and reopen View to retry."; return; }
        _reconnectPending = true;
        _attempts++;
        try
        {
            StatusText.Text = "Reconnecting to live stream...";
            await Task.Delay(Math.Min(1000 * (1 << (_attempts - 1)), 15_000), _lifetime.Token);
            if (!_closed && value == _generation) await ConnectAsync();
        }
        finally { _reconnectPending = false; }
    }

    private void UpdateViewerState(string? state)
    {
        StatusText.Text = state switch
        {
            "live" => "Live",
            "reconnecting" => "Reconnecting to live stream...",
            _ => "Waiting for the device video track...",
        };
        if (state == "live") _attempts = 0;
    }

    private static bool IsAllowedViewerNavigation(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Equals("gaia-realtime.local", StringComparison.OrdinalIgnoreCase)
        && uri.IsDefaultPort && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
        && uri.AbsolutePath is "/" or "/index.html";

    private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args) => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _closed = true;
        _generation++;
        _lifetime.Cancel();
        if (XamlRoot != null) XamlRoot.Changed -= Root_Changed;
        if (Viewer.CoreWebView2 != null)
        {
            Viewer.CoreWebView2.WebMessageReceived -= Viewer_WebMessageReceived;
            Viewer.CoreWebView2.PostWebMessageAsJson("{\"type\":\"disconnect\"}");
        }
        // Grants live only in this WebView's memory; do not clear other viewers' shared browser profile.
        Viewer.Close();
        _lifetime.Dispose();
    }
}
