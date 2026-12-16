using GaiaDesktop.Services.WinUI.Dialogs;
using GaiaDesktop.Shared.ViewModels.ConnectedDevices;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Services;
using GaiaDesktop.WinUI.Views.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using System;
using System.ComponentModel;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class SettingsPage : Page
    {
        private bool _isShowingConnectedDeviceEnrollmentDialog;
        private bool _isShowingConnectedDeviceRuleDialog;
        private bool _isShowingConnectedDeviceEventsDialog;
        private bool _isShowingDefaultPromptDialog;

        public SettingsPage()
        {
            this.InitializeComponent();

            this.DataContext =
                App.Current.ServiceHost.Services.GetService<SettingsPageViewModel>();

            if (this.DataContext is SettingsPageViewModel vm)
            {
                vm.PropertyChanged += ViewModel_PropertyChanged;
            }

            this.Unloaded += SettingsPage_Unloaded;
        }

        private void SectionMenu_Opening(object sender, object args)
        {
            var menu = (MenuFlyout)sender;
            menu.Items.Clear();

            foreach (var child in SettingsSections.Children)
            {
                if (child is TextBlock heading && heading.Visibility == Visibility.Visible &&
                    AutomationProperties.GetHeadingLevel(heading) == AutomationHeadingLevel.Level2)
                {
                    var item = new MenuFlyoutItem { Text = heading.Text };
                    item.Click += (_, _) => heading.StartBringIntoView(new BringIntoViewOptions
                    {
                        VerticalAlignmentRatio = 0,
                        AnimationDesired = false
                    });
                    menu.Items.Add(item);
                }
            }
        }

        private void SettingsPage_Unloaded(object sender, RoutedEventArgs e)
        {
            if (this.DataContext is SettingsPageViewModel vm)
            {
                vm.PropertyChanged -= ViewModel_PropertyChanged;
                vm.Dispose();
            }
        }

        public SettingsPageViewModel ViewModel => (SettingsPageViewModel)this.DataContext;

        private void OnManageInsights(object sender, RoutedEventArgs e) => InsightsPageVisit.Open(settings: true);

        private void OnOpenActivity(object sender, RoutedEventArgs e) => ActivityVisit.Open();

        private void OnOpenGaiaIdentity(object sender, RoutedEventArgs e) => IdentityPageVisit.Open();

        private void backButton_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.NavigateBack();
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            // Ensure dialogs have a valid XamlRoot
            var xamlRootProvider = App.Current.ServiceHost.Services.GetService<IXamlRootProvider>();
            if (xamlRootProvider != null)
                xamlRootProvider.XamlRoot = this.XamlRoot;

            var loadModelsTask = ViewModel.LoadModelsAsync();
            var loadSpeechProviders = ViewModel.LoadSpeechProviders();
            var loadRealtimeProvidersTask = ViewModel.LoadRealtimeProvidersAsync();
            var loadVoicesTask = ViewModel.LoadVoicesAsync();
            var loadPromptsTask = ViewModel.LoadPromptsAsync();
            var loadCatalogSummariesTask = ViewModel.LoadSettingsCatalogSummariesAsync();
            var loadNotificationPreferencesTask = ViewModel.LoadNotificationPreferencesAsync();
            var loadConnectedDevicesTask = ViewModel.LoadConnectedDevicesAsync();
            var loadAuthorizationSessionsTask = ViewModel.LoadAuthorizationSessionsAsync();
            var loadCurrentUserTask = ViewModel.LoadCurrentUserAsync();

            await Task.WhenAll(
                loadModelsTask,
                loadSpeechProviders,
                loadRealtimeProvidersTask,
                loadVoicesTask,
                loadPromptsTask,
                loadCatalogSummariesTask,
                loadNotificationPreferencesTask,
                loadConnectedDevicesTask,
                loadAuthorizationSessionsTask,
                loadCurrentUserTask
            );
        }

        private async void RevokeAuthorizationSession_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { Tag: string sessionId })
            {
                await ViewModel.RevokeAuthorizationSessionAsync(sessionId);
            }
        }

        private async void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SettingsPageViewModel.IsConnectedDeviceEnrollmentOpen)
                && ViewModel.IsConnectedDeviceEnrollmentOpen)
            {
                await ShowConnectedDeviceEnrollmentDialogAsync();
            }
            else if (e.PropertyName == nameof(SettingsPageViewModel.IsConnectedDeviceRuleDialogOpen)
                && ViewModel.IsConnectedDeviceRuleDialogOpen)
            {
                await ShowConnectedDeviceRuleDialogAsync();
            }
            else if (e.PropertyName == nameof(SettingsPageViewModel.IsConnectedDeviceEventsDialogOpen)
                && ViewModel.IsConnectedDeviceEventsDialogOpen)
            {
                await ShowConnectedDeviceEventsDialogAsync();
            }
        }

        private async Task ShowConnectedDeviceEnrollmentDialogAsync()
        {
            if (_isShowingConnectedDeviceEnrollmentDialog)
            {
                return;
            }

            _isShowingConnectedDeviceEnrollmentDialog = true;

            try
            {
                var dialog = new ConnectedDeviceEnrollmentDialog
                {
                    DataContext = ViewModel,
                    XamlRoot = this.XamlRoot,
                    RequestedTheme = ActualTheme,
                };

                await dialog.ShowAsync();
            }
            finally
            {
                _isShowingConnectedDeviceEnrollmentDialog = false;
                ViewModel.IsConnectedDeviceEnrollmentOpen = false;
            }
        }

        private async Task ShowConnectedDeviceRuleDialogAsync()
        {
            if (_isShowingConnectedDeviceRuleDialog)
            {
                return;
            }

            _isShowingConnectedDeviceRuleDialog = true;

            try
            {
                var dialog = new ConnectedDeviceRuleDialog
                {
                    DataContext = ViewModel,
                    XamlRoot = this.XamlRoot,
                    RequestedTheme = ActualTheme,
                };

                await dialog.ShowAsync();
            }
            finally
            {
                _isShowingConnectedDeviceRuleDialog = false;
                ViewModel.IsConnectedDeviceRuleDialogOpen = false;
            }
        }

        private async Task ShowConnectedDeviceEventsDialogAsync()
        {
            if (_isShowingConnectedDeviceEventsDialog)
            {
                return;
            }

            _isShowingConnectedDeviceEventsDialog = true;

            try
            {
                var dialog = new ConnectedDeviceEventsDialog
                {
                    DataContext = ViewModel,
                    XamlRoot = this.XamlRoot,
                    RequestedTheme = ActualTheme,
                };

                await dialog.ShowAsync();
            }
            finally
            {
                _isShowingConnectedDeviceEventsDialog = false;
                ViewModel.IsConnectedDeviceEventsDialogOpen = false;
            }
        }

        private async void ForgetConnectedDevice_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: ConnectedDeviceViewModel device })
            {
                return;
            }

            var dialog = new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                RequestedTheme = ActualTheme,
                Title = "Forget revoked device?",
                Content = $"Forget {device.Title}? This removes it from your connected-device list and cannot be undone. Security audit records may remain for accountability.",
                PrimaryButtonText = "Forget",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
            };

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                await ViewModel.ForgetConnectedDeviceAsync(device);
            }
        }

        private async void OpenDefaultPromptDialog_Click(object sender, RoutedEventArgs e)
        {
            if (_isShowingDefaultPromptDialog)
            {
                return;
            }

            _isShowingDefaultPromptDialog = true;
            try
            {
                var dialog = new DefaultPromptDialog(
                    ViewModel.Prompts,
                    ViewModel.DefaultPromptId,
                    ViewModel.GetDefaultPromptVariables())
                {
                    XamlRoot = XamlRoot,
                    RequestedTheme = ActualTheme,
                };

                var result = await dialog.ShowAsync();
                if (result == ContentDialogResult.Primary && dialog.SelectedPrompt != null)
                {
                    ViewModel.SetDefaultPrompt(dialog.SelectedPrompt, dialog.ResultValues);
                }
                else if (result == ContentDialogResult.Secondary)
                {
                    ViewModel.ClearDefaultPrompt();
                }
            }
            finally
            {
                _isShowingDefaultPromptDialog = false;
            }
        }

    }
}
