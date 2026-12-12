using GaiaDesktop.Services.WinUI.Dialogs;
using GaiaDesktop.Shared.ViewModels.ConnectedDevices;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Services;
using GaiaDesktop.WinUI.Views.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.ComponentModel;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class ConnectedDevicesPage : Page
    {
        private bool _isShowingConnectedDeviceEnrollmentDialog;
        private bool _isShowingConnectedDeviceRuleDialog;
        private bool _isShowingConnectedDeviceEventsDialog;

        public ConnectedDevicesPage()
        {
            InitializeComponent();

            DataContext = App.Current.ServiceHost.Services.GetService<SettingsPageViewModel>();

            if (DataContext is SettingsPageViewModel vm)
            {
                vm.PropertyChanged += ViewModel_PropertyChanged;
            }

            Unloaded += ConnectedDevicesPage_Unloaded;
        }

        public SettingsPageViewModel ViewModel => (SettingsPageViewModel)DataContext;

        private void DeviceSummary_SizeChanged(object sender, SizeChangedEventArgs args)
        {
            DeviceSummary.Columns = args.NewSize.Width switch
            {
                >= 950 => 6,
                >= 470 => 3,
                >= 300 => 2,
                _ => 1
            };
        }

        private void ConnectedDevicesPage_Unloaded(object sender, RoutedEventArgs e)
        {
            if (DataContext is SettingsPageViewModel vm)
            {
                vm.PropertyChanged -= ViewModel_PropertyChanged;
                vm.Dispose();
            }
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            var xamlRootProvider = App.Current.ServiceHost.Services.GetService<IXamlRootProvider>();
            if (xamlRootProvider != null)
            {
                xamlRootProvider.XamlRoot = XamlRoot;
            }

            await ViewModel.LoadConnectedDevicesAsync();
        }

        private async void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SettingsPageViewModel.SelectedConnectedDevicesFleetTab))
            {
                DispatcherQueue.TryEnqueue(() => FleetScrollViewer.ChangeView(null, 0, null, true));
            }
            else if (e.PropertyName == nameof(SettingsPageViewModel.IsConnectedDeviceEnrollmentOpen)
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
                    XamlRoot = XamlRoot,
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
                    XamlRoot = XamlRoot,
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
                    XamlRoot = XamlRoot,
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
                XamlRoot = XamlRoot,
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

        private void OpenRealtimeMedia_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.SelectConnectedDevicesFleetTabCommand.Execute("live");
        }

        private void CopyDeviceId_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { DataContext: ConnectedDeviceViewModel device } button) return;

            try
            {
                var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
                data.SetText(device.Id);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
                button.Content = "ID copied";
            }
            catch
            {
                button.Content = "Select the ID to copy";
            }
        }

        private async void InvestigateDevice_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: string tab } element) return;
            var id = element.DataContext switch
            {
                ConnectedDeviceEventViewModel item => item.DeviceId,
                ConnectedDeviceCommandHistoryItemViewModel item => item.DeviceId,
                ConnectedDeviceViewModel item => item.Id,
                _ => null,
            };
            await ViewModel.InvestigateDeviceAsync(id, tab);
        }

        private async void RealtimeMedia_DeviceRequested(object? sender, string deviceId)
        {
            await ViewModel.InvestigateDeviceAsync(deviceId, "devices");
        }
    }
}
