using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Protocol;
using Gaia.Sdk.Protocol.Models;
using GaiaDesktop.Shared.Models.Integrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class McpSettingsPage : Page
{
    private readonly GaiaProtocolClient _api = App.Current.ServiceHost.Services.GetRequiredService<GaiaProtocolClient>();
    private readonly McpAuthorization _consent = App.Current.ServiceHost.Services.GetRequiredService<McpAuthorization>();
    private CancellationTokenSource? _operation;
    private ContentDialog? _dialog;
    private CancellationTokenSource? _editorLifetime;
    private IntegrationsListMcpEndpointsResponse? _policy;

    public McpSettingsPage() => InitializeComponent();

    private void GoBack(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack();
        else Frame.Navigate(typeof(IntegrationsSettingsPage));
    }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await RunAsync();
    private async void Refresh(object sender, RoutedEventArgs e) => await RunAsync();
    private void CancelAuthorization(object sender, RoutedEventArgs e) => _operation?.Cancel();
    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _operation?.Cancel();
        _editorLifetime?.Cancel();
        _dialog?.Hide();
    }

    private async Task RunAsync(Func<CancellationToken, Task>? action = null, bool consent = false)
    {
        if (!IsLoaded || _operation != null) return;
        using var operation = new CancellationTokenSource();
        _operation = operation;
        Reload.IsEnabled = Actions.IsEnabled = false;
        Notice.IsOpen = false;
        Progress.Visibility = Visibility.Visible;
        CancelConsent.Visibility = consent ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            var token = operation.Token;
            if (action != null) await action(token);
            _policy = null;
            var endpoints = await _api.IntegrationsListMcpEndpointsAsync(token);
            var accounts = await _api.IntegrationsListPersonalMcpAsync(token);
            token.ThrowIfCancellationRequested();
            _policy = endpoints;
            Render(endpoints, accounts);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            // The settings page no longer needs the operation result.
        }
        catch (Exception)
        {
            Notice.Message = consent ? "Couldn’t connect. Check that Windows consent is enabled for this provider and try again."
                : "Couldn’t update MCP connections. Check your connection and settings, then refresh.";
            Notice.IsOpen = true;
        }
        finally
        {
            _operation = null;
            Progress.Visibility = CancelConsent.Visibility = Visibility.Collapsed;
            Reload.IsEnabled = true;
            Actions.IsEnabled = _policy != null;
        }
    }

    private void Render(IntegrationsListMcpEndpointsResponse endpoints, IntegrationsListPersonalMcpResponse accounts)
    {
        Accounts.Children.Clear();
        Endpoints.Children.Clear();
        var editable = endpoints.Mode == "any-public-https" || endpoints.Mode == "approved-origins" && endpoints.Origins.Count > 0;
        Add.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
        RenderAccounts(accounts);
        if (endpoints.Servers.Count == 0) Endpoints.Children.Add(Description(editable ? "No remote servers connected." : "Personal endpoints are disabled on this deployment."));
        foreach (var endpoint in endpoints.Servers)
        {
            var card = Card(Endpoints, endpoint.Label, endpoint.Url + "\n" + string.Join(", ", endpoint.Tools));
            if (editable) AddAction(card, "Edit", () => EditAsync(endpoint));
            AddAction(card, "Remove", () => ConfirmAsync("Remove " + endpoint.Label + "?", ct => _api.IntegrationsDeleteMcpEndpointAsync(endpoint.Id, ct)));
        }
    }

    private void RenderAccounts(IntegrationsListPersonalMcpResponse accounts)
    {
        if (accounts.Servers.Count == 0) Accounts.Children.Add(Description("No account providers configured."));
        foreach (var account in accounts.Servers)
        {
            var card = Card(Accounts, account.Id, account.Connected ? "Connected" : "Not connected");
            if (account.Connected)
                AddAction(card, "Disconnect", () => ConfirmAsync("Disconnect " + account.Id + "?", ct => _api.IntegrationsDisconnectPersonalMcpAsync(account.Id, ct)));
            else AddAction(card, "Connect account", () => RunAsync(async ct =>
            {
                var start = await _api.IntegrationsStartPersonalMcpAsync(account.Id, ct);
                var result = await _consent.AuthorizeAsync(start.AuthorizationUrl, start.State, async uri => await Launcher.LaunchUriAsync(uri), ct);
                if (result != null) await _api.IntegrationsCompletePersonalMcpAsync(account.Id, result, ct);
            }, consent: true));
        }
    }

    private static TextBlock Description(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
    private static StackPanel Card(StackPanel parent, string title, string detail)
    {
        var body = new StackPanel { Spacing = 6, Padding = new Thickness(14) };
        var header = Description(title);
        header.Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"];
        body.Children.Add(header);
        body.Children.Add(Description(detail));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        body.Children.Add(buttons);
        parent.Children.Add(new Border { Child = body, CornerRadius = new CornerRadius(8),
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] });
        return buttons;
    }

    private static void AddAction(StackPanel panel, string label, Func<Task> action)
    {
        var button = new Button { Content = label };
        button.Click += async (_, _) => await action();
        panel.Children.Add(button);
    }

    private async Task ConfirmAsync(string title, Func<CancellationToken, Task> action)
    {
        if (_dialog != null) return;
        _dialog = new ContentDialog { XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Title = title, Content = "This affects your GAIA account on every device.",
            PrimaryButtonText = "Confirm", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close };
        try { if (await _dialog.ShowAsync() == ContentDialogResult.Primary) await RunAsync(action); }
        finally { _dialog = null; }
    }

    private async void AddServer(object sender, RoutedEventArgs e) => await EditAsync(null);

    private async Task EditAsync(IntegrationsListMcpEndpointsResponseServersItem? endpoint)
    {
        if (_policy == null || _dialog != null) return;
        using var lifetime = new CancellationTokenSource();
        _editorLifetime = lifetime;
        var editor = new McpEndpointDialog(_policy, endpoint,
            input => _api.IntegrationsSaveMcpEndpointAsync(input, lifetime.Token)) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
        _dialog = editor;
        try
        {
            if (await editor.ShowAsync() == ContentDialogResult.Primary) await RunAsync();
        }
        finally { editor.ClearCredential(); _dialog = null; _editorLifetime = null; }
    }
}
