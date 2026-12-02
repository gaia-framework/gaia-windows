using System.Net;
using Gaia.Sdk.Core;
using Gaia.Sdk.Protocol.Models;

namespace Gaia.Sdk.Protocol;

public static class ProtocolWorkflows
{
    public static async Task<UsersCurrentUser?> GetMeAsync(this GaiaProtocolClient client, CancellationToken cancellationToken = default)
    {
        try
        {
            return await client.UsersGetCurrentAsync(cancellationToken);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Unauthorized)
        {
            return null;
        }
        catch (GaiaSessionExpiredException)
        {
            return null;
        }
    }

    /// <summary>Ends the server session. The host manages any locally stored credentials.</summary>
    public static async Task LogoutAsync(this GaiaProtocolClient client, CancellationToken cancellationToken = default)
    {
        try
        {
            await client.AuthLogoutAsync(cancellationToken: cancellationToken);
        }
        catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            // The Node helper treats these responses as an already signed-out session.
        }
        catch (GaiaSessionExpiredException)
        {
            // The session expired and the host has no replacement token.
        }
    }

    /// <summary>Older deployments without the capabilities endpoint cannot offer voice cloning.</summary>
    public static async Task<GetVoiceCloningCapabilitiesResponse> GetCloningCapabilitiesAsync(this GaiaProtocolClient client,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await client.GetVoiceCloningCapabilitiesAsync(cancellationToken);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            return new() { Available = false };
        }
    }

    public static async Task<long> GetToolCountAsync(this GaiaProtocolClient client, CancellationToken cancellationToken = default) =>
        (await client.ListToolsAsync(cancellationToken)).TotalResults;

    /// <summary>Writes the original message recording to a caller-owned stream.</summary>
    public static async Task ExportEntryRecordingAsync(this GaiaProtocolClient client, string sessionId, string entryId,
        Stream destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var replay = await client.GetVoiceEntryReplayAsync(sessionId, entryId, cancellationToken);
        if (!replay.Value.TryGetProperty("scope", out var scope) || scope.GetString() != "message")
            throw new InvalidDataException("No original message recording is available.");
        var message = replay.AsMessage();
        if (message.SessionId != sessionId || message.EntryId != entryId || message.Status is not ("available" or "partial")
            || string.IsNullOrWhiteSpace(message.MediaId))
            throw new InvalidDataException("No original message recording is available.");

        // Use the authenticated GAIA audio route even when storage also supplies a URL.
        using var response = await client.DownloadMediaAudioAsync(message.MediaId, cancellationToken);
        const int maxLength = 14_400_044;
        if (response.Content.Headers.ContentLength > maxLength) throw new InvalidDataException("Message recording exceeds the download limit.");
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[16_384];
        var remaining = maxLength;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (read > remaining) throw new InvalidDataException("Message recording exceeds the download limit.");
            remaining -= read;
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
    }
}
