using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Core;
using Gaia.Sdk.Media;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;

namespace GaiaDesktop.Shared.ViewModels.Media;

public sealed class MusicRenderChangedEventArgs(bool finished) : EventArgs
{
    public bool Finished { get; } = finished;
}

/// <summary>Waits for library delivery independently of the composer. GAIA owns completion notifications.</summary>
public sealed class MusicRenderService : IDisposable
{
    private readonly MediaCreationClient _client;
    private readonly IEventAggregator _events;
    private readonly IInAppNotificationService _toast;
    private readonly ConcurrentDictionary<CancellationTokenSource, byte> _pending = new();

    public MusicRenderService(MediaCreationClient client, IEventAggregator events, IInAppNotificationService toast)
    {
        _client = client;
        _events = events;
        _toast = toast;
        _events.LogoutRequested += Logout;
    }

    public int Pending => _pending.Count;

    public event EventHandler<MusicRenderChangedEventArgs>? Changed;

    public async Task<MediaDto> RenderAsync(MusicGenerationRequest request, Func<bool>? isBackground = null)
    {
        using var logout = new CancellationTokenSource();
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(logout.Token);
        wait.CancelAfter(TimeSpan.FromMinutes(7));
        _pending.TryAdd(logout, 0);

        try
        {
            Changed?.Invoke(this, new(false));
            var result = await _client.GenerateMusicAsync(request, wait.Token);
            wait.Token.ThrowIfCancellationRequested();
            if (result.Media?.FirstOrDefault() is not { IsAudio: true, Id.Length: > 0 } saved)
                throw new InvalidDataException("No audio was returned. Check the library before generating again.");

            if (!result.CompletionNotified) _toast.Display("Music saved to your Media Library.");
            return saved;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException or GaiaApiException)
        {
            // The composer handles foreground errors. A lost response in the background may
            // mean the server never received the request and cannot send a notification.
            if (ex is not GaiaApiException && !logout.IsCancellationRequested && isBackground?.Invoke() == true)
                _toast.Display(Unconfirmed, 6000);

            throw new InvalidOperationException(FailureMessage(ex), ex);
        }
        finally
        {
            _pending.TryRemove(logout, out _);
            Changed?.Invoke(this, new(true));
        }
    }

    private static string FailureMessage(Exception error) => error switch
    {
        GaiaApiException { Uncertain: true } => Unconfirmed,
        GaiaApiException { Code: "music_provider_rejected", StatusCode: HttpStatusCode.Unauthorized } =>
            "The music provider rejected its configured credential. Contact your server administrator.",
        GaiaApiException { StatusCode: HttpStatusCode.Unauthorized } =>
            "Your session expired. Sign in again to create music.",
        GaiaApiException { StatusCode: HttpStatusCode.TooManyRequests } =>
            "Music generation is busy. Wait a moment before trying again.",
        GaiaApiException { StatusCode: HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout } => Unconfirmed,
        GaiaApiException api => api.Message,
        InvalidDataException invalid => invalid.Message,
        _ => Unconfirmed,
    };

    private const string Unconfirmed = "The track may still be generating. Check your library before trying again.";

    private void Logout(object? sender, LogoutRequestedEvent args) => CancelPending();

    private void CancelPending()
    {
        foreach (var request in _pending.Keys)
        {
            try { request.Cancel(); }
            catch (ObjectDisposedException) { /* The response arrived while signing out. */ }
        }
    }

    public void Dispose()
    {
        _events.LogoutRequested -= Logout;
        CancelPending();
    }
}
