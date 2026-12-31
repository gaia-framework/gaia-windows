using GaiaDesktop.Services.WinUI.Dialogs;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Linq;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class IntegrationsSettingsPage : Page
    {
        private double _overviewScroll;
        private string? _lastManageProviderKey;

        private async void OpenDesk(object sender, RoutedEventArgs args)
            => await GaiaDesktop.WinUI.Views.Dialogs.DeskDialog.ShowDeskAsync(this,
                (sender as FrameworkElement)?.Tag as string);

        public IntegrationsSettingsPage()
        {
            InitializeComponent();
            DataContext = App.Current.ServiceHost.Services.GetRequiredService<IntegrationsSettingsPageViewModel>();
        }

        public IntegrationsSettingsPageViewModel ViewModel => (IntegrationsSettingsPageViewModel)DataContext;

        private CodeGithubVisit? codeVisit;

        protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            codeVisit = e.Parameter as CodeGithubVisit;
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            var xamlRootProvider = App.Current.ServiceHost.Services.GetService<IXamlRootProvider>();

            if (xamlRootProvider != null)
            {
                xamlRootProvider.XamlRoot = XamlRoot;
            }

            await ViewModel.LoadCommand.ExecuteAsync(null);
            if (IsLoaded && codeVisit is { Current: true } &&
                ViewModel.Integrations.FirstOrDefault(item => item.ProviderKey.Equals("github", StringComparison.OrdinalIgnoreCase)) is { } github)
            {
                ViewModel.OpenProvider(github);
                ToolTipService.SetToolTip(BackButton, "Return to Code");
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(BackButton, "Return to Code");
            }
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            ViewModel.Dispose();
        }

        private async void DisconnectAccount_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: IntegrationAccountViewModel account })
            {
                return;
            }

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
                Title = "Disconnect account?",
                Content = account.IsGoogle
                    ? $"Disconnect {account.AccountUsername} from Google? GAIA will no longer be able to use this account. Google revocation may also affect other grants or clients using the same GAIA Google project. Your conversation history and saved memories will remain."
                    : $"Disconnect {account.AccountUsername} from {account.ProviderKey}? GAIA will no longer be able to use this account. Your conversation history and saved memories will remain.",
                PrimaryButtonText = "Disconnect",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                await ViewModel.DisconnectAccountAsync(account);
            }
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (codeVisit is { Current: true } && Frame.CanGoBack)
            {
                Frame.GoBack();
                return;
            }

            if (ViewModel.IsProviderDetail)
            {
                ViewModel.ShowOverview();
                DispatcherQueue.TryEnqueue(() =>
                {
                    IntegrationsScroll.UpdateLayout();
                    var provider = ViewModel.Integrations.FirstOrDefault(item => item.ProviderKey == _lastManageProviderKey);
                    var manageButton = provider == null ? null : FindManageButton(IntegrationsScroll, provider);

                    if (manageButton?.Focus(FocusState.Programmatic) != true)
                        BackButton.Focus(FocusState.Programmatic);

                    IntegrationsScroll.ChangeView(null, _overviewScroll, null, true);
                });

                return;
            }

            if (Frame.CanGoBack)
            {
                Frame.GoBack();

                return;
            }

            Frame.Navigate(typeof(SettingsPage));
        }

        private void PageHeader_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            var inline = e.NewSize.Width >= 750;
            Grid.SetRow(HeaderActions, inline ? 0 : 1);
            Grid.SetColumn(HeaderActions, inline ? 2 : 1);
        }

        private void ProviderHeader_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (sender is not Grid header || header.FindName("ManageProviderButton") is not Button button)
                return;

            var inline = e.NewSize.Width >= 480;

            Grid.SetRow(button, inline ? 0 : 1);
            Grid.SetColumn(button, inline ? 2 : 0);
            Grid.SetColumnSpan(button, inline ? 1 : 3);
            button.Margin = inline ? new Thickness(0) : new Thickness(0, 12, 0, 0);
        }

        private static Button? FindManageButton(DependencyObject root, IntegrationProviderViewModel provider)
        {
            if (root is Button { Name: "ManageProviderButton", IsLoaded: true } button
                && ReferenceEquals(button.DataContext, provider))
                return button;

            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            {
                var match = FindManageButton(VisualTreeHelper.GetChild(root, index), provider);

                if (match != null)
                    return match;
            }

            return null;
        }

        private void ManageMcp_Click(object sender, RoutedEventArgs e) => Frame.Navigate(typeof(McpSettingsPage));

        private void ManageProvider_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { DataContext: IntegrationProviderViewModel provider })
                return;

            _overviewScroll = IntegrationsScroll.VerticalOffset;
            _lastManageProviderKey = provider.ProviderKey;
            ViewModel.OpenProvider(provider);
            DispatcherQueue.TryEnqueue(() =>
            {
                IntegrationsScroll.UpdateLayout();
                BackButton.Focus(FocusState.Programmatic);
                IntegrationsScroll.ChangeView(null, 0, null, true);
            });
        }
    }
}
