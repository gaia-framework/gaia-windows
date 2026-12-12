using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class AccountAccessPage : Page
{
    public AccountAccessPage()
    {
        InitializeComponent();
        DataContext = App.Current.ServiceHost.Services.GetRequiredService<AccountAccessPageViewModel>();
    }

    public AccountAccessPageViewModel ViewModel => (AccountAccessPageViewModel)DataContext;

    private void AccountManagement_Click(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(AccountManagementPage));
    private async void Page_Loaded(object sender, RoutedEventArgs e) => await ViewModel.LoadAsync();
    private void Page_Unloaded(object sender, RoutedEventArgs e) => ViewModel.CancelProviderLink();
    private void BackButton_Click(object sender, RoutedEventArgs e) { if (Frame.CanGoBack) Frame.GoBack(); else Frame.Navigate(typeof(SettingsPage)); }
    private async void LinkProvider_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string provider }) return;
        if (string.Equals(provider, "email", StringComparison.OrdinalIgnoreCase))
        {
            await ShowAddEmailSignInMethodDialogAsync();
            return;
        }
        await ViewModel.LinkProviderAsync(provider);
    }
    private void CancelProviderLink_Click(object sender, RoutedEventArgs e) => ViewModel.CancelProviderLink();
    private async void UnlinkIdentity_Click(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string id } && await ConfirmAsync("Unlink sign-in method?", "You may lose this way of signing in to GAIA.")) await ViewModel.UnlinkIdentityAsync(id); }
    private async void RevokePasskey_Click(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string id } && await ConfirmAsync("Remove passkey?", "This passkey will no longer sign in or approve protected actions.")) await ViewModel.RevokePasskeyAsync(id); }
    private async void EnrollPasskey_Click(object sender, RoutedEventArgs e) => await ViewModel.EnrollPasskeyAsync();
    private async void RevokeSession_Click(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string id }) await ViewModel.RevokeSessionAsync(id); }
    private async void SendEmailConfirmation_Click(object sender, RoutedEventArgs e) => await ViewModel.RequestEmailChangeAsync();
    private async void ResendEmailConfirmation_Click(object sender, RoutedEventArgs e) => await ViewModel.ResendEmailChangeAsync();
    private async void CancelEmailChange_Click(object sender, RoutedEventArgs e) => await ViewModel.CancelEmailChangeAsync();

    private async void SetUpTotp_Click(object sender, RoutedEventArgs e)
    {
        var enrollment = await ViewModel.StartTotpEnrollmentAsync();
        var code = new TextBox { Header = "Verification code", PlaceholderText = "000000", MaxLength = enrollment.Digits };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(new TextBlock { Text = $"Secret: {enrollment.Secret}", TextWrapping = TextWrapping.Wrap });
        content.Children.Add(code);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "Set up authenticator app",
            Content = content,
            PrimaryButtonText = "Enable",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var result = await ViewModel.CompleteTotpEnrollmentAsync(enrollment.ChallengeToken, code.Text.Trim());
        await ShowRecoveryCodesAsync(result.RecoveryCodes);
    }

    private async void DisableTotp_Click(object sender, RoutedEventArgs e) { if (await ConfirmAsync("Disable authenticator app?", "Authenticator codes and existing recovery codes will stop working.")) await ViewModel.DisableTotpAsync(); }
    private async void RegenerateRecoveryCodes_Click(object sender, RoutedEventArgs e)
    {
        if (!await ConfirmAsync("Replace recovery codes?", "Existing recovery codes will stop working.")) return;
        if (await ViewModel.RegenerateRecoveryCodesAsync() is { } result)
            await ShowRecoveryCodesAsync(result.RecoveryCodes);
    }

    private async Task<bool> ConfirmAsync(string title, string content)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = title,
            Content = content,
            PrimaryButtonText = "Continue",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task ShowRecoveryCodesAsync(IReadOnlyList<string> codes)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "Save your recovery codes",
            Content = new TextBlock
            {
                Text = string.Join(Environment.NewLine, codes),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true
            },
            CloseButtonText = "Done"
        };

        await dialog.ShowAsync();
    }

    private async Task ShowAddEmailSignInMethodDialogAsync()
    {
        var email = new TextBox { Header = "Email", PlaceholderText = "name@example.com" };
        var password = new PasswordBox { Header = "Password" };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(new TextBlock
        {
            Text = "Add a GAIA-managed email and password to this same account. A confirmation link will be sent before it can be used.",
            TextWrapping = TextWrapping.Wrap,
        });
        content.Children.Add(email);
        content.Children.Add(password);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = "Add email sign-in",
            Content = content,
            PrimaryButtonText = "Send confirmation",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        if (string.IsNullOrWhiteSpace(email.Text) || string.IsNullOrWhiteSpace(password.Password)) return;
        await ViewModel.AddEmailSignInMethodAsync(email.Text.Trim(), password.Password);
    }
}
