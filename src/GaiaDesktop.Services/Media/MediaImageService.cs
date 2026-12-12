using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.Services.Events;
using System.Net;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("GaiaDesktop.Tests")]

namespace GaiaDesktop.Services.Media;

/// <summary>Authenticated ID resolution, then an isolated credential-free, bounded delivery read.</summary>
public sealed class MediaImageService : IMediaImageService, IDisposable
{
    public const int MaximumBytes = 32 * 1024 * 1024;
    private readonly IMediaService _media;
    private readonly HttpClient _delivery;
    private readonly Gaia.Sdk.Media.MediaCreationClient? _creation;
    private readonly Dictionary<string, ReadLease> _pending = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly IEventAggregator _events;

    private sealed class ReadLease
    {
        public CancellationTokenSource Cancellation { get; } = new(TimeSpan.FromSeconds(45));
        public Task<OriginalImage> Task { get; set; } = null!;
        public int Readers { get; set; }
    }

    public MediaImageService(IMediaService media, IEventAggregator events)
        : this(media, events, new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }) { }

    public MediaImageService(IMediaService media, IEventAggregator events, Gaia.Sdk.Media.MediaCreationClient creation)
        : this(media, events)
    {
        _creation = creation;
    }

    internal MediaImageService(IMediaService media, IEventAggregator events, HttpMessageHandler deliveryHandler)
    {
        _media = media;
        _delivery = new HttpClient(deliveryHandler) { Timeout = Timeout.InfiniteTimeSpan };
        _events = events;
        _events.LogoutRequested += OnLogout;
    }

    public Task<OriginalImage> ReadAsync(string mediaId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaId);
        return ReadSharedAsync("id:" + mediaId, token => LoadAsync(mediaId, token), cancellationToken);
    }

    public Task<OriginalImage> ReadLegacyAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        ValidateDeliveryUri(uri);
        // Legacy URLs have no canonical ID and cannot be renewed or selected for editing.
        return ReadSharedAsync("url:" + uri.AbsoluteUri,
            async token => await DownloadAsync(uri, null, "gaia-image", token).ConfigureAwait(false)
                ?? throw new InvalidDataException("This image is no longer available."), cancellationToken);
    }

    private async Task<OriginalImage> ReadSharedAsync(string identity, Func<CancellationToken, Task<OriginalImage>> load, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReadLease lease;
        lock (_gate)
        {
            if (!_pending.TryGetValue(identity, out lease!))
            {
                if (_pending.Count >= 8) throw new InvalidOperationException("Too many images are loading. Try again shortly.");
                lease = new ReadLease();
                _pending.Add(identity, lease);
                lease.Task = load(lease.Cancellation.Token);
            }
            lease.Readers++;
        }
        try
        {
            var result = await lease.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            lease.Cancellation.Token.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            lock (_gate)
            {
                if (--lease.Readers == 0)
                {
                    if (_pending.GetValueOrDefault(identity) == lease) _pending.Remove(identity);
                    lease.Cancellation.Cancel();
                    // Dispose after the final upstream operation has observed cancellation.
                    _ = lease.Task.ContinueWith(_ => lease.Cancellation.Dispose(), TaskScheduler.Default);
                }
            }
        }
    }

    private async Task<OriginalImage> LoadAsync(string mediaId, CancellationToken token)
    {
        if (_creation != null)
        {
            try
            {
                using var response = await _creation.DownloadImageAsync(mediaId, token).ConfigureAwait(false);
                var disposition = response.Content.Headers.ContentDisposition;
                var name = (disposition?.FileNameStar ?? disposition?.FileName)?.Trim('"') ?? "gaia-image";
                return await ReadOriginalAsync(response.Content, response.Content.Headers.ContentType?.MediaType, name, token).ConfigureAwait(false);
            }
            catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound)
            {
                // Older servers expose only the signed delivery URL.
            }
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var media = await _media.GetAsync(mediaId, token).ConfigureAwait(false);
            if (media.Id != mediaId || !media.IsImage || media.FileSize < 0 || media.FileSize > MaximumBytes)
                throw new InvalidDataException("This image is unavailable or exceeds the preview limit.");
            if (!Uri.TryCreate(media.SignedUrl, UriKind.Absolute, out var uri))
                throw new InvalidDataException("This image has no supported delivery address.");
            ValidateDeliveryUri(uri);
            var result = await DownloadAsync(uri, media.MimeType, media.FileName, token).ConfigureAwait(false);
            if (result != null) return result;
        }
        throw new InvalidDataException("This image is no longer available.");
    }

    private static void ValidateDeliveryUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || !string.IsNullOrEmpty(uri.UserInfo)
            || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
            throw new InvalidDataException("This image has no supported delivery address.");
    }

    private async Task<OriginalImage?> DownloadAsync(Uri uri, string? mimeType, string fileName, CancellationToken token)
    {
            using var response = await _delivery.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) return null;
            if (!response.IsSuccessStatusCode) throw new InvalidDataException("This image is no longer available.");
            return await ReadOriginalAsync(response.Content, mimeType, fileName, token).ConfigureAwait(false);
    }

    private static async Task<OriginalImage> ReadOriginalAsync(HttpContent content, string? mimeType, string fileName, CancellationToken token)
    {
            if (content.Headers.ContentLength > MaximumBytes) throw new InvalidDataException("Image exceeds the download limit.");
            using var output = new MemoryStream();
            await using var input = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
            var buffer = new byte[64 * 1024];
            int count;
            while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                if (output.Length + count > MaximumBytes) throw new InvalidDataException("Image exceeds the download limit.");
                output.Write(buffer, 0, count);
            }
            var bytes = output.ToArray();
            var format = DetectFormat(bytes);
            if (format == null || (mimeType != null && !string.Equals(mimeType, format.Value.Mime, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Image bytes do not match their declared format.");
            var name = Path.GetFileNameWithoutExtension(fileName);
            if (string.IsNullOrWhiteSpace(name)) name = "gaia-image";
            name = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
            return new OriginalImage(bytes, format.Value.Mime, name + format.Value.Extension);
    }

    public static (string Mime, string Extension)? DetectFormat(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 8 && bytes[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ("image/png", ".png");
        if (bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255) return ("image/jpeg", ".jpg");
        if (bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8)) return ("image/webp", ".webp");
        return null;
    }

    private void OnLogout(object? sender, GaiaDesktop.Shared.Events.LogoutRequestedEvent args)
    {
        lock (_gate)
        {
            foreach (var lease in _pending.Values) lease.Cancellation.Cancel();
            _pending.Clear();
        }
    }

    public void Dispose()
    {
        _events.LogoutRequested -= OnLogout;
        lock (_gate) foreach (var lease in _pending.Values) lease.Cancellation.Cancel();
        _delivery.Dispose();
    }
}
