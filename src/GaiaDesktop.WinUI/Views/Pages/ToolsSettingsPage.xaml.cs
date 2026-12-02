using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class ToolsSettingsPage : Page
    {
        public ToolsSettingsPage()
        {
            InitializeComponent();
            DataContext = App.Current.ServiceHost.Services.GetRequiredService<ToolsSettingsPageViewModel>();
        }

        public ToolsSettingsPageViewModel ViewModel => (ToolsSettingsPageViewModel)DataContext;


        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            await ViewModel.LoadCommand.ExecuteAsync(null);
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (Frame.CanGoBack)
            {
                Frame.GoBack();
                return;
            }

            Frame.Navigate(typeof(SettingsPage));
        }
    }
}
