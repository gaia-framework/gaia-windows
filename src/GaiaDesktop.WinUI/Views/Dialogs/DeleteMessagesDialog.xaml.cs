using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views
{
    public sealed partial class DeleteMessagesDialog : ContentDialog
    {
        public bool IsDeleteConfirmed { get; private set; }

        public DeleteMessagesDialog()
        {
            InitializeComponent();
            Opened += (_, _) => IsDeleteConfirmed = false;
            PrimaryButtonClick += (_, _) => IsDeleteConfirmed = true;
        }
    }
}
