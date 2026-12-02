using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Gaia.Sdk.Integrations;
using Gaia.Sdk.Contracts.Models.Integrations;
using GaiaDesktop.Shared.Services.Files;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Controls;

public sealed partial class GoogleDownloadLinks : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(GoogleDownloadLinks),
        new PropertyMetadata(string.Empty, (owner, _) => ((GoogleDownloadLinks)owner).RefreshLinks()));
    public string Text
    {
        get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value);
    }
    private GoogleDownloadOperation? _download;

    public GoogleDownloadLinks()
    {
        InitializeComponent();
    }

    private void RefreshLinks()
    {
        var links = GoogleDownloadLink.ParseText(Text);

        _download?.CancelIfMissing(links);

        if (Links == null)
            return;

        Links.ItemsSource = links;
        Links.Visibility = links.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateVisibility();
    }

    private async void DownloadClick(object sender, RoutedEventArgs args)
    {
        if (_download != null || sender is not FrameworkElement { DataContext: GoogleDownloadLink link })
            return;

        using var download = new GoogleDownloadOperation(link.Id, link.Provider);

        _download = download;

        GoogleDownloadedFile? file = null;

        Links.IsEnabled = false;
        Cancel.Visibility = Visibility.Visible;
        SetStatus("Downloading file…");

        try
        {
            var services = App.Current.ServiceHost.Services;
            var downloaded = await services.GetRequiredService<IIntegrationsClient>().DownloadProviderFileAsync(link.Provider, link.Id, download.Token);

            file = downloaded;
            download.Token.ThrowIfCancellationRequested();

            if (!IsLoaded)
                return;

            SetStatus("Choose where to save the file.");

            var extension = Path.GetExtension(file.FileName);

            if (extension.Length is < 2 or > 12 || !extension.Skip(1).All(char.IsAsciiLetterOrDigit))
                extension = ".bin";

            var written = false;

            await services.GetRequiredService<IFileService>().SaveStreamToFileAsync(file.FileName, extension, async (stream, token) =>
            {
                await stream.WriteAsync(downloaded.Bytes, token);
                written = true;
            }, download.Token);
            SetStatus(written ? $"Saved {file.FileName}." : "Integration download cancelled.");
        }
        catch (OperationCanceledException)
        {
            if (IsLoaded)
                SetStatus("Integration download cancelled.");
        }
        catch (Exception)
        {
            if (IsLoaded)
                SetStatus("This integration download is unavailable, expired, or larger than 10 MiB. Request the file again and retry.");
        }
        finally
        {
            if (file != null)
                CryptographicOperations.ZeroMemory(file.Bytes);

            _download = null;
            Links.IsEnabled = true;
            Cancel.Visibility = Visibility.Collapsed;
            UpdateVisibility();
        }
    }

    private void SetStatus(string text)
    {
        Status.Text = text;
        Status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        // An empty TextBlock still measures a line. Ordinary messages need no download slot.
        Visibility = Links.Visibility == Visibility.Visible || Status.Visibility == Visibility.Visible || _download != null
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CancelClick(object sender, RoutedEventArgs args) => _download?.Cancel();

    private void DownloadsUnloaded(object sender, RoutedEventArgs args) => _download?.Cancel();
}
