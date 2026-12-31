using Gaia.Sdk.Core;
using GaiaDesktop.WinUI.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class ComputerDesktopDialog : ContentDialog, IDisposable
{
    private const string ViewerAddress = "https://gaia-desktop.local/index.html";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };
    private readonly IGaiaTokenProvider _tokens;
    private readonly IGaiaAuthRefreshHandler _refresh;
    private readonly IGaiaAuthorizationNotifications? _authorization;
    private readonly Uri _api;
    private readonly Uri _website;
    private readonly string _workspaceId;
    private readonly string _workspacePath;
    private readonly Dictionary<Guid, Transfer> _transfers = [];
    private XamlRoot? _viewerRoot;
    private bool _closed;

    public ComputerDesktopDialog(string workspaceId)
    {
        InitializeComponent();
        var services = App.Current.ServiceHost.Services;
        _workspaceId = workspaceId;
        _workspacePath = "/workspaces/runs/" + Uri.EscapeDataString(workspaceId);
        var endpoint = services.GetRequiredService<IGaiaEndpointProvider>();
        _api = new Uri(endpoint.ApiBaseUrl.TrimEnd('/') + "/");
        var profile = services.GetService<GaiaDesktop.Services.Authentication.DesktopServerSelection>()?.Current?.Profile;
        _website = profile is null ? _api : new Uri(profile.Website);
        _tokens = services.GetRequiredService<IGaiaTokenProvider>();
        _refresh = services.GetRequiredService<IGaiaAuthRefreshHandler>();
        _authorization = _tokens as IGaiaAuthorizationNotifications;
        if (_authorization is not null) _authorization.AuthorizationChanged += AuthorizationChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (_closed || _viewerRoot != null) return;

        _viewerRoot = XamlRoot;
        _viewerRoot.Changed += ResizeViewer;
        ResizeViewer(_viewerRoot);
        ActualThemeChanged += OnActualThemeChanged;
        try
        {
            await Viewer.EnsureCoreWebView2Async();
            if (_closed) return;

            var core = Viewer.CoreWebView2;
            ApplyViewerTheme(core);
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.PermissionRequested += (_, eventArgs) => eventArgs.State = CoreWebView2PermissionState.Deny;
            core.NavigationStarting += (_, eventArgs) => eventArgs.Cancel = eventArgs.Uri != ViewerAddress;
            core.NewWindowRequested += (_, eventArgs) => eventArgs.Handled = true;
            core.SetVirtualHostNameToFolderMapping("gaia-desktop.local", Path.Combine(AppContext.BaseDirectory, "ComputerViewer"),
                CoreWebView2HostResourceAccessKind.DenyCors);
            core.WebMessageReceived += OnMessage;

            // Mount the viewer after WebView2 is visible so playback starts in a visible document.
            Viewer.Visibility = Visibility.Visible;
            Viewer.Source = new Uri(ViewerAddress);
        }
        catch (Exception)
        {
            if (_closed) return;

            Connecting.IsActive = false;
            Connecting.Visibility = Visibility.Collapsed;
            Status.Text = "The desktop viewer could not start. Close this dialog and try again.";
            Viewer.Visibility = Visibility.Collapsed;
        }
    }

    private void ResizeViewer(XamlRoot sender, XamlRootChangedEventArgs args) => ResizeViewer(sender);

    private void ResizeViewer(XamlRoot root)
    {
        var size = DialogViewport.Constrain(root.Size.Width, root.Size.Height, 2560, 1440, verticalChrome: 180);
        ViewerLayout.Width = size.Width;
        ViewerLayout.Height = size.Height;
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        if (!_closed && Viewer.CoreWebView2 is { } core)
            ApplyViewerTheme(core);
    }

    private void ApplyViewerTheme(CoreWebView2 core)
    {
        core.Profile.PreferredColorScheme = ActualTheme == ElementTheme.Dark
            ? CoreWebView2PreferredColorScheme.Dark
            : CoreWebView2PreferredColorScheme.Light;
    }

    private async void OnMessage(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_closed || args.Source != ViewerAddress || string.IsNullOrWhiteSpace(_tokens.GetAccessToken())) return;
        try
        {
            var raw = args.TryGetWebMessageAsString();
            if (raw.Length > 262144) return;

            using var document = JsonDocument.Parse(raw);
            var message = document.RootElement;
            var type = message.GetProperty("type").GetString();
            if (type == "ready")
            {
                await Viewer.ExecuteScriptAsync("globalThis.gaiaOpenDesktop(" + JsonSerializer.Serialize(_workspaceId) + ");");
                if (_closed) return;
                Connecting.IsActive = false;
                ConnectionStatus.Visibility = Visibility.Collapsed;
                return;
            }
            if (!Guid.TryParse(message.GetProperty("id").GetString(), out var id)) return;

            if (_transfers.TryGetValue(id, out var current))
            {
                HandleTransferMessage(current, type, message);
                return;
            }
            if (type is not ("request" or "openSocket") || _transfers.Count >= 16) return;

            await StartTransferAsync(id, type, message);
        }
        catch (Exception)
        {
            // Ignore malformed renderer messages without logging their contents.
        }
    }

    private async Task StartTransferAsync(Guid id, string type, JsonElement message)
    {
        using var transfer = new Transfer();
        _transfers.Add(id, transfer);
        try
        {
            if (type == "request")
                await RelayHttpAsync(id, message, transfer);
            else
                await RelaySocketAsync(id, transfer);
        }
        catch (Exception)
        {
            Reply(new { id, type = type == "request" ? "error" : "socketClosed", code = transfer.Token.IsCancellationRequested ? 1000 : 1006 });
        }
        finally
        {
            _transfers.Remove(id);
        }
    }

    private static void HandleTransferMessage(Transfer current, string? type, JsonElement message)
    {
        if (type == "cancel") current.Cancel();
        if (type == "pull") current.Pulls.Writer.TryWrite(true);
        if (type == "socketMessage" && !current.Messages.Writer.TryWrite(message.GetProperty("data").GetString() ?? ""))
            current.Cancel();
    }

    private async Task RelayHttpAsync(Guid id, JsonElement message, Transfer transfer)
    {
        var path = message.GetProperty("path").GetString() ?? "";
        var method = message.GetProperty("method").GetString() ?? "";
        if (!Allowed(method, path)) throw new InvalidOperationException("Invalid desktop route.");

        var accept = message.GetProperty("accept").GetString();
        var payload = method == "POST" ? message.GetProperty("body").GetString() : null;
        using var response = await SendAsync(method, path, accept, payload, transfer.Token);
        var headers = new Dictionary<string, string>();
        if (response.Content.Headers.ContentType is { } contentType) headers["Content-Type"] = contentType.ToString();
        if (response.Headers.TryGetValues("X-GAIA-Control-Revision", out var revision))
            headers["X-GAIA-Control-Revision"] = string.Join(",", revision);

        Reply(new { id, type = "response", status = (int)response.StatusCode, headers });
        await using var stream = await response.Content.ReadAsStreamAsync(transfer.Token);
        var buffer = new byte[32768];

        while (await transfer.Pulls.Reader.ReadAsync(transfer.Token))
        {
            var count = await stream.ReadAsync(buffer, transfer.Token);
            if (count == 0) break;
            Reply(new { id, type = "chunk", chunk = Convert.ToBase64String(buffer, 0, count) });
        }
        Reply(new { id, type = "end" });
    }

    private bool Allowed(string method, string path)
    {
        if (path == _workspacePath) return method == "GET";
        if (!path.StartsWith(_workspacePath + "/gui/", StringComparison.Ordinal)) return false;

        var suffix = path[_workspacePath.Length..];
        if (suffix.Contains('#', StringComparison.Ordinal)) return false;
        if (method == "GET") return suffix.StartsWith("/gui/control?", StringComparison.Ordinal);
        return method == "POST" && suffix is "/gui/control" or "/gui/input" or "/gui/input/drag"
            or "/gui/input/result" or "/gui/video" or "/gui/screenshot" or "/gui/performance";
    }

    private async Task<HttpResponseMessage> SendAsync(string method, string path, string? accept, string? body, CancellationToken token)
    {
        var current = _tokens.GetAccessToken() ?? throw new InvalidOperationException("Sign-in required.");
        var response = await SendOnceAsync(method, path, accept, body, current, token);
        var readOnly = method == "GET" || path.EndsWith("/gui/video", StringComparison.Ordinal)
            || path.EndsWith("/gui/performance", StringComparison.Ordinal);
        if (response.StatusCode != HttpStatusCode.Unauthorized || !readOnly) return response;

        var refreshed = await _refresh.RefreshTokenAsync(token);
        if (string.IsNullOrEmpty(refreshed)) return response;

        response.Dispose();
        return await SendOnceAsync(method, path, accept, body, refreshed, token);
    }

    private async Task<HttpResponseMessage> SendOnceAsync(string method, string path, string? accept, string? body,
        string credential, CancellationToken token)
    {
        var target = new Uri(_api, path.TrimStart('/'));
        using var request = new HttpRequestMessage(new HttpMethod(method), target);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        if (accept is not null) request.Headers.TryAddWithoutValidation("Accept", accept);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        return await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
    }

    private async Task RelaySocketAsync(Guid id, Transfer transfer)
    {
        // A socket binds to the issuer root, independently of the API prefix.
        var origin = _website.GetLeftPart(UriPartial.Authority);
        var destination = new UriBuilder(_api.GetLeftPart(UriPartial.Authority)) { Scheme = _api.Scheme == "https" ? "wss" : "ws",
            Path = "/session", Query = "desktopInput=1" }.Uri;
        using var socket = new ClientWebSocket();
        var accessToken = _tokens.GetAccessToken() ?? await _refresh.RefreshTokenAsync(transfer.Token)
            ?? throw new InvalidOperationException("Sign-in required.");
        socket.Options.SetRequestHeader("Authorization", "Bearer " + accessToken);
        socket.Options.SetRequestHeader("Origin", origin);
        await socket.ConnectAsync(destination, transfer.Token);

        Reply(new { id, type = "open" });
        var sending = SendMessagesAsync(socket, transfer);
        var buffer = new byte[16384];
        try
        {
            using var message = new MemoryStream();
            while (socket.State == WebSocketState.Open)
            {
                var received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), transfer.Token);
                if (received.MessageType != WebSocketMessageType.Text) break;
                message.Write(buffer, 0, received.Count);
                if (message.Length > 262144) break;
                if (!received.EndOfMessage) continue;

                Reply(new { id, type = "socketMessage", data = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length) });
                message.SetLength(0);
            }
        }
        finally
        {
            transfer.Cancel();
            try { await sending; }
            catch (OperationCanceledException)
            {
                // Closing the desktop ends the socket relay.
            }
        }
        Reply(new { id, type = "socketClosed", code = (int?)socket.CloseStatus ?? 1006 });
    }

    private static async Task SendMessagesAsync(ClientWebSocket socket, Transfer transfer)
    {
        await foreach (var message in transfer.Messages.Reader.ReadAllAsync(transfer.Token))
            await socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, transfer.Token);
    }

    private void Reply(object message)
    {
        if (!_closed) Viewer.CoreWebView2.PostWebMessageAsString(JsonSerializer.Serialize(message));
    }

    private void AuthorizationChanged()
    {
        if (string.IsNullOrWhiteSpace(_tokens.GetAccessToken()))
            DispatcherQueue.TryEnqueue(Hide);
    }

    private void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args) => Dispose();

    public void Dispose()
    {
        if (_closed) return;

        _closed = true;
        ActualThemeChanged -= OnActualThemeChanged;
        if (_viewerRoot is not null)
            _viewerRoot.Changed -= ResizeViewer;
        if (_authorization is not null) _authorization.AuthorizationChanged -= AuthorizationChanged;
        foreach (var transfer in _transfers.Values) transfer.Cancel();
        if (Viewer.CoreWebView2 is { } core) core.WebMessageReceived -= OnMessage;
        Viewer.Close();
        GC.SuppressFinalize(this);
    }

    private sealed class Transfer : IDisposable
    {
        private readonly CancellationTokenSource _source = new();
        public Channel<bool> Pulls { get; } = Channel.CreateBounded<bool>(1);
        public Channel<string> Messages { get; } = Channel.CreateBounded<string>(12);
        public CancellationToken Token => _source.Token;
        public void Cancel() => _source.Cancel();
        public void Dispose() => _source.Dispose();
    }
}
