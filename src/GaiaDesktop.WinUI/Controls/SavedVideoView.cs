using System;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Models.Files;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace GaiaDesktop.WinUI.Controls;

public sealed class SavedVideoView : UserControl, IDisposable
{
    private readonly MediaPlayerElement _view = new() { AreTransportControlsEnabled = true, AutoPlay = false, Height = 220, MaxWidth = 520 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _details = new() { Content = "View video details" };
    private MediaPlayer? _player;
    private MediaSource? _source;
    private CancellationTokenSource? _load;
    private string? _identity;
    private bool _retried;

    public SavedVideoView()
    {
        var layout = new StackPanel { Spacing = 4 };
        layout.Children.Add(_view);
        layout.Children.Add(_status);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        actions.Children.Add(_details);
        var download = new Button { Content = "Download" };
        download.Click += async (_, _) =>
        {
            if (_identity == null || _load == null) return;
            var token = _load.Token;
            download.IsEnabled = false;
            try
            {
                var services = App.Current.ServiceHost.Services;
                var media = await services.GetRequiredService<IMediaService>().GetAsync(_identity, token);
                token.ThrowIfCancellationRequested();
                await services.GetRequiredService<IFileDownloadService>().DownloadFilesToFolderAsync(new FileDownloadRequest[] { new(media.SignedUrl, media.FileName, media.MimeType) });
            }
            catch (Exception) { if (!token.IsCancellationRequested) _status.Text = "Could not download this video."; }
            finally { download.IsEnabled = true; }
        };
        actions.Children.Add(download);
        layout.Children.Add(actions);
        Content = layout;
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => Release();
        DataContextChanged += (_, _) => Update();
        _details.Click += Details;
    }

    private void Update()
    {
        if (!IsLoaded) return;
        var id = (DataContext as MessageContentItem)?.MediaId;
        if (id == _identity) return;
        Release();
        _status.Text = "";
        if (string.IsNullOrWhiteSpace(id)) return;
        _identity = id;
        _load = new();
        _player = new MediaPlayer { AutoPlay = false };
        _player.MediaFailed += Failed;
        _view.SetMediaPlayer(_player);
        _ = LoadAsync(id, _load.Token);
    }

    private async Task LoadAsync(string id, CancellationToken token)
    {
        try
        {
            var media = await App.Current.ServiceHost.Services.GetRequiredService<IMediaService>().GetAsync(id, token);
            if (token.IsCancellationRequested || _player == null) return;
            if (!media.IsVideo || !Uri.TryCreate(media.SignedUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
                throw new InvalidOperationException();
            var next = MediaSource.CreateFromUri(uri);
            _player.Source = next;
            _source?.Dispose();
            _source = next;
            _status.Text = media.FileName;
        }
        catch (Exception) { if (!token.IsCancellationRequested) _status.Text = "Video unavailable."; }
    }

    private void Failed(MediaPlayer sender, MediaPlayerFailedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_player != sender || _identity == null || _load == null) return;
        if (_retried) { _status.Text = "Video playback is unavailable."; return; }
        _retried = true;
        _ = LoadAsync(_identity, _load.Token);
    });

    private async void Details(object sender, RoutedEventArgs args)
    {
        if (_identity == null) return;
        _details.IsEnabled = false;
        try
        {
            _player?.Pause();
            using var dialog = new Views.Dialogs.MediaPlaybackDialog(new Gaia.Sdk.Contracts.Dto.Media.MediaDto { Id = _identity, Type = "video" })
                { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
            await dialog.ShowAsync();
        }
        catch (Exception) { _status.Text = "Could not open video details."; }
        finally { _details.IsEnabled = true; }
    }

    public void Dispose() => Release();

    private void Release()
    {
        _load?.Cancel();
        _load?.Dispose();
        _load = null;
        if (_player != null)
        {
            _player.MediaFailed -= Failed;
            _player.Pause();
            _player.Source = null;
            _view.SetMediaPlayer(null);
            _player.Dispose();
        }
        _player = null;
        _source?.Dispose();
        _source = null;
        _identity = null;
        _retried = false;
    }
}
