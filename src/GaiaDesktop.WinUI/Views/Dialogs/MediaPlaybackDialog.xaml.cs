using Gaia.Sdk.Contracts.Dto.Media;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.ViewModels.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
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

    public MediaPlaybackDialog(Uri deliveryUrl) : this(new MediaDto { Type = "video" })
    {
        _deliveryUrl = deliveryUrl;
        Title = "Play video";
    }

    public MediaPlaybackDialog(Windows.Storage.StorageFile clip) : this(new MediaDto { Type = "video" })
    {
        _localClip = clip;
        Title = "Play video";
    }

    public MediaPlaybackDialog(MediaDto media)
    {
        var services = App.Current.ServiceHost.Services;
        ViewModel = new(services.GetRequiredService<IMediaService>(), media.Id);
        _events = services.GetRequiredService<IEventAggregator>();
        _audio = media.IsAudio;
        InitializeComponent();
        Title = _audio ? "Audio details" : "Video details";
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
        if (_localClip == null && _deliveryUrl == null)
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
            _source = _localClip != null ? MediaSource.CreateFromStorageFile(_localClip) : MediaSource.CreateFromUri(_deliveryUrl!);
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
            XamlRoot?.Size.Width ?? 1100, XamlRoot?.Size.Height ?? 800, 980, 1000, verticalChrome: 180);
        BodyScroll.Width = viewport.Width;
        double contentWidth = Math.Max(0, viewport.Width - PlaybackLayout.Margin.Right);
        BodyScroll.MaxHeight = viewport.Height;
        PlayerSurface.Height = _audio ? Math.Min(150, viewport.Height) :
            Math.Min(contentWidth * 9 / 16, viewport.Height * (Info.Visibility == Visibility.Visible ? 0.64 : 1));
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
            if (_localClip != null || _deliveryUrl != null) ViewModel.ReportDirectPlaybackError();
            else await ViewModel.RecoverDeliveryAsync();
        });

    private async void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (_localClip != null || _deliveryUrl != null) LoadDirectSource();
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
    }
}
