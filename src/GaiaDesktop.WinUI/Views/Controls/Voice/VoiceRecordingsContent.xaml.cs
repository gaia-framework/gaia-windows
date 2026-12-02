using GaiaDesktop.Shared.ViewModels.Voice;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls.Voice;

public sealed partial class VoiceRecordingsContent : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(nameof(ViewModel), typeof(LiveCallViewModel), typeof(VoiceRecordingsContent), new PropertyMetadata(null));

    public LiveCallViewModel? ViewModel
    {
        get => (LiveCallViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    public static readonly DependencyProperty ShowErrorProperty = DependencyProperty.Register(nameof(ShowError), typeof(bool), typeof(VoiceRecordingsContent), new PropertyMetadata(true));

    public bool ShowError
    {
        get => (bool)GetValue(ShowErrorProperty);
        set => SetValue(ShowErrorProperty, value);
    }

    public VoiceRecordingsContent() => InitializeComponent();
}
