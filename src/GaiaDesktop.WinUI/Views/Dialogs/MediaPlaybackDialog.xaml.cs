using Gaia.Sdk.Contracts.Dto.Media;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.ViewModels.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.IO;
using GaiaDesktop.Shared.Services.Files;
using Windows.Storage.Streams;
using System.ComponentModel;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class MediaPlaybackDialog : ContentDialog, IDisposable
{
    private readonly MediaPlayer _player = new() { AutoPlay = true };
    private readonly IEventAggregator _events;
    private readonly bool _audio;
    private MediaSource? _source;
    private bool _disposed;

    public MediaPlaybackViewModel ViewModel { get; }

    private readonly Windows.Storage.StorageFile? _localClip;
    private readonly Uri? _deliveryUrl;

    private IRandomAccessStream? _inlineClip;
    private string? _inlineMime;

    internal static MediaPlaybackDialog FromDataUrl(string url, bool audio)
    {
        if (url.Length > ChatMediaAttachment.MaximumEncodedBytes) throw new InvalidDataException("Attachment exceeds the playback limit.");
        var comma = url.IndexOf(',');
        if (comma < 0 || comma > 32) throw new InvalidDataException("Invalid media attachment.");
        var header = url[..comma].ToLowerInvariant();
        string[] allowed = audio ? ["audio/wav", "audio/mpeg", "audio/mp4", "audio/ogg", "audio/webm"] : ["video/mp4"];
        var mime = Array.Find(allowed, value => header == $"data:{value};base64") ?? throw new InvalidDataException("Unsupported attachment format.");
        var bytes = Convert.FromBase64String(url[(comma + 1)..]);
        return new MediaPlaybackDialog(new MediaDto { Type = audio ? "audio" : "video" })
        {
            _inlineClip = new MemoryStream(bytes, writable: false).AsRandomAccessStream(),
            _inlineMime = mime,
            Title = audio ? "Play audio" : "Play video",
        };
    }

    public MediaPlaybackDialog(Uri deliveryUrl, bool audio = false) : this(new MediaDto { Type = audio ? "audio" : "video" })
    {
        _deliveryUrl = deliveryUrl;
        Title = audio ? "Play audio" : "Play video";
    }

    public MediaPlaybackDialog(Windows.Storage.StorageFile clip, bool audio = false) : this(new MediaDto { Type = audio ? "audio" : "video" })
    {
        _localClip = clip;
        Title = audio ? "Play audio" : "Play video";
    }

    public MediaPlaybackDialog(MediaDto media)
    {
        var services = App.Current.ServiceHost.Services;
        ViewModel = new(services.GetRequiredService<IMediaService>(), media.Id);
        _events = services.GetRequiredService<IEventAggregator>();
        _audio = media.IsAudio;
        InitializeComponent();
        Title = _audio ? "Audio details" : "Video details";
        if (_audio) PlayerSurface.Background = null;
        Player.SetMediaPlayer(_player);
        _player.MediaFailed += Player_Failed;
        _player.MediaOpened += PlayerOpened;
        ViewModel.PropertyChanged += ViewModel_Changed;
        Loaded += Dialog_Loaded;
        Closed += (_, _) => Dispose();
        _events.LogoutRequested += Logout_Requested;
    }

    private async void Dialog_Loaded(object sender, RoutedEventArgs e)
    {
        ResizePlayer();
        if (XamlRoot != null) XamlRoot.Changed += Root_Changed;
        if (_localClip == null && _deliveryUrl == null && _inlineClip == null)
            await ViewModel.LoadAsync();
        else
            LoadDirectSource();
    }

    private void LoadDirectSource()
    {
        _player.Source = null;
        _source?.Dispose();
        _source = null;
        ViewModel.ClearDirectPlaybackError();
        try
        {
            if (_inlineClip != null)
            {
                _inlineClip.Seek(0);
                _source = MediaSource.CreateFromStream(_inlineClip, _inlineMime!);
            }
            else
            {
                _source = _localClip != null ? MediaSource.CreateFromStorageFile(_localClip) : MediaSource.CreateFromUri(_deliveryUrl!);
            }
            _player.Source = _source;
        }
        catch (Exception)
        {
            ViewModel.ReportDirectPlaybackError();
        }
    }

    private void Root_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        ResizePlayer();
        if (!sender.IsHostVisible) _player.Pause();
    }

    private void ResizePlayer()
    {
        var viewport = GaiaDesktop.WinUI.Helpers.DialogViewport.Constrain(
            XamlRoot?.Size.Width ?? 1100, XamlRoot?.Size.Height ?? 800, _audio ? 540 : 980, 1000, verticalChrome: 180);
        PlaybackViewport.Width = viewport.Width;
        double contentWidth = viewport.Width;
        PlaybackViewport.MaxHeight = viewport.Height;
        if (_audio)
            PlayerSurface.Height = Math.Min(76, viewport.Height);
        else
        {
            var heightFraction = Info.Visibility == Visibility.Visible ? 0.64 : 1;
            PlayerSurface.Height = Math.Min(contentWidth * 9 / 16, viewport.Height * heightFraction);
        }
        Player.TransportControls.IsCompact = contentWidth < 600;
    }

    private void ViewModel_Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed || e.PropertyName != nameof(ViewModel.Media)) return;
        _player.Source = null;
        _source?.Dispose();
        _source = null;
        if (ViewModel.Media is { } media)
        {
            _source = MediaSource.CreateFromUri(new Uri(media.SignedUrl));
            _player.Source = _source;
            ShowFacts(media);
        }
    }

    private void PlayerOpened(MediaPlayer sender, object args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_disposed && ViewModel.Media is { } media) ShowFacts(media);
    });

    private void ShowFacts(MediaDto media)
    {
        if (media.IsMusic) Title = "Music details";
        Info.Visibility = Visibility.Visible;
        var session = _player.PlaybackSession;
        var seconds = session.NaturalDuration.TotalSeconds > 0 ? session.NaturalDuration.TotalSeconds : media.Duration;
        var width = session.NaturalVideoWidth > 0 ? (int)session.NaturalVideoWidth : media.Resolution?.Width;
        var height = session.NaturalVideoHeight > 0 ? (int)session.NaturalVideoHeight : media.Resolution?.Height;
        Info.Show(media, width, height, seconds);
        ResizePlayer();
    }

    private void Player_Failed(MediaPlayer sender, MediaPlayerFailedEventArgs args) =>
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (_disposed) return;
            if (_localClip != null || _deliveryUrl != null || _inlineClip != null) ViewModel.ReportDirectPlaybackError();
            else await ViewModel.RecoverDeliveryAsync();
        });

    private async void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (_localClip != null || _deliveryUrl != null || _inlineClip != null) LoadDirectSource();
        else await ViewModel.RetryAsync();
    }

    private void Logout_Requested(object? sender, LogoutRequestedEvent args) =>
        DispatcherQueue.TryEnqueue(() => Hide());

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (XamlRoot != null) XamlRoot.Changed -= Root_Changed;
        _events.LogoutRequested -= Logout_Requested;
        ViewModel.PropertyChanged -= ViewModel_Changed;
        ViewModel.Dispose();
        _player.MediaOpened -= PlayerOpened;
        _player.MediaFailed -= Player_Failed;
        _player.Pause();
        _player.Source = null;
        Player.SetMediaPlayer(null);
        _source?.Dispose();
        _player.Dispose();
        _inlineClip?.Dispose();
    }
}
