using Gaia.Sdk.Auth;
using Gaia.Sdk.Contracts.Dto.Auth;
using Microsoft.Extensions.Configuration;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace GaiaDesktop.Services.Authentication;

public sealed class OAuthDesktopLoginService : IDisposable
{
    private readonly IAuthClient _authClient;
    private readonly Action<string> _launchBrowser;
    private readonly string? _launchScheme;
    private readonly DesktopServerSelection _selection;
    private readonly SemaphoreSlim _signInGate = new(1, 1);
    private readonly System.Threading.Lock _activeSignInSync = new();
    private CancellationTokenSource? _activeSignInCancellation;
    private bool _disposed;

    public OAuthDesktopLoginService(IAuthClient authClient, DesktopServerSelection selection, IConfiguration? configuration = null)
        : this(authClient, configuration, selection, url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }))
    {
    }

    internal OAuthDesktopLoginService(IAuthClient authClient, IConfiguration? configuration, DesktopServerSelection selection,
        Action<string> launchBrowser)
    {
        _launchBrowser = launchBrowser;
        _authClient = authClient;
        _selection = selection;
        _launchScheme = configuration?["Desktop:LaunchProtocol"];
    }

    internal async Task<OAuthAuthorizationServerMetadata> GetSignInMetadataAsync(CancellationToken token)
    {
        await _selection.RevalidateAsync(token);
        return await _authClient.GetAuthorizationServerMetadataAsync(token);
    }

    public async Task<AuthResponseDto?> SignInAsync(
        InteractiveLoginMethod? loginMethod = null,
        CancellationToken cancellationToken = default)
    {
        using var attemptCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ReplaceActiveSignIn(attemptCancellation);

        var gateAcquired = false;
        try
        {
            await _signInGate.WaitAsync(attemptCancellation.Token);
            gateAcquired = true;

            var metadata = await GetSignInMetadataAsync(attemptCancellation.Token);
            var port = ReserveLoopbackPort();
            var redirectUri = $"http://127.0.0.1:{port}/callback";
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();

            try
            {
                var verifier = Base64Url(RandomNumberGenerator.GetBytes(64));
                var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
                var state = Base64Url(RandomNumberGenerator.GetBytes(32));
                var authorizeUrl = BuildAuthorizeUrl(metadata.AuthorizationEndpoint, redirectUri, challenge, state, loginMethod);

                authorizeUrl += "&native_mode=self_hosted";

                _launchBrowser(authorizeUrl);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(attemptCancellation.Token);
                timeout.CancelAfter(TimeSpan.FromMinutes(5));
                HttpListenerContext context;
                try
                {
                    context = await listener.GetContextAsync().WaitAsync(timeout.Token);
                }
                catch (OperationCanceledException) when (!attemptCancellation.IsCancellationRequested && timeout.IsCancellationRequested)
                {
                    throw new TimeoutException("The browser sign-in window expired.");
                }

                var code = context.Request.QueryString["code"];
                var returnedState = context.Request.QueryString["state"];
                var query = context.Request.QueryString;
                var valid = context.Request.HttpMethod == "GET" && context.Request.Url?.GetLeftPart(UriPartial.Path) == redirectUri
                    && query.GetValues("state")?.Length == 1 && query.GetValues("code")?.Length == 1 && query["error"] is null
                    && query.GetValues("iss")?.Length == 1 && query["iss"] == metadata.Issuer
                    && !string.IsNullOrWhiteSpace(code) && CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(returnedState ?? string.Empty));
                if (!valid)
                {
                    await WriteCallbackPageAsync(context.Response, false);
                    throw new InvalidOperationException("OAuth callback validation failed.");
                }

                try
                {
                    var response = await _authClient.ExchangeAuthorizationCodeAsync(code!, redirectUri, verifier, timeout.Token);
                    await WriteCallbackPageAsync(context.Response, true, _launchScheme);
                    return response;
                }
                catch
                {
                    await TryWriteFailurePageAsync(context.Response);
                    throw;
                }
            }
            finally
            {
                listener.Stop();
                listener.Close();
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            ClearActiveSignIn(attemptCancellation);
            if (gateAcquired)
            {
                _signInGate.Release();
            }
        }
    }

    public void CancelSignIn()
    {
        lock (_activeSignInSync)
        {
            _activeSignInCancellation?.Cancel();
        }
    }

    private void ReplaceActiveSignIn(CancellationTokenSource attemptCancellation)
    {
        lock (_activeSignInSync)
        {
            _activeSignInCancellation?.Cancel();
            _activeSignInCancellation = attemptCancellation;
        }
    }

    private void ClearActiveSignIn(CancellationTokenSource attemptCancellation)
    {
        lock (_activeSignInSync)
        {
            if (ReferenceEquals(_activeSignInCancellation, attemptCancellation))
            {
                _activeSignInCancellation = null;
            }
        }
    }

    private static string BuildAuthorizeUrl(
        string authorizationEndpoint,
        string redirectUri,
        string challenge,
        string state,
        InteractiveLoginMethod? loginMethod)
    {
        var separator = authorizationEndpoint.Contains('?') ? '&' : '?';
        var authorizeUrl = $"{authorizationEndpoint}{separator}" +
            $"client_id=gaia-winui&response_type=code&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
            $"&code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256" +
            $"&scope={Uri.EscapeDataString("openid profile offline_access")}&state={Uri.EscapeDataString(state)}" +
            "&prompt=login";
        return loginMethod is null
            ? authorizeUrl
            : $"{authorizeUrl}&login_method={GetLoginMethodValue(loginMethod.Value)}";
    }

    private static string GetLoginMethodValue(InteractiveLoginMethod loginMethod) => loginMethod switch
    {
        InteractiveLoginMethod.Email => "email",
        InteractiveLoginMethod.Microsoft => "msentra",
        InteractiveLoginMethod.Apple => "apple",
        _ => throw new ArgumentOutOfRangeException(nameof(loginMethod), loginMethod, null)
    };

    private static int ReserveLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task TryWriteFailurePageAsync(HttpListenerResponse response)
    {
        try
        {
            await WriteCallbackPageAsync(response, false);
        }
        catch
        {
            response.Abort();
        }
    }

    internal static string RenderCallbackPage(bool succeeded, string? launchScheme)
    {
        const string pageStyle = """
            :root { color-scheme: light dark; font-family: "Segoe UI", system-ui, sans-serif; }
            * { box-sizing: border-box; }
            body { min-height: 100vh; margin: 0; display: grid; place-items: center; background: #f5f7fa; color: #172033; }
            main { width: min(32rem, calc(100% - 3rem)); text-align: center; }
            .mark { width: 3rem; height: 3rem; margin: 0 auto 1.25rem; display: grid; place-items: center; border-radius: 50%; background: #1976d2; color: #fff; font-size: 1.5rem; font-weight: 700; }
            h1 { margin: 0 0 .75rem; font-size: 1.5rem; letter-spacing: 0; }
            p { margin: 0 0 1.5rem; color: #4b5568; line-height: 1.55; }
            a { display: inline-block; padding: .6rem 1.2rem; border: 1px solid ButtonText; border-radius: .35rem; background: ButtonFace; color: ButtonText; text-decoration: none; }
            a:focus-visible { outline: 2px solid Highlight; outline-offset: 3px; }
            @media (prefers-color-scheme: dark) {
              body { background: #151719; color: #f3f5f7; }
              p { color: #b8c0cc; }
            }
            """;
        var title = succeeded ? "Authorization complete" : "Authorization failed";
        var message = succeeded
            ? "You are signed in. Return to GAIA to continue. You can close this tab."
            : "Return to GAIA and try signing in again.";
        var mark = succeeded ? "&#10003;" : "!";
        const string script = "history.replaceState(null,document.title,'/callback');";
        return $"""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width,initial-scale=1">
              <title>GAIA - {title}</title>
              <style>{pageStyle}</style>
            </head>
            <body>
              <main>
                <div class="mark" aria-hidden="true">{mark}</div>
                <h1>{title}</h1>
                <p>{message}</p>
                { (succeeded ? DesktopLaunchLink.Render(launchScheme) : string.Empty) }
              </main>
              <script>{script}</script>
            </body>
            </html>
            """;
    }

    private static async Task WriteCallbackPageAsync(HttpListenerResponse response, bool succeeded, string? launchScheme = null)
    {
        var html = RenderCallbackPage(succeeded, launchScheme);
        var payload = Encoding.UTF8.GetBytes(html);
        response.StatusCode = succeeded ? 200 : 400;
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = payload.Length;
        response.Headers["Cache-Control"] = "no-store";
        response.Headers["Pragma"] = "no-cache";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; base-uri 'none'; form-action 'none'";
        await response.OutputStream.WriteAsync(payload);
        response.Close();
    }

    private static string Base64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelSignIn();
        _signInGate.Wait();
        _signInGate.Release();
        _signInGate.Dispose();
        GC.SuppressFinalize(this);
    }
}
