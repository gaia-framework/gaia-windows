using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Media;

public enum MediaUploadStage { Hashing, Uploading, Finalizing }

public readonly record struct MediaUploadProgress(string FileName, MediaUploadStage Stage, long ProcessedBytes, long Size);

public sealed partial class MediaCreationClient
{
    private sealed record UploadSession(string UploadId, int[] MissingParts);

    private sealed record UploadManifest(string FileName, string MimeType, long Size, string[] PartHashes);

    /// <summary>
    /// Upload a seekable clip with bounded memory. A fresh manifest for the same file resumes
    /// from the server's confirmed parts, including after the application restarts.
    /// </summary>
    public async Task<MediaDto> UploadClipAsync(Stream source, string name, string mimeType, long maximumBytes,
        int partBytes, IProgress<MediaUploadProgress>? progress = null, CancellationToken cancellation = default)
    {
        if (!source.CanRead || !source.CanSeek || source.Length <= 0 || source.Length > maximumBytes)
            throw new ArgumentException("Choose a nonempty clip within the model's upload limit.", nameof(source));

        if (mimeType is not ("video/mp4" or "audio/wav" or "audio/mpeg" or "audio/mp4" or "audio/webm" or "audio/ogg"))
            throw new ArgumentException("Choose a supported audio file or MP4.", nameof(mimeType));

        var fileName = Path.GetFileName(name);
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("A filename is required.", nameof(name));

        // Treat sizes from a self-hosted catalog as untrusted allocation requests.
        var size = source.Length;
        if (partBytes is <= 0 or > 64 * 1024 * 1024 || (size - 1) / partBytes >= 65536)
            throw new InvalidDataException("The server provided an invalid upload part size.");

        cancellation.ThrowIfCancellationRequested();
        var buffer = new byte[Math.Min(size, partBytes)];
        var hashes = new string[(size - 1) / partBytes + 1];
        var manifest = new UploadManifest(fileName, mimeType, size, hashes);

        progress?.Report(new(fileName, MediaUploadStage.Hashing, 0, size));
        source.Position = 0;
        for (var index = 0; index < hashes.Length; index++)
        {
            var part = buffer.AsMemory(0, PartLength(index, partBytes, size));
            await source.ReadExactlyAsync(part, cancellation).ConfigureAwait(false);
            hashes[index] = Convert.ToHexStringLower(SHA256.HashData(part.Span));
            progress?.Report(new(fileName, MediaUploadStage.Hashing, source.Position, size));
        }

        // Retry only the resumable upload, never the subsequent run. After a lost response,
        // ask the server which parts are still missing before sending any more bytes.
        for (var attempt = 0; ; attempt++)
        {
            cancellation.ThrowIfCancellationRequested();

            try
            {
                return await TransferPartsAsync(source, manifest, buffer, partBytes, progress, cancellation).ConfigureAwait(false);
            }
            catch (Exception error) when (attempt < 2 && !cancellation.IsCancellationRequested && IsTemporaryUploadError(error))
            {
                await Task.Delay(TimeSpan.FromSeconds(1 << attempt), cancellation).ConfigureAwait(false);
            }
        }
    }

    private static bool IsTemporaryUploadError(Exception error) => error switch
    {
        GaiaApiException api => api.Retryable ?? api.StatusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout,
        HttpRequestException request => request.StatusCode == null,
        TaskCanceledException => true,
        _ => false,
    };

    private static int PartLength(int index, int partBytes, long size) =>
        (int)Math.Min(partBytes, size - (long)index * partBytes);

    private async Task<MediaDto> TransferPartsAsync(Stream source, UploadManifest manifest, byte[] buffer,
        int partBytes, IProgress<MediaUploadProgress>? progress, CancellationToken cancellation)
    {
        var session = await SendJsonAsync<UploadSession>(HttpMethod.Post, "/media/uploads", manifest, cancellation);
        if (string.IsNullOrWhiteSpace(session.UploadId)
            || session.UploadId.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch != '-' && ch != '_')
            || session.MissingParts == null
            || session.MissingParts.Any(index => index < 0 || index >= manifest.PartHashes.Length)
            || session.MissingParts.Distinct().Count() != session.MissingParts.Length)
            throw new InvalidDataException("The server returned an invalid upload session.");

        var path = $"/media/uploads/{session.UploadId}";
        var confirmed = manifest.Size - session.MissingParts.Sum(index => (long)PartLength(index, partBytes, manifest.Size));
        progress?.Report(new(manifest.FileName, MediaUploadStage.Uploading, confirmed, manifest.Size));

        foreach (var index in session.MissingParts)
        {
            cancellation.ThrowIfCancellationRequested();
            source.Position = (long)index * partBytes;
            var length = PartLength(index, partBytes, manifest.Size);
            await source.ReadExactlyAsync(buffer.AsMemory(0, length), cancellation).ConfigureAwait(false);

            if (manifest.PartHashes[index] != Convert.ToHexStringLower(SHA256.HashData(buffer.AsSpan(0, length))))
                throw new InvalidDataException("The file changed during upload. Select it again.");

            using var response = await SendAsync(token =>
            {
                var request = CreateJsonRequest(HttpMethod.Put, $"{path}/parts/{index}", null, token);
                request.Content = new ByteArrayContent(buffer, 0, length);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                return request;
            }, cancellation);

            confirmed += length;
            progress?.Report(new(manifest.FileName, MediaUploadStage.Uploading, confirmed, manifest.Size));
        }

        cancellation.ThrowIfCancellationRequested();
        progress?.Report(new(manifest.FileName, MediaUploadStage.Finalizing, confirmed, manifest.Size));
        var media = await SendJsonAsync<MediaDto>(HttpMethod.Post, $"{path}/complete", new { }, cancellation);
        var expectedType = manifest.MimeType == "video/mp4" ? "video" : "audio";
        if (string.IsNullOrWhiteSpace(media.Id) || media.Type != expectedType)
            throw new InvalidDataException("The server did not return a matching saved clip.");

        return media;
    }
}
