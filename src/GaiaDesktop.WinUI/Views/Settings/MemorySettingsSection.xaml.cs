using GaiaDesktop.Shared.ViewModels.Settings;
using GaiaDesktop.WinUI.Views.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Settings;

public sealed partial class MemorySettingsSection : UserControl
{
    private bool _managerOpen;
    private bool _recallUpdateInFlight;

    public MemorySettingsViewModel ViewModel { get; }

    public MemorySettingsSection()
    {
        InitializeComponent();
        ViewModel = App.Current.ServiceHost.Services.GetRequiredService<MemorySettingsViewModel>();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.InitializeAsync();
    }

    private async void OnRecallToggled(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.CanUpdateRecall || _recallUpdateInFlight || sender is not ToggleSwitch toggle
            || toggle.IsOn == ViewModel.RecallEnabled) return;

        _recallUpdateInFlight = true;
        try
        {
            await ViewModel.UpdateRecallPreferenceAsync(toggle.IsOn);
        }
        finally
        {
            if (toggle.IsOn != ViewModel.RecallEnabled) toggle.IsOn = ViewModel.RecallEnabled;
            _recallUpdateInFlight = false;
        }
    }

    private async void OnManageMemoriesClicked(object sender, RoutedEventArgs e) =>
        await OpenManagerAsync(MemorySection.Preferences);

    private async void OnReviewLearnedClicked(object sender, RoutedEventArgs e) =>
        await OpenManagerAsync(MemorySection.Learned);

    private async void OnViewSavedClicked(object sender, RoutedEventArgs e) =>
        await OpenManagerAsync(MemorySection.Saved);

    private async Task OpenManagerAsync(MemorySection section)
    {
        if (_managerOpen) return;
        _managerOpen = true;
        var dialog = new MemoryManagementDialog(
            ViewModel,
            App.Current.ServiceHost.Services.GetRequiredService<Gaia.Sdk.Projects.ProjectsClient>(),
            section)
        {
            XamlRoot = XamlRoot,
        };

        try
        {
            await dialog.ShowAsync();
            await ViewModel.LoadSummaryAsync();
        }
        finally
        {
            _managerOpen = false;
        }
    }
}
