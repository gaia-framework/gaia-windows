using Gaia.Sdk.Contracts.Dto.Media;
using GaiaDesktop.WinUI.Common.Converters;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Globalization;
using Windows.ApplicationModel.DataTransfer;

namespace GaiaDesktop.WinUI.Controls;

public sealed partial class LibraryMediaDetails : UserControl
{
    private string _fileName = "";

    public LibraryMediaDetails()
    {
        InitializeComponent();
    }

    public void Show(MediaDto media, int? width = null, int? height = null, double? duration = null)
    {
        Facts.Children.Clear();
        Facts.RowDefinitions.Clear();
        width ??= media.Resolution?.Width;
        height ??= media.Resolution?.Height;
        duration ??= media.Duration;

        AddFact("Model", media.GenerationModel);
        AddFact("Duration", duration > 0 ? $"{duration:0.##} s" : null);
        AddFact("Resolution", width > 0 && height > 0 ? $"{width} × {height}" : null);
        AddFact("Type", media.MimeType);
        AddFact("Size", media.FileSizeLabel);
        AddFact("Created", media.CreatedAt == default ? null : media.CreatedAt.LocalDateTime.ToString("g", CultureInfo.CurrentCulture));
        AddFact("Source", media.Origin?.Replace('_', ' '));
        AddFact("Filename", media.FileName);

        CopyText.Content = "Copy prompt";
        CopyName.Content = "Copy filename";
        _fileName = media.FileName;
        CopyName.Visibility = string.IsNullOrWhiteSpace(_fileName) ? Visibility.Collapsed : Visibility.Visible;
        TrackHeading.Visibility = media.IsMusic ? Visibility.Visible : Visibility.Collapsed;
        SongTitle.Text = media.SongTitle ?? "";
        SongTitle.Visibility = SongTitle.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MusicSummary.Text = media.IsMusic
            ? $"{LibraryCardTextConverter.RecordingSummary(media.MimeType, duration)} · {media.FileSizeLabel}" : "";
        CopySong.Content = "Copy song text";
        SongText.Text = media.SongText ?? "";
        SongSection.Visibility = string.IsNullOrWhiteSpace(SongText.Text) ? Visibility.Collapsed : Visibility.Visible;
        Prompt.Text = media.Prompt ?? "";
        if (string.IsNullOrWhiteSpace(media.Prompt)) FileInfo.IsExpanded = true;
        PromptSection.Visibility = string.IsNullOrWhiteSpace(media.Prompt) ? Visibility.Collapsed : Visibility.Visible;
        Feedback.Visibility = Visibility.Collapsed;
    }

    private void AddFact(string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;

        var row = Facts.RowDefinitions.Count;
        Facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var heading = new TextBlock { Text = label, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        var detail = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        Grid.SetRow(heading, row);
        Grid.SetRow(detail, row);
        Grid.SetColumn(detail, 1);
        Facts.Children.Add(heading);
        Facts.Children.Add(detail);
    }

    private void CopyPrompt(object sender, RoutedEventArgs e) => Copy(CopyText, Prompt.Text, "Prompt copied");

    private void CopySongText(object sender, RoutedEventArgs e) => Copy(CopySong, SongText.Text, "Song text copied");

    private void CopyFileName(object sender, RoutedEventArgs e) => Copy(CopyName, _fileName, "Filename copied");

    private void Copy(Button button, string value, string confirmation)
    {
        try
        {
            var data = new DataPackage();
            data.SetText(value);
            Clipboard.SetContent(data);
            button.Content = confirmation;
            Feedback.Visibility = Visibility.Collapsed;
            return;
        }
        catch (Exception)
        {
            Feedback.Text = "Clipboard unavailable. Select the text to copy it.";
        }

        Feedback.Visibility = Visibility.Visible;
    }
}
