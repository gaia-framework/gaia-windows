using System.Net.Http.Json;
using System.Text.Json;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Code;

public sealed record CodeTree(string[] Files)
{
    public string? Next { get; init; }
}

public sealed record CodeFile(string Path, string Content, string Revision);

public sealed record CodeCommandResult(string Output, int ExitCode, CodeSession Session);

/// <summary>One memory-only GAIA Code pairing. Never supply an Assistant access token here.</summary>
public sealed partial class CodeConnection : IDisposable
{
    private sealed record Exchange(string Token, DateTimeOffset ExpiresAt, bool Renewable = false)
    {
        internal DateTimeOffset? DeviceRefreshAt { get; init; }
    }
    private sealed record Renewal(DateTimeOffset ExpiresAt, bool Renewable);

    private sealed class Identity(string endpoint, Exchange ticket) : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        private volatile Exchange access = ticket;

        public string ApiBaseUrl => endpoint;

        public Exchange Access => access;

        public void Update(Exchange next) => access = next;

        public string? GetAccessToken()
        {
            var current = access;
            return current.ExpiresAt > DateTimeOffset.UtcNow ? current.Token : null;
        }

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private readonly HttpClient http;
    private readonly Identity identity;

    private CodeConnection(HttpClient http, string endpoint, Exchange ticket)
    {
        this.http = http;
        identity = new Identity(endpoint, ticket);
        Sessions = new CodeSessionsClient(http, identity, identity, identity) { Paired = true };
        Speech = new CodeSpeechClient(Sessions);
    }

    public CodeSessionsClient Sessions { get; }

    public CodeSpeechClient Speech { get; }

    public DateTimeOffset ExpiresAt => identity.Access.ExpiresAt;

    public bool Renewable => identity.Access.Renewable;

    /// <summary>Extend the active pairing only when offered by the server. Does not replay any workspace action.</summary>
    public async Task RenewAsync(CancellationToken cancellationToken = default)
    {
        if (!Renewable || ExpiresAt <= DateTimeOffset.UtcNow)
            throw new InvalidOperationException("This pairing cannot be renewed.");

        var next = await Sessions.ReadWorkspaceAsync<Renewal>(HttpMethod.Post, "/code/renew", new { }, cancellationToken)
            .ConfigureAwait(false);
        if (next.ExpiresAt <= DateTimeOffset.UtcNow)
            throw new JsonException("Invalid pairing renewal.");

        identity.Update(identity.Access with { ExpiresAt = next.ExpiresAt, Renewable = next.Renewable });
    }

    public static async Task<CodeConnection> PairAsync(Uri endpoint, string code, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var http = CreateTransport(endpoint);
        try
        {
            var address = endpoint.AbsoluteUri.TrimEnd('/');
            using var response = await http.PostAsJsonAsync(address + "/code/exchange", new { code = code.Trim() }, cancellationToken);
            var ticket = await ReadTicketAsync(response, cancellationToken);
            return new CodeConnection(http, address, ticket);
        }
        catch
        {
            http.Dispose();
            throw;
        }
    }

    private static HttpClient CreateTransport(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!endpoint.IsAbsoluteUri || (endpoint.Scheme != Uri.UriSchemeHttps &&
                !(endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback)) ||
            endpoint.UserInfo.Length != 0 || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0 ||
            !endpoint.AbsolutePath.TrimEnd('/').EndsWith("/api/v1", StringComparison.Ordinal))
            throw new ArgumentException("Use the HTTPS API endpoint or a loopback server ending in /api/v1.", nameof(endpoint));

        return new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = !endpoint.IsLoopback
        });
    }

    private static async Task<Exchange> ReadTicketAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        response.EnsureSuccessStatusCode();
        var ticket = await response.Content.ReadFromJsonAsync<Exchange>(GaiaJson.Options, cancellationToken);
        if (ticket == null || string.IsNullOrWhiteSpace(ticket.Token) || ticket.ExpiresAt <= DateTimeOffset.UtcNow)
            throw new JsonException("Invalid or expired pairing.");

        return ticket;
    }

    public Task<CodeTree> TreeAsync(string id, CancellationToken cancellationToken = default)
        => ReadTreeAsync(Sessions, id, null, null, null, cancellationToken);

    public Task<CodeTree> TreePageAsync(string id, string? query = null, string? cursor = null, int limit = 250,
        CancellationToken cancellationToken = default)
        => ReadTreeAsync(Sessions, id, query, cursor, limit, cancellationToken);

    internal static async Task<CodeTree> ReadTreeAsync(CodeSessionsClient sessions, string id, string? query,
        string? cursor, int? limit, CancellationToken cancellationToken = default)
    {
        var route = CodeSessionsClient.Path(id) + "/tree";
        if (limit.HasValue)
        {
            if (limit is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(limit));
            if (query?.Length > 512) throw new ArgumentException("Search up to 512 characters.", nameof(query));
            route += "?limit=" + limit.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(query)) route += "&q=" + Uri.EscapeDataString(query);
            if (!string.IsNullOrEmpty(cursor)) route += "&cursor=" + Uri.EscapeDataString(cursor);
        }

        var tree = await sessions.ReadWorkspaceAsync<CodeTree>(HttpMethod.Get, route, null, cancellationToken)
            .ConfigureAwait(false);
        if (tree.Files == null || tree.Files.Any(file => !Relative(file)) ||
            tree.Next != null && (string.IsNullOrWhiteSpace(tree.Next) || tree.Next == cursor || tree.Files.Length > limit))
            throw new JsonException("Unexpected workspace listing.");

        return tree;
    }

    public async Task<CodeFile> ReadAsync(string id, string path, CancellationToken cancellationToken = default)
    {
        if (!Relative(path)) throw new ArgumentException("Expected a relative path.", nameof(path));
        var file = await Sessions.ReadWorkspaceAsync<CodeFile>(HttpMethod.Get,
            CodeSessionsClient.Path(id) + "/file?path=" + Uri.EscapeDataString(path), null, cancellationToken);
        if (file.Path != path || file.Content == null || string.IsNullOrWhiteSpace(file.Revision))
            throw new JsonException("Unexpected file response.");

        return file;
    }

    public Task<CodeSession> SaveAsync(string id, Guid requestId, long version, CodeFile original, string content,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        if (!Relative(original.Path) || string.IsNullOrWhiteSpace(original.Revision))
            throw new ArgumentException("Expected a versioned file.", nameof(original));

        return Sessions.ReadSessionAsync(HttpMethod.Post, CodeSessionsClient.Path(id) + "/file",
            new { requestId, version, original.Path, content, original.Revision }, id, cancellationToken);
    }

    public async Task<CodeCommandResult> RunAsync(string id, Guid requestId, long version, string command,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        var result = await Sessions.ReadWorkspaceAsync<CodeCommandResult>(HttpMethod.Post, CodeSessionsClient.Path(id) + "/terminal",
            new { requestId, version, command }, cancellationToken);
        if (result.Session == null || result.Session.Id != id || result.Session.Version < version || result.Output == null)
            throw new JsonException("Unexpected command result.");

        return result;
    }

    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await Sessions.RevokeAsync(cancellationToken);
        }
        finally
        {
            Dispose();
        }
    }

    public void Dispose()
    {
        lock (lifetime)
        {
            disposed = true;
            http.Dispose();
        }
    }

    internal static bool Relative(string path) => !string.IsNullOrWhiteSpace(path) && !path.Contains('\\') &&
        !path.Contains(':') && path.Split('/').All(part => part is not ("" or "." or ".."));
}
