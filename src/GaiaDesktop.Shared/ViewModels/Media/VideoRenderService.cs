using Gaia.Sdk.Core;
using Gaia.Sdk.Media;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Notifications;

namespace GaiaDesktop.Shared.ViewModels.Media;

public sealed class VideoRenderService : IDisposable
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<CancellationTokenSource, byte> _renders = new();
    private readonly MediaCreationClient _client;
    private readonly IEventAggregator _events;
    private readonly INotificationService _notifications;
    private readonly IGaiaEndpointProvider? _endpoint;
    private readonly IGaiaAuthorizationNotifications? _authorization;

    private (string? Server, long? Generation) CurrentScope =>
        (_endpoint?.ApiBaseUrl, _authorization?.AuthorizationGeneration);

    public VideoRenderService(MediaCreationClient client, INotificationService notifications, IEventAggregator events,
        IGaiaEndpointProvider? endpoint = null, IGaiaTokenProvider? tokens = null)
    {
        _endpoint = endpoint;
        _authorization = tokens as IGaiaAuthorizationNotifications;
        _client = client;
        _events = events;
        _notifications = notifications;
        _events.LogoutRequested += Logout;
    }

    public int Pending => _renders.Count;
    public event EventHandler? Changed;

    public async Task<VideoGenerationResponse> RenderAsync(VideoGenerationRequest request, CancellationTokenSource cancellation)
    {
        var owner = CurrentScope;
        if (!_renders.TryAdd(cancellation, 0)) throw new InvalidOperationException("This video is already rendering.");
        Changed?.Invoke(this, EventArgs.Empty);
        string? mediaId = null;
        try
        {
            var result = await _client.GenerateVideoAsync(request, cancellation.Token);
            var savedId = result.Media.FirstOrDefault()?.Id;
            if (string.IsNullOrWhiteSpace(savedId))
                throw new InvalidDataException("The server returned no saved video. Check your library before generating again.");

            mediaId = savedId;
            return result;
        }
        catch (Exception ex) when (!cancellation.IsCancellationRequested)
        {
            string detail;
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
                if (!cancellation.IsCancellationRequested && owner == CurrentScope)
                    await NotifyAsync(new VideoResultAlert(mediaId != null, mediaId), owner, cancellation.Token);
            }
            finally
            {
                _renders.TryRemove(cancellation, out _);
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private async Task NotifyAsync(VideoResultAlert alert, (string? Server, long? Generation) owner, CancellationToken cancellation)
    {
        string? id;
        try
        {
            var saved = await _client.CreateVideoNotificationWithResultAsync(alert.Title, alert.Preview, alert.MediaId, cancellation);
            id = saved?.Id;
        }
        catch (Exception ex) when (!cancellation.IsCancellationRequested)
        {
            // A lost response can follow a successful save and push. Only report a definite rejection.
            if (owner == CurrentScope && IsDefiniteRejection(ex))
                _notifications.PresentVideoResult(alert, null, deliveryFailed: true);
            return;
        }

        // The socket may deliver the same notice before or after this response, or be disconnected.
        // Older servers without a receipt can still deliver the live event.
        if (!cancellation.IsCancellationRequested && owner == CurrentScope && !string.IsNullOrWhiteSpace(id))
            _notifications.PresentVideoResult(alert, id);
    }

    private static bool IsDefiniteRejection(Exception exception) =>
        exception is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized } ||
        exception is GaiaApiException { Uncertain: not true } error && (int)error.StatusCode is >= 400 and < 500 and not 408;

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
