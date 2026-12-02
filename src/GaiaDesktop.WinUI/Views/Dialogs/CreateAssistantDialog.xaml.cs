using GaiaDesktop.Shared.ViewModels.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Dialogs
{
    public sealed partial class CreateAssistantDialog : ContentDialog
    {
        public CreateAssistantDialog()
        {
            InitializeComponent();
            DataContext = App.Current.ServiceHost.Services.GetRequiredService<AssistantDialogViewModel>();
        }

        public AssistantDialogViewModel ViewModel => (AssistantDialogViewModel)DataContext;

        private async void ContentDialog_Loaded(object sender, RoutedEventArgs e)
        {
            await ViewModel.InitializeAsync();
            AssistantNameTextBox.Focus(FocusState.Programmatic);
        }

        private async void ContentDialog_PrimaryButtonClick(
            ContentDialog sender,
            ContentDialogButtonClickEventArgs args)
        {
            ShowAssistantForm();
            args.Cancel = true;
            var deferral = args.GetDeferral();
            try
            {
                args.Cancel = !await ViewModel.CreateAssistantAsync();
            }
            finally
            {
                deferral.Complete();
            }
        }

        private void ShowToolSelection_Click(object sender, RoutedEventArgs e)
        {
            AssistantFormScrollViewer.Visibility = Visibility.Collapsed;
            ToolSelectionView.Visibility = Visibility.Visible;
            ToolBackButton.Focus(FocusState.Programmatic);
        }

        private void ShowAssistantForm_Click(object sender, RoutedEventArgs e)
        {
            ShowAssistantForm();
            ChooseToolsButton.Focus(FocusState.Programmatic);
        }

        private void ShowAssistantForm()
        {
            ToolSelectionView.Visibility = Visibility.Collapsed;
            AssistantFormScrollViewer.Visibility = Visibility.Visible;
        }
    }
}
