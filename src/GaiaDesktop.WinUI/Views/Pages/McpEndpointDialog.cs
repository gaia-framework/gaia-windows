using System;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Gaia.Sdk.Protocol.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

internal sealed class McpEndpointDialog : ContentDialog
{
    private readonly TextBox _label = new() { Header = "Connection name", MaxLength = 60 };
    private readonly TextBox _address = new() { MaxLength = 2048 };
    private readonly TextBox _tools = new() { Header = "Tool names, separated by commas" };
    private readonly PasswordBox _token = new() { Header = "Bearer token (optional)", MaxLength = 8192 };
    private readonly ComboBox _origins = new() { Header = "Approved origin", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly bool _chooseOrigin;
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap };

    public McpEndpointDialog(IntegrationsListMcpEndpointsResponse policy, IntegrationsListMcpEndpointsResponseServersItem? endpoint,
        Func<IntegrationsSaveMcpEndpointBody, Task> save)
    {
        Title = endpoint == null ? "Add remote server" : "Edit remote server";
        PrimaryButtonText = "Save";
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;
        _chooseOrigin = endpoint == null && policy.Mode == "approved-origins";
        var fields = new StackPanel { Spacing = 12 };
        fields.Children.Add(_label);
        if (_chooseOrigin)
        {
            _origins.ItemsSource = policy.Origins;
            _origins.SelectedIndex = 0;
            fields.Children.Add(_origins);
        }
        _address.Header = _chooseOrigin ? "Endpoint path" : "Public HTTPS URL";
        _address.IsReadOnly = endpoint != null;
        _address.Text = endpoint?.Url ?? (_chooseOrigin ? "/" : "");
        _tools.Text = endpoint == null ? "" : string.Join(", ", endpoint.Tools);
        _label.Text = endpoint?.Label ?? "";
        fields.Children.Add(_address);
        fields.Children.Add(_tools);
        fields.Children.Add(_token);
        if (endpoint != null) fields.Children.Add(new TextBlock { Text = "Re-enter your token to keep using it. Saving a blank token removes it.", TextWrapping = TextWrapping.Wrap });
        fields.Children.Add(_error);
        var scroll = new ScrollViewer
        {
            Content = fields,
            Style = (Style)Application.Current.Resources["FormScrollViewerStyle"]
        };
        Content = scroll;
        PrimaryButtonClick += async (_, args) =>
        {
            var address = _address.Text.Trim();
            var url = _chooseOrigin ? (_origins.SelectedItem as string) + address : address;
            var names = _tools.Text.Split(',').Select(name => name.Trim()).Distinct(StringComparer.Ordinal).ToList();
            if (!ValidConnection(address, url, names))
            {
                args.Cancel = true;
                _error.Text = "Enter a name, a public HTTPS endpoint and 1–32 valid tool names. Tokens must use printable characters without spaces.";
                return;
            }
            var deferral = args.GetDeferral();
            try
            {
                scroll.IsEnabled = false;
                _error.Text = "";
                await save(new() { Label = _label.Text.Trim(), Url = url, Tools = names, Token = _token.Password.Length == 0 ? null : _token.Password });
            }
            catch (Exception)
            {
                args.Cancel = true;
                _error.Text = "Couldn’t save the connection. Check the endpoint and your network, then try again.";
            }
            finally
            {
                scroll.IsEnabled = true;
                deferral.Complete();
            }
        };
    }

    private bool ValidConnection(string address, string url, System.Collections.Generic.List<string> names)
    {
        return IsValidEndpoint(address, url) && ValidTools(names) && !_token.Password.Any(c => c is < '!' or > '~');
    }

    private static bool ValidTools(System.Collections.Generic.List<string> names)
    {
        return names.Count is >= 1 and <= 32 && names.All(name => Regex.IsMatch(name, @"\A[a-zA-Z0-9_.-]{1,128}\z", RegexOptions.NonBacktracking));
    }

    private bool IsValidEndpoint(string address, string url)
    {
        if (string.IsNullOrWhiteSpace(_label.Text) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        return uri.Scheme == "https" && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 &&
               uri.Query.Length == 0 && url.Length <= 2048 &&
               (!_chooseOrigin || (address.StartsWith('/') && !address.StartsWith("//", StringComparison.Ordinal) &&
                   uri.GetLeftPart(UriPartial.Authority) == (string)_origins.SelectedItem));
    }

    public void ClearCredential() => _token.Password = "";
}
