using System.Buffers.Binary;
using System.Net;
using Gaia.Sdk.Core;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Insights;

namespace GaiaDesktop.Services.Voice;

public interface IInsightOfferPlayer
{
    Task SpeakAsync(CancellationToken token);

    Task SpeakTextAsync(string text, CancellationToken token) => throw new NotSupportedException();
}

/// <summary>A local voice offer. Details require a separate single-use decision in the same active call.</summary>
public sealed class InsightVoiceOffer(InsightsClient client, IGaiaTokenProvider identity,
    IInsightOfferPlayer player, TimeProvider? clock = null, IInsightUpdates? updates = null) : IDisposable
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private CancellationTokenSource? current;

    public const string Prompt = "I have a short briefing for you. Would you like to hear it?";

    public void Begin(string conversationId, string sessionId, IAudioSessionService audio, CancellationToken token,
        Action<InsightBriefingRequest?>? display = null)
    {
        Stop();
        var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        current = source;
        _ = OfferAsync(conversationId, sessionId, audio, source, display);
    }

    public void Stop()
    {
        if (Interlocked.Exchange(ref current, null) is { } source)
            Cancel(source);
    }

    private static void Cancel(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Completion and barge-in can race.
        }
    }

    private async Task OfferAsync(string conversationId, string sessionId, IAudioSessionService audio,
        CancellationTokenSource source, Action<InsightBriefingRequest?>? display)
    {
        var token = source.Token;
        var authorization = identity as IGaiaAuthorizationNotifications;
        InsightBriefingRequest? pending = null;

        void Interrupt() => Cancel(source);

        void PermissionChanged(InsightChange change)
        {
            if (change is InsightChange.Preferences or InsightChange.Withdrawal)
                Interrupt();
        }

        void Listen(byte[] frame)
        {
            if (HasActivity(frame) && Volatile.Read(ref pending)?.MicrophoneActivity() != true)
                Interrupt();
        }

        void ShowRequest(InsightBriefingRequest? request)
        {
            Volatile.Write(ref pending, request);
            display?.Invoke(request);
        }

        try
        {
            if (authorization == null || token.IsCancellationRequested)
                return;

            authorization.AuthorizationChanged += Interrupt;
            if (updates != null)
                updates.InsightsChanged += PermissionChanged;

            audio.AudioChunkCaptured += Listen;
            source.CancelAfter(TimeSpan.FromSeconds(15));

            // Reserve only at a quiet, uninterrupted opening. Never repeat an uncertain offer.
            await Task.Delay(TimeSpan.FromSeconds(3), time, token);
            if (audio.GetPlaybackPosition().QueuedSamples > 0)
                return;

            if (await PermissionsAsync(display != null, token) is not { } permission || Busy(audio))
                return;

            var call = new Call(conversationId, sessionId, audio, permission, source);
            await DeliverAsync(call, ShowRequest);
        }
        catch (Exception)
        {
            // The private inbox remains available on unavailable servers, cancellation and audio failure.
        }
        finally
        {
            audio.AudioChunkCaptured -= Listen;
            if (authorization != null)
                authorization.AuthorizationChanged -= Interrupt;

            if (updates != null)
                updates.InsightsChanged -= PermissionChanged;

            Interlocked.CompareExchange(ref current, null, source);
            source.Dispose();
        }
    }

    private sealed record Permissions(int Revision, bool Briefings);

    private sealed record Call(string ConversationId, string SessionId, IAudioSessionService Audio,
        Permissions Permission, CancellationTokenSource Source);

    private static bool Busy(IAudioSessionService audio) => audio.GetPlaybackPosition().QueuedSamples > 0;

    private async Task<InsightVoiceInvitation> ReserveAsync(Call call)
    {
        var token = call.Source.Token;
        if (call.Permission.Briefings)
        {
            try
            {
                return await client.RequestBriefingOfferAsync(call.ConversationId, call.SessionId, token);
            }
            catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.BadRequest)
            {
                // Older servers reject the new field during validation, before reserving anything.
                if (!await StillAllowedAsync(call))
                    return new(null, null, null);
            }
        }

        var announcement = await client.RequestAnnouncementAsync(call.ConversationId, call.SessionId, token);
        return new(announcement, null, null);
    }

    private async Task DeliverAsync(Call call, Action<InsightBriefingRequest?> show)
    {
        var token = call.Source.Token;
        var offer = await ReserveAsync(call);
        if (string.IsNullOrWhiteSpace(offer.Announcement) || !await StillAllowedAsync(call))
            return;

        if (offer.OfferId == null && offer.Count == null)
        {
            // The legacy announcement is always locally authored and contains no details.
            await player.SpeakAsync(token);
            return;
        }

        if (!call.Permission.Briefings || offer.Announcement != Prompt || offer.Count is not (>= 1 and <= 5)
            || !Guid.TryParseExact(offer.OfferId, "D", out var id) || id == Guid.Empty)
            return;

        // The initial reservation and checks have already consumed up to 15 seconds of the server's minute.
        call.Source.CancelAfter(TimeSpan.FromSeconds(43));
        await player.SpeakTextAsync(Prompt, token);
        token.ThrowIfCancellationRequested();
        var request = new InsightBriefingRequest(offer.Count.Value, time);
        bool accept;
        try
        {
            show(request);
            accept = await request.WaitForAnswerAsync(() => Busy(call.Audio), token);
        }
        finally
        {
            show(null);
        }

        if (!await StillAllowedAsync(call))
            return;

        var text = await client.AnswerBriefingOfferAsync(call.ConversationId, call.SessionId, offer.OfferId, accept, token);
        if (!string.IsNullOrWhiteSpace(text) && accept && await StillAllowedAsync(call))
        {
            call.Source.CancelAfter(TimeSpan.FromMinutes(2));
            await player.SpeakTextAsync(text, token);
        }
    }

    private async Task<bool> StillAllowedAsync(Call call)
    {
        var permission = await PermissionsAsync(call.Permission.Briefings, call.Source.Token);
        call.Source.Token.ThrowIfCancellationRequested();
        return permission == call.Permission && !Busy(call.Audio);
    }

    private async Task<Permissions?> PermissionsAsync(bool supportsBriefings, CancellationToken token)
    {
        var permissions = await client.GetPreferencesAsync(token);
        if (!permissions.Enabled || !permissions.Voice || permissions.Paused)
            return null;

        var status = await client.GetStatusAsync(token);
        if (!InsightSettings.CanRequestVoiceOffer(status, permissions))
            return null;

        // Channel capability only. The session-bound endpoint validates opt-in and Fresh status before reading sources.
        return new Permissions(permissions.Revision, supportsBriefings && status.ContinuityEnabled == true);
    }

    private static bool HasActivity(ReadOnlySpan<byte> pcm)
    {
        // Conservative peak detector. Ambient noise can suppress an offer, never enable one.
        while (pcm.Length >= 2)
        {
            if (BinaryPrimitives.ReadInt16LittleEndian(pcm) is < -300 or > 300)
                return true;

            pcm = pcm[2..];
        }

        return false;
    }

    public void Dispose() => Stop();
}
