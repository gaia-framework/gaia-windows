using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Dto.Media;
using GaiaDesktop.Shared.Services.Media;

namespace GaiaDesktop.Shared.ViewModels.Media;

public sealed class MediaPlaybackViewModel(IMediaService mediaService, string mediaId) : ObservableObject, IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private MediaDto? _media;
    private string? _error;
    private bool _loading;
    private bool _deliveryRefreshAttempted;
    private bool _disposed;

    public MediaDto? Media { get => _media; private set => SetProperty(ref _media, value); }
    public string? Error { get => _error; private set { SetProperty(ref _error, value); OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => Error != null;
    public bool IsLoading { get => _loading; private set => SetProperty(ref _loading, value); }

    public async Task LoadAsync()
    {
        if (_disposed || IsLoading) return;
        IsLoading = true;
        Error = null;
        Media = null;
        try
        {
            var media = await mediaService.GetAsync(mediaId, _lifetime.Token);
            if (_disposed) return;
            if ((!media.IsAudio && !media.IsVideo) ||
                !Uri.TryCreate(media.SignedUrl, UriKind.Absolute, out var url) ||
                url.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("No playable media delivery is available.");
            Media = media;
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // Disposal cancels pending playback requests.
        }
        catch { if (!_disposed) Error = "This media could not be loaded. Retry to request a fresh playback link."; }
        finally { IsLoading = false; }
    }

    public async Task RecoverDeliveryAsync()
    {
        if (_disposed || IsLoading) return;
        if (_deliveryRefreshAttempted)
        {
            Media = null;
            Error = "Playback failed. Retry, or download the item to play it with another application.";
            return;
        }
        _deliveryRefreshAttempted = true;
        await LoadAsync();
    }

    public void ReportDirectPlaybackError() => Error = "This clip could not be played. Retry or select the file again.";

    public void ClearDirectPlaybackError() => Error = null;

    public Task RetryAsync()
    {
        _deliveryRefreshAttempted = false;
        return LoadAsync();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
        Media = null;
    }
}
