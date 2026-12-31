using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using System;
using System.IO;
using System.Threading;
using GaiaDesktop.Services.Authentication;
using Gaia.Sdk.Auth;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class LoginPage : Page
    {
        public LoginPageViewModel ViewModel => (LoginPageViewModel)DataContext;
        
        public LoginPage()
        {
            this.InitializeComponent();

            this.DataContext =
                App.Current.ServiceHost.Services.GetRequiredService<LoginPageViewModel>();
        }

        private async void Connect_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel.IsSigningIn) return;
            var servers = App.Current.ServiceHost.Services.GetRequiredService<DesktopServerSelection>();
            using var lifetime = new CancellationTokenSource();
            void OnUnloaded(object o, RoutedEventArgs args) => lifetime.Cancel();
            Unloaded += OnUnloaded;
            ChangeServerButton.IsEnabled = ConnectButton.IsEnabled = LoginButton.IsEnabled = false;
            var address = new TextBox { Header = "GAIA website", PlaceholderText = "https://gaia.example.com", Text = servers.Current?.Profile.Website ?? "" };
            var status = new TextBlock
            {
                Visibility = Visibility.Collapsed,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            };
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

            void SetStatus(string message) => UpdateStatus(status, message);

            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(address);
            panel.Children.Add(status);
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Title = "Connect to a server", Content = panel,
                PrimaryButtonText = "Review server", CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(address.Text),
            };
            // Size the form before the first layout pass so editing or reviewing a URL
            // cannot move the dialog buttons. Leave room for native padding on narrow windows.
            var root = dialog.XamlRoot;
            void SizeForm() => panel.Width = Math.Clamp(root.Size.Width - 96, 0, 400);
            void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => SizeForm();

            dialog.Resources["ContentDialogMinWidth"] = 0d;
            SizeForm();
            ServerProfile? reviewed = null;
            bool saved = false;
            bool busy = false;
            address.TextChanged += (_, _) =>
            {
                if (busy) return;
                reviewed = null;
                SetStatus(string.Empty);
                dialog.PrimaryButtonText = "Review server";
                dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(address.Text);
            };

            dialog.PrimaryButtonClick += async (_, args) =>
            {
                args.Cancel = true;
                if (busy) return;
                busy = true;
                dialog.IsPrimaryButtonEnabled = false;
                address.IsReadOnly = true;
                try
                {
                    if (reviewed == null)
                    {
                        reviewed = await ReviewServerAsync(address, SetStatus, lifetime.Token);
                        dialog.PrimaryButtonText = "Connect";
                        return;
                    }

                    SetStatus("Confirming the account server…");
                    await servers.SaveAsync(reviewed, lifetime.Token);
                    saved = true;
                    dialog.Hide();
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
                {
                    // Closing cancels a pending review or confirmation.
                }
                catch (ServerSelectionStorageException ex)
                {
                    SetStatus(ex.Message);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    reviewed = null;
                    dialog.PrimaryButtonText = "Review server";
                    SetStatus(ReviewFailure(ex));
                }
                finally
                {
                    busy = false;
                    address.IsReadOnly = false;
                    dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(address.Text);
                }
            };
            dialog.CloseButtonClick += (_, _) => lifetime.Cancel();
            dialog.Closing += (_, _) => lifetime.Cancel();
            root.Changed += OnRootChanged;
            try
            {
                await dialog.ShowAsync();
                if (saved)
                {
                    Microsoft.Windows.AppLifecycle.AppInstance.Restart("");
                    RestartNotice.Visibility = Visibility.Visible;
                }
            }
            finally
            {
                root.Changed -= OnRootChanged;
                Unloaded -= OnUnloaded;
                ChangeServerButton.IsEnabled = ConnectButton.IsEnabled = LoginButton.IsEnabled = !saved;
            }
        }

        private static async System.Threading.Tasks.Task<ServerProfile> ReviewServerAsync(TextBox address, Action<string> report, CancellationToken token)
        {
            report("Looking up your GAIA server…");
            var reviewed = await DesktopServerSelection.ReviewAsync(address.Text, token);
            report(DescribeServer(reviewed));
            return reviewed;
        }

        private static void UpdateStatus(TextBlock status, string message)
        {
            status.Text = message;
            status.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            FrameworkElementAutomationPeer.FromElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        private static string ReviewFailure(Exception ex)
        {
            return ex is InvalidDataException ? ex.Message : "Could not verify this server. Check the HTTPS address and try again.";
        }

        private static string DescribeServer(ServerProfile reviewed)
        {
            var issuer = reviewed.Website == reviewed.Issuer ? "" : $"Account server\n{reviewed.Issuer}\n\n";
            return $"Website\n{reviewed.Website}\n\n{issuer}API\n{reviewed.ApiBase}";
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            var servers = App.Current.ServiceHost.Services.GetRequiredService<DesktopServerSelection>();
            var current = servers.Current;
            ConnectButton.Visibility = current is null ? Visibility.Visible : Visibility.Collapsed;
            LoginButton.Visibility = current is null ? Visibility.Collapsed : Visibility.Visible;
            SelectedServerRow.Visibility = LoginButton.Visibility;
            if (current is not null)
            {
                ServerName.Text = new Uri(current.Profile.Website).Authority;
            }

            if (App.MainWindow != null)
            {
                TitleBarHelper.ExpandViewIntoTitleBar(App.MainWindow, CustomTitleBar);
                TitleBarHelper.SetupTitleBar(App.MainWindow);
            }

        }
    }
}
