using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI.Xaml.Controls;
using System;
using System.ComponentModel;

namespace GaiaDesktop.WinUI.Views.Dialogs
{
    public sealed partial class ConnectedDeviceRuleDialog : ContentDialog
    {
        private SettingsPageViewModel? _viewModel;

        public ConnectedDeviceRuleDialog()
        {
            this.InitializeComponent();
            this.DataContextChanged += ConnectedDeviceRuleDialog_DataContextChanged;
            this.Closed += ConnectedDeviceRuleDialog_Closed;
        }

        private void ConnectedDeviceRuleDialog_DataContextChanged(Microsoft.UI.Xaml.FrameworkElement sender, Microsoft.UI.Xaml.DataContextChangedEventArgs args)
        {
            SetViewModel(args.NewValue as SettingsPageViewModel);
        }

        private void SetViewModel(SettingsPageViewModel? viewModel)
        {
            if (_viewModel != null)
            {
                _viewModel.PropertyChanged -= ViewModel_PropertyChanged;
            }

            _viewModel = viewModel;

            if (_viewModel != null)
            {
                _viewModel.PropertyChanged += ViewModel_PropertyChanged;
            }
        }

        private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SettingsPageViewModel.IsConnectedDeviceRuleDialogOpen)
                && _viewModel?.IsConnectedDeviceRuleDialogOpen == false)
            {
                this.Hide();
            }
        }

        private void ConnectedDeviceRuleDialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
        {
            SetViewModel(null);
        }
    }
}
