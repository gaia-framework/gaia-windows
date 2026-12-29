using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace GaiaDesktop.WinUI.Views.Pages
{
    public sealed partial class VoiceChatPage : Page
    {
        private VoiceChatViewModel? ViewModel => DataContext as VoiceChatViewModel;

        private async void OpenDesk(object sender, RoutedEventArgs args)
            => await GaiaDesktop.WinUI.Views.Dialogs.DeskDialog.ShowDeskAsync(this,
                (sender as FrameworkElement)?.Tag as string);

        public VoiceChatPage()
        {
            this.InitializeComponent();
            LiveHeader.PresentationChanged += visible =>
            {
                HeaderIcon.Visibility = HeaderIntro.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
            };

            this.DataContext =
                App.Current.ServiceHost.Services.GetService<VoiceChatViewModel>();

            this.Loaded += VoiceChatPage_Loaded;
            this.SizeChanged += (_, args) => UpdateLayoutState(args.NewSize.Width);
        }

        private async void VoiceChatPage_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateLayoutState(ActualWidth);

            if (ViewModel != null)
            {
                await ViewModel.LoadRealtimeProvidersAsync();
            }
        }

        private void UpdateLayoutState(double width)
        {
            string state;
            if (width >= 1120)
                state = "WideLayout";
            else if (width >= 760)
                state = "NarrowLayout";
            else
                state = "CompactLayout";
            VisualStateManager.GoToState(this, state, false);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);

            if (ViewModel != null)
            {
                _ = ViewModel.HandlePageNavigatedFromAsync();
            }
        }

        private async void OpenCompanionButton_Click(object sender, RoutedEventArgs e)
        {
            var companionWindowService = App.Current.ServiceHost.Services.GetRequiredService<IVoiceCompanionWindowService>();
            await companionWindowService.ShowAsync();
        }
    }
}
