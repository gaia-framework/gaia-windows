using GaiaDesktop.Shared.ViewModels.Voice;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;

namespace GaiaDesktop.WinUI.Views.Controls.Voice;

public sealed partial class VoiceTaskContent : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(nameof(ViewModel), typeof(VoiceTaskViewModel), typeof(VoiceTaskContent), new PropertyMetadata(null));

    public VoiceTaskViewModel? ViewModel
    {
        get => (VoiceTaskViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    public event EventHandler<VoiceDeskReview>? DeskReviewRequested;

    private void OpenDesk(object sender, RoutedEventArgs args)
    {
        if (ViewModel is { } task && sender is FrameworkElement { Tag: string id })
            DeskReviewRequested?.Invoke(this, new(task, id));
    }

    public VoiceTaskContent() => InitializeComponent();
}
