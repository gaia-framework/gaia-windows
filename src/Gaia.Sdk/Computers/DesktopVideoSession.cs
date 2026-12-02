using System.Net.Http.Headers;
using System.Text.Json;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Computers;

public sealed class DesktopRoomGrant
{
    public required string Type { get; init; }
    public required string Url { get; init; }
    public required string Token { get; init; }
    public required string Room { get; init; }
    public required string Identity { get; init; }
    public required string PublisherIdentity { get; init; }
    public required string TrackName { get; init; }
    public required int FrameRate { get; init; }
    public required bool LocalCursor { get; init; }
}

/// <summary>HTTPS supplies Frames. LiveKit supplies a scoped Grant valid only while AuthorizationEnded is uncancelled.</summary>
public sealed class DesktopVideoSession : IDisposable
{
    private readonly CancellationTokenSource _lifetime;
    private readonly CancellationTokenRegistration _releaseResponse;
    private int _disposed;

    public Stream? Frames { get; private set; }
    public DesktopRoomGrant? Grant { get; private set; }
    public CancellationToken AuthorizationEnded { get; }

    private DesktopVideoSession(HttpResponseMessage response, CancellationToken caller)
    {
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(caller);
        AuthorizationEnded = _lifetime.Token;
        _releaseResponse = AuthorizationEnded.Register(response.Dispose);
    }

    internal static async Task<DesktopVideoSession> OpenAsync(HttpResponseMessage response, int fps, bool localCursor,
        bool allowLiveKit, CancellationToken caller)
    {
        var session = new DesktopVideoSession(response, caller);
        try
        {
            caller.ThrowIfCancellationRequested();
            var media = response.Content.Headers.ContentType;
            var stream = await response.Content.ReadAsStreamAsync(caller);
            if (allowLiveKit && string.Equals(media?.MediaType, "application/vnd.gaia.livekit+ndjson", StringComparison.OrdinalIgnoreCase))
            {
                session._lifetime.CancelAfter(TimeSpan.FromSeconds(12));
                var reader = new ControlRecords(stream);
                using var first = await reader.NextAsync(session.AuthorizationEnded);
                var grant = first.RootElement.Deserialize<DesktopRoomGrant>(GaiaJson.Options);
                if (grant is null || !IsValid(grant, fps, localCursor)) throw new InvalidDataException("Invalid desktop viewing grant.");
                session.Grant = grant;
                session._lifetime.CancelAfter(TimeSpan.FromMilliseconds(4500));
                _ = session.MonitorAsync(reader);
            }
            else
            {
                if (media is null || !string.Equals(media.MediaType, "application/vnd.gaia.vp8", StringComparison.OrdinalIgnoreCase)
                    || (Parameter(media, "fps") ?? "12") != fps.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    || Parameter(media, "cursor") != (localCursor ? "local" : null))
                    throw new InvalidDataException("Unexpected desktop video format, frame rate or cursor.");
                session.Frames = stream;
            }
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private static string? Parameter(MediaTypeHeaderValue media, string name)
    {
        var matches = media.Parameters.Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        return matches.Length switch
        {
            0 => null,
            1 => matches[0].Value?.Trim('"').ToLowerInvariant() ?? "",
            _ => throw new InvalidDataException("Ambiguous desktop media parameter."),
        };
    }

    private static bool IsValid(DesktopRoomGrant grant, int fps, bool localCursor)
        => grant.Type == "session" && grant.TrackName == "desktop" && grant.FrameRate == fps && grant.LocalCursor == localCursor
            && !string.IsNullOrWhiteSpace(grant.Token) && !string.IsNullOrWhiteSpace(grant.Room)
            && !string.IsNullOrWhiteSpace(grant.Identity) && !string.IsNullOrWhiteSpace(grant.PublisherIdentity)
            && grant.Identity != grant.PublisherIdentity && Uri.TryCreate(grant.Url, UriKind.Absolute, out var address)
            && address.Host.Length > 0 && address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0
            && (address.Scheme == "wss" || (address.Scheme == "ws" && address.Host is "localhost" or "127.0.0.1" or "[::1]"));

    private async Task MonitorAsync(ControlRecords reader)
    {
        try
        {
            while (!AuthorizationEnded.IsCancellationRequested)
            {
                using var record = await reader.NextAsync(AuthorizationEnded);
                if (record.RootElement.GetProperty("type").GetString() != "heartbeat") break;
                _lifetime.CancelAfter(TimeSpan.FromMilliseconds(4500));
            }
        }
        catch (Exception)
        {
            // An interrupted or invalid lease stream ends viewing authority.
        }
        finally
        {
            Dispose();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _lifetime.Cancel();
        _releaseResponse.Dispose();
        _lifetime.Dispose();
    }

    private sealed class ControlRecords(Stream stream)
    {
        private readonly byte[] _buffer = new byte[4096];
        private int _offset;
        private int _length;

        public async Task<JsonDocument> NextAsync(CancellationToken token)
        {
            using var record = new MemoryStream();
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (_offset == _length)
                {
                    _length = await stream.ReadAsync(_buffer, token);
                    _offset = 0;
                    if (_length == 0) throw new EndOfStreamException("Desktop lease ended.");
                }

                var newline = Array.IndexOf(_buffer, (byte)'\n', _offset, _length - _offset);
                var count = (newline < 0 ? _length : newline) - _offset;
                if (record.Length + count > 16 * 1024) throw new InvalidDataException("Desktop lease record exceeded its size limit.");
                record.Write(_buffer, _offset, count);
                _offset += count;
                if (newline < 0) continue;

                _offset++;
                return JsonDocument.Parse(record.ToArray());
            }
        }
    }
}
