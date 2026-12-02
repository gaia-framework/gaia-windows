using GaiaDesktop.Shared.ViewModels.Assistants;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls
{
    public sealed partial class AssistantToolPicker : UserControl
    {
        public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
            nameof(ViewModel),
            typeof(AssistantToolSelectionViewModel),
            typeof(AssistantToolPicker),
            new PropertyMetadata(null, OnViewModelChanged));

        public AssistantToolPicker()
        {
            InitializeComponent();
        }

        public AssistantToolSelectionViewModel? ViewModel
        {
            get => (AssistantToolSelectionViewModel?)GetValue(ViewModelProperty);
            set => SetValue(ViewModelProperty, value);
        }

        private static void OnViewModelChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
        {
            ((AssistantToolPicker)sender).DataContext = args.NewValue;
        }
    }
}
