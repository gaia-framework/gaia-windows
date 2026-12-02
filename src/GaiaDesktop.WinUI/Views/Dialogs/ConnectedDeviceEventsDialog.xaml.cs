using Microsoft.UI.Xaml.Controls;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.WinUI.Views.Dialogs
{
    public sealed partial class ConnectedDeviceEventsDialog : ContentDialog
    {
        public ConnectedDeviceEventsDialog()
        {
            InitializeComponent();
        }

        private async void OpenHistory_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            if (DataContext is not SettingsPageViewModel { SelectedConnectedDeviceEventsDevice: { } device } viewModel) return;
            Hide();
            await viewModel.InvestigateDeviceAsync(device.Id, "events");
        }
    }
}
