using Gaia.Sdk.Core;
using Gaia.Sdk.Media;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;

namespace GaiaDesktop.Shared.ViewModels.Media;

public sealed class VideoRenderService : IDisposable
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<CancellationTokenSource, byte> _renders = new();
    private readonly MediaCreationClient _client;
    private readonly IInAppNotificationService _toast;
    private readonly IEventAggregator _events;

    public VideoRenderService(MediaCreationClient client, IInAppNotificationService toast, IEventAggregator events)
    {
        _client = client;
        _toast = toast;
        _events = events;
        _events.LogoutRequested += Logout;
    }

    public int Pending => _renders.Count;
    public event EventHandler? Changed;

    public async Task<VideoGenerationResponse> RenderAsync(VideoGenerationRequest request, CancellationTokenSource cancellation)
    {
        if (!_renders.TryAdd(cancellation, 0)) throw new InvalidOperationException("This video is already rendering.");
        Changed?.Invoke(this, EventArgs.Empty);
        string? mediaId = null;
        string title = "Video generation needs attention";
        string detail = "Check the Media Library before submitting again.";
        try
        {
            var result = await _client.GenerateVideoAsync(request, cancellation.Token);
            mediaId = result.Media.FirstOrDefault()?.Id;
            if (string.IsNullOrEmpty(mediaId)) throw new InvalidDataException("The server returned no saved video. Check your library before generating again.");
            title = "Video saved";
            detail = request.Prompt;
            return result;
        }
        catch (Exception ex) when (!cancellation.IsCancellationRequested)
        {
            if (ex is GaiaApiException { Uncertain: true } || ex is HttpRequestException or OperationCanceledException)
                detail = "Video status is uncertain. Check your library before submitting again.";
            else if (ex is GaiaApiException { StatusCode: System.Net.HttpStatusCode.Unauthorized, Code: "video_provider_rejected" })
                detail = "The video provider rejected its configured credential. Choose another provider or contact your administrator.";
            else if (ex is GaiaApiException { StatusCode: System.Net.HttpStatusCode.Unauthorized })
                detail = "Your session expired. Sign in again to create a video.";
            else
                detail = ex.Message;
            throw new InvalidOperationException(detail, ex);
        }
        finally
        {
            try
            {
                if (!cancellation.IsCancellationRequested)
                {
                    _toast.Display(title);
                    await _client.CreateVideoNotificationAsync(title, detail, mediaId, cancellation.Token);
                }
            }
            catch (Exception) when (!cancellation.IsCancellationRequested)
            {
                _toast.Display($"{title}. The notification could not be delivered.");
            }
            finally
            {
                _renders.TryRemove(cancellation, out _);
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private void Logout(object? sender, GaiaDesktop.Shared.Events.LogoutRequestedEvent args) => CancelPending();

    private void CancelPending()
    {
        foreach (var render in _renders.Keys)
        {
            try { render.Cancel(); }
            catch (ObjectDisposedException) { /* A completed operation released its lease. */ }
        }
    }

    public void Dispose()
    {
        _events.LogoutRequested -= Logout;
        CancelPending();
    }
}
