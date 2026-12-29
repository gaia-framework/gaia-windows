using Gaia.Sdk.Protocol;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Auth;
using GaiaDesktop.Shared.Services.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class AccountManagementPage : Page, IDisposable
{
    private readonly GaiaProtocolClient _api = App.Current.ServiceHost.Services.GetRequiredService<GaiaProtocolClient>();
    private CancellationTokenSource? _lifetime;
    private ContentDialog? _dialog;
    private bool _busy;

    public AccountManagementPage() => InitializeComponent();

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        _lifetime = new();
        var site = App.Current.ServiceHost.Services.GetService<GaiaDesktop.Services.Authentication.DesktopServerSelection>()?.Current?.Profile.Website;
        if (Uri.TryCreate(site, UriKind.Absolute, out var website) && (website.Scheme == "https" || (website.IsLoopback && website.Scheme == "http")))
        {
            WebAccount.NavigateUri = new UriBuilder(website) { Fragment = "settings/account" }.Uri;
            WebAccount.Visibility = Visibility.Visible;
        }
        await Run(async ct =>
        {
            DisplayName.Text = (await _api.UsersGetCurrentAsync(ct)).Name ?? "";
            await RefreshKeys(ct);
        });
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e) => Dispose();

    public void Dispose()
    {
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        _dialog?.Hide();
        Keys.Children.Clear();
    }

    private void Back_Click(object sender, RoutedEventArgs e) { if (Frame.CanGoBack) Frame.GoBack(); }

    private async Task Run(Func<CancellationToken, Task> operation)
    {
        if (_busy || _lifetime is null) return;
        var ct = _lifetime.Token;
        _busy = true;
        Fields.IsEnabled = false;
        Notice.IsOpen = false;
        try { await operation(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The account page cancelled its pending operation.
        }
        catch (Exception ex) { if (!ct.IsCancellationRequested) { Notice.Message = ex.Message; Notice.IsOpen = true; } }
        finally { _busy = false; Fields.IsEnabled = true; }
    }

    private async Task<bool> Dialog(string title, object content, string? confirm = null)
    {
        _dialog = new ContentDialog { Title = title, Content = content, XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
            PrimaryButtonText = confirm ?? "", CloseButtonText = confirm is null ? "Done" : "Cancel", DefaultButton = ContentDialogButton.Close };
        try { return await _dialog.ShowAsync() == ContentDialogResult.Primary; }
        finally { _dialog = null; }
    }

    private async void SaveName_Click(object sender, RoutedEventArgs e) => await Run(async ct =>
    {
        if (string.IsNullOrWhiteSpace(DisplayName.Text)) throw new InvalidOperationException("Enter a display name.");
        DisplayName.Text = (await _api.UsersUpdateProfileAsync(new() { Name = DisplayName.Text.Trim() }, ct)).Name ?? "";
    });

    private async void LoadKeys_Click(object sender, RoutedEventArgs e) => await Run(RefreshKeys);

    private static string DateLabel(string? date) => DateTimeOffset.TryParse(date, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value.LocalDateTime.ToString("g", System.Globalization.CultureInfo.CurrentCulture) : "Never";

    private async Task RefreshKeys(CancellationToken ct)
    {
        var keys = await _api.UsersListApiKeysAsync(ct);
        ct.ThrowIfCancellationRequested();
        Keys.Children.Clear();
        if (keys.Count == 0) Keys.Children.Add(new TextBlock { Text = "No API keys yet." });
        foreach (var key in keys)
        {
            var row = new StackPanel { Spacing = 4 };
            row.Children.Add(new TextBlock { Text = key.Name, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(new TextBlock { Text = $"Created {DateLabel(key.CreatedAt.Value.GetString())} · Last used {DateLabel(key.LastUsedAt.Value?.Value.GetString())}", TextWrapping = TextWrapping.Wrap });
            if (key.RevokedAt.Value?.Value.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                row.Children.Add(new TextBlock { Text = "Revoked" });
                Keys.Children.Add(row);
                continue;
            }
            var revoke = new Button { Content = "Revoke key" };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(revoke, $"Revoke {key.Name}");
            revoke.Click += async (_, _) => await Run(async token =>
            {
                if (!await Dialog($"Revoke {key.Name}?", "Clients using this key will lose access.", "Revoke")) return;
                await _api.UsersRevokeApiKeyAsync(key.Id, token);
                await RefreshKeys(token);
            });
            row.Children.Add(revoke);
            Keys.Children.Add(row);
        }
    }

    private async void CreateKey_Click(object sender, RoutedEventArgs e) => await Run(async ct =>
    {
        if (string.IsNullOrWhiteSpace(KeyName.Text)) throw new InvalidOperationException("Enter a name for the key.");
        var key = await _api.UsersCreateApiKeyAsync(new() { Name = KeyName.Text.Trim() }, ct);
        ct.ThrowIfCancellationRequested();
        KeyName.Text = "";
        var value = new TextBox { Header = "Copy this key now. It is shown only once.", Text = key.ApiKey, IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
        try { await Dialog("API key created", value); }
        finally { value.Text = ""; }
        await RefreshKeys(ct);
    });

    private async void Schedule_Click(object sender, RoutedEventArgs e) => await Run(ct => DeleteAccount(false, ct));
    private async void Duplicate_Click(object sender, RoutedEventArgs e) => await Run(ct => DeleteAccount(true, ct));

    private async Task DeleteAccount(bool duplicate, CancellationToken ct)
    {
        var user = await _api.UsersGetCurrentAsync(ct);
        var phrase = duplicate ? "DELETE DUPLICATE ACCOUNT" : "DELETE MY ACCOUNT";
        var description = duplicate ? "Permanently delete this extra account. It cannot be recovered."
            : "You will be signed out immediately. Use the recovery email during the grace period to restore this account.";
        if (duplicate)
        {
            var summary = (await _api.UsersGetDuplicateSummaryAsync(ct)).Summary;
            description += $" This account has {summary.Conversations} chats, {summary.Integrations} integrations, {summary.ApiKeys} API keys, and {summary.Workspaces} workspaces.";
        }
        ct.ThrowIfCancellationRequested();
        var fields = new StackPanel { Spacing = 10 };
        fields.Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap });
        var password = new PasswordBox { Header = "Current password (if using password verification)" };
        var otp = new PasswordBox { Header = "Authenticator or recovery code (if using two-factor verification)" };
        var confirmation = new TextBox { Header = $"Type {phrase} to confirm" };
        fields.Children.Add(password);
        fields.Children.Add(otp);
        fields.Children.Add(confirmation);
        if (!await Dialog($"Delete {user.Email ?? user.Name}?", fields, duplicate ? "Delete permanently" : "Schedule deletion")) return;
        if (confirmation.Text != phrase) throw new InvalidOperationException("Confirmation text did not match. Your account is unchanged.");
        var action = duplicate ? "duplicate_resolution" : "account_deletion";
        string? proof = null;
        if (!string.IsNullOrWhiteSpace(otp.Password))
        {
            var challenge = await _api.AuthStartTotpStepUpAsync(new() { Action = action }, ct);
            proof = (await _api.AuthCompleteTotpStepUpAsync(new() { Action = action, ChallengeToken = challenge.ChallengeToken, Code = otp.Password.Trim() }, ct)).VerificationToken;
        }
        var credential = password.Password.Length == 0 ? null : password.Password;
        password.Password = otp.Password = "";
        if (credential is null && proof is null) throw new InvalidOperationException("Verify your sign-in method to continue.");
        if (duplicate) await _api.UsersResolveDuplicateAsync(new() { CurrentPassword = credential, TotpVerificationToken = proof }, ct);
        else await _api.UsersRequestAccountDeletionAsync(new() { CurrentPassword = credential, TotpVerificationToken = proof }, ct);
        await App.Current.ServiceHost.Services.GetRequiredService<IAuthService>().LogoutAsync();
        App.Current.ServiceHost.Services.GetRequiredService<IEventAggregator>().PublishLogoutRequested(new LogoutRequestedEvent());
    }
}
