using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class NotificationsPage : Page
    {
        public NotificationsPage()
        {
            InitializeComponent();

            DataContext = App.Current.ServiceHost.Services.GetService<NotificationsPageViewModel>();
        }

        public NotificationsPageViewModel ViewModel => (NotificationsPageViewModel)DataContext;

        protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
        {
            base.OnNavigatingFrom(e);
            ViewModel.Dispose();
        }
    }
}