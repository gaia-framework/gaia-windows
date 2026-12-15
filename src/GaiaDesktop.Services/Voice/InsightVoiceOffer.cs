using System.Buffers.Binary;
using Gaia.Sdk.Core;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.ViewModels.Insights;

namespace GaiaDesktop.Services.Voice;

public interface IInsightOfferPlayer
{
    Task SpeakAsync(CancellationToken token);
}

/// <summary>A single optional, generic prompt. Never sends audio or text into the conversation.</summary>
public sealed class InsightVoiceOffer(InsightsClient client, IGaiaTokenProvider identity,
    IInsightOfferPlayer player, TimeProvider? clock = null, IInsightUpdates? updates = null) : IDisposable
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private CancellationTokenSource? current;

    public void Begin(string conversationId, string sessionId, IAudioSessionService audio, CancellationToken token)
    {
        Stop();
        var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        current = source;
        _ = OfferAsync(conversationId, sessionId, audio, source);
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

    private async Task OfferAsync(string conversationId, string sessionId, IAudioSessionService audio, CancellationTokenSource source)
    {
        var token = source.Token;
        var authorization = identity as IGaiaAuthorizationNotifications;

        void Interrupt() => Cancel(source);

        void PermissionChanged(InsightChange change)
        {
            if (change is InsightChange.Preferences or InsightChange.Withdrawal)
                Interrupt();
        }

        void Listen(byte[] frame)
        {
            if (HasActivity(frame))
                Interrupt();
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

            if (await AllowedRevisionAsync(token) is not { } revision || audio.GetPlaybackPosition().QueuedSamples > 0)
                return;

            var announcement = await client.RequestAnnouncementAsync(conversationId, sessionId, token);
            if (string.IsNullOrWhiteSpace(announcement))
                return;

            token.ThrowIfCancellationRequested();
            if (await AllowedRevisionAsync(token) != revision || audio.GetPlaybackPosition().QueuedSamples > 0)
                return;

            token.ThrowIfCancellationRequested();
            // Only the locally authored prompt is spoken. Server content is never passed to synthesis.
            await player.SpeakAsync(token);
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

    private async Task<int?> AllowedRevisionAsync(CancellationToken token)
    {
        var permissions = await client.GetPreferencesAsync(token);
        if (!permissions.Enabled || !permissions.Voice || permissions.Paused)
            return null;

        var status = await client.GetStatusAsync(token);
        return InsightSettings.CanRequestVoiceOffer(status, permissions) ? permissions.Revision : null;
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
