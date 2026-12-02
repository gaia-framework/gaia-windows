using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.ViewModels.Dialogs;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class ImageToolsDialog : ContentDialog
{
    private ImageToolsDialogViewModel ViewModel => (ImageToolsDialogViewModel)DataContext;
    public ImageToolsDialog()
    {
        InitializeComponent();
        var services = App.Current.ServiceHost.Services;
        DataContext = new ImageToolsDialogViewModel(services.GetRequiredService<ToolsSettingsPageViewModel>(), services.GetRequiredService<IUserSettingsService>());
    }
    private async void DialogOpened(ContentDialog sender, ContentDialogOpenedEventArgs args) => await LoadAsync();
    private async void RetryClicked(object sender, RoutedEventArgs e) => await LoadAsync();
    private async System.Threading.Tasks.Task LoadAsync()
    {
        LoadingProgress.Visibility = Visibility.Visible;
        try
        {
            await ViewModel.LoadAsync();
            DiscoveryNotice.Severity = ViewModel.HasLoadError ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
        }
        finally { LoadingProgress.Visibility = Visibility.Collapsed; }
    }
}
