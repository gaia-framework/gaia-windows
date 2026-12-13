using GaiaDesktop.Shared.ViewModels.Companion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Companion;

public sealed partial class CompanionSettingsSection : UserControl
{
    private readonly CompanionViewModel model;

    public CompanionSettingsSection()
    {
        InitializeComponent();
        model = App.Current.ServiceHost.Services.GetRequiredService<CompanionViewModel>();
        Options.DataContext = model;
        Loaded += (_, _) =>
        {
            model.Changed += Refresh;
            Refresh();
            _ = model.InitializeAsync();
        };
        Unloaded += (_, _) => model.Changed -= Refresh;
    }

    private void Refresh()
    {
        Unavailable.Visibility = model.Ready ? Visibility.Collapsed : Visibility.Visible;
        Features.Visibility = model.Enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Reset_Click(object sender, RoutedEventArgs args) => model.Reset();
}
