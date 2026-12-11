using GaiaDesktop.Shared.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Dialogs
{
    public sealed partial class EditAssistantDialog : ContentDialog
    {
        public EditAssistantDialog()
        {
            InitializeComponent();
        }

        public EditAssistantDialogViewModel ViewModel => (EditAssistantDialogViewModel)DataContext;

        public bool IdentityRequested { get; private set; }

        private void OnIdentity(object sender, RoutedEventArgs e)
        {
            IdentityRequested = true;
            Hide();
        }

        private async void ContentDialog_Loaded(object sender, RoutedEventArgs e)
        {
            await ViewModel.LoadCatalogsAsync();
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
                args.Cancel = !await ViewModel.SaveAsync();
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
