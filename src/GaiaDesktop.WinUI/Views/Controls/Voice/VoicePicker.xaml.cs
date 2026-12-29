using System;
using System.Collections.ObjectModel;
using System.Linq;
using Gaia.Sdk.Contracts.Dto.Realtime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls.Voice;

public sealed partial class VoicePicker : UserControl
{
    public static readonly DependencyProperty VoicesProperty = DependencyProperty.Register(
        nameof(Voices), typeof(object), typeof(VoicePicker), new PropertyMetadata(null));

    public static readonly DependencyProperty SelectedVoiceProperty = DependencyProperty.Register(
        nameof(SelectedVoice), typeof(RealtimeVoiceInfoDto), typeof(VoicePicker), new PropertyMetadata(null));

    public ObservableCollection<RealtimeVoiceInfoDto>? Voices
    {
        get => (ObservableCollection<RealtimeVoiceInfoDto>?)GetValue(VoicesProperty);
        set => SetValue(VoicesProperty, value);
    }

    public RealtimeVoiceInfoDto? SelectedVoice
    {
        get => (RealtimeVoiceInfoDto?)GetValue(SelectedVoiceProperty);
        set => SetValue(SelectedVoiceProperty, value);
    }

    public VoicePicker() => InitializeComponent();

    public static Visibility Searchable(ObservableCollection<RealtimeVoiceInfoDto>? voices) =>
        voices is { Count: > 30 } ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Compact(ObservableCollection<RealtimeVoiceInfoDto>? voices) =>
        Searchable(voices) == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void Open(object sender, object args)
    {
        Search.Text = string.Empty;
        FilterVoices();
        Search.Focus(FocusState.Programmatic);
        if (SelectedVoice != null)
            Matches.ScrollIntoView(SelectedVoice);
    }

    private void SearchChanged(object sender, TextChangedEventArgs args) => FilterVoices();

    private void FilterVoices()
    {
        var query = Search.Text.Trim();
        var voices = Voices?.Where(voice =>
            voice.DisplayLabel.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            (voice.Type?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false)).ToList() ?? [];

        Matches.ItemsSource = voices;
        Matches.SelectedItem = SelectedVoice;
        Empty.Visibility = voices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Choose(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is RealtimeVoiceInfoDto voice && Voices?.Contains(voice) == true)
            SelectedVoice = voice;

        Choices.Hide();
    }
}
