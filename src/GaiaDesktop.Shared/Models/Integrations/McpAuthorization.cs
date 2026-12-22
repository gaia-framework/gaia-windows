using Gaia.Sdk.Protocol.Models;
using System.Net;
using System.Text.RegularExpressions;

namespace GaiaDesktop.Shared.Models.Integrations;

/// <summary>One pending consent in this app instance. Callbacks received after cancellation are discarded.</summary>
public sealed class McpAuthorization
{
    private readonly string? _callback;

    public McpAuthorization(string protocol)
    {
        if (Regex.IsMatch(protocol, @"\A[a-z][a-z0-9-]*(?:\.[a-z0-9][a-z0-9-]*)+\z", RegexOptions.NonBacktracking))
            _callback = protocol + ":/oauth/mcp/callback";
    }

    private sealed record Attempt(string State, TaskCompletionSource<IntegrationsCompletePersonalMcpBody?> Result);
    private Attempt? _active;

    public async Task<IntegrationsCompletePersonalMcpBody?> AuthorizeAsync(string address, string state,
        Func<Uri, Task<bool>> launch, CancellationToken cancellationToken)
    {
        if (_callback == null || !Uri.TryCreate(address, UriKind.Absolute, out var url) || url.Scheme != "https"
            || url.Host.Length == 0 || url.UserInfo.Length != 0 || url.Fragment.Length != 0
            || !TryReadQuery(url, out var fields) || fields.GetValueOrDefault("redirect_uri") != _callback
            || fields.GetValueOrDefault("state") != state || !state.StartsWith("mcp-", StringComparison.Ordinal))
            throw new InvalidOperationException("This provider needs a Windows callback.");

        var attempt = new Attempt(state, new(TaskCreationOptions.RunContinuationsAsynchronously));
        if (Interlocked.CompareExchange(ref _active, attempt, null) != null)
            throw new InvalidOperationException("Another authorization is pending.");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await launch(url)) throw new InvalidOperationException("Could not open the provider.");
            return await attempt.Result.Task.WaitAsync(TimeSpan.FromMinutes(10), cancellationToken);
        }
        finally { Interlocked.CompareExchange(ref _active, null, attempt); }
    }

    public bool Receive(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.OriginalString.Split('?', 2)[0] != _callback || uri.Fragment.Length != 0)
            return false;
        var attempt = Volatile.Read(ref _active);
        if (attempt == null || !TryReadQuery(uri, out var fields) || fields.GetValueOrDefault("state") != attempt.State)
            return true;
        var code = fields.GetValueOrDefault("code");
        var issuer = fields.GetValueOrDefault("iss");
        var result = !fields.ContainsKey("error") && !string.IsNullOrWhiteSpace(code) && !string.IsNullOrWhiteSpace(issuer)
            ? new IntegrationsCompletePersonalMcpBody { Code = code, Issuer = issuer, State = attempt.State } : null;
        attempt.Result.TrySetResult(result);
        return true;
    }

    private static bool TryReadQuery(Uri uri, out Dictionary<string, string> values)
    {
        values = new(StringComparer.Ordinal);
        foreach (var field in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = field.Split('=', 2);
            if (pair.Length != 2 || !values.TryAdd(WebUtility.UrlDecode(pair[0]), WebUtility.UrlDecode(pair[1]))) return false;
        }
        return true;
    }
}
