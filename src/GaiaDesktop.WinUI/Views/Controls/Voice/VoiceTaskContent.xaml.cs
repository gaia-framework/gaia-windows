using GaiaDesktop.Shared.ViewModels.Voice;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls.Voice;

public sealed partial class VoiceTaskContent : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(nameof(ViewModel), typeof(VoiceTaskViewModel), typeof(VoiceTaskContent), new PropertyMetadata(null));

    public VoiceTaskViewModel? ViewModel
    {
        get => (VoiceTaskViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    public VoiceTaskContent() => InitializeComponent();
}
