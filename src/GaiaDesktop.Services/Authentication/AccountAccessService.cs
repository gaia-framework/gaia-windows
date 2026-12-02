using Gaia.Sdk.Auth;
using Gaia.Sdk.Core;
using Gaia.Sdk.Users;
using Gaia.Sdk.Contracts.Dto.Users;
using Gaia.Sdk.Contracts.Dto.Auth;
using GaiaDesktop.Shared.Services.Auth;
using Gaia.Sdk.Contracts.Services.Common;
using Microsoft.Extensions.Configuration;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace GaiaDesktop.Services.Authentication;

public sealed class AccountAccessService : IAccountAccessService, IDisposable
{
    private readonly IAccountAccessClient _accountAccessClient;
    private readonly IUsersClient _usersClient;
    private readonly DesktopServerSelection _servers;
    private readonly ILoggerService _logger;
    private readonly string? _launchScheme;
    private readonly Action<string> _launchBrowser;
    private readonly SemaphoreSlim _browserGate = new(1, 1);
    private bool _disposed;

    public AccountAccessService(IAccountAccessClient accountAccessClient, IUsersClient usersClient, ILoggerService logger, DesktopServerSelection servers, IConfiguration? configuration = null)
        : this(accountAccessClient, usersClient, logger, servers, configuration, url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }))
    {
    }

    internal AccountAccessService(IAccountAccessClient accountAccessClient, IUsersClient usersClient, ILoggerService logger,
        DesktopServerSelection servers, IConfiguration? configuration, Action<string> launchBrowser)
    {
        _launchBrowser = launchBrowser;
        _accountAccessClient = accountAccessClient;
        _usersClient = usersClient;
        _logger = logger;
        _servers = servers;
        _launchScheme = configuration?["Desktop:LaunchProtocol"];
    }

    public Task<IdentityLinkResult> LinkIdentityAsync(string provider, CancellationToken cancellationToken = default)
    {
        if (_servers.Current is null)
            return Task.FromResult(IdentityLinkResult.Failure("server_required", "Connect to a GAIA server before linking an account."));
        return RunBrowserLinkAsync(provider, cancellationToken);
    }

    public async Task EnrollPasskeyAsync(CancellationToken cancellationToken = default)
    {
        _ = await RunHostedPasskeyActionAsync("passkey_enrollment", cancellationToken);
    }

    public Task AddEmailSignInMethodAsync(string email, string password, CancellationToken cancellationToken = default) =>
        _usersClient.AddEmailSignInMethodAsync(email, password, cancellationToken);

    public Task UnlinkIdentityAsync(string identityId, CancellationToken cancellationToken = default) =>
        AccountStepUp.RunAsync(
            proof => proof is null
                ? _usersClient.UnlinkIdentityAsync(identityId, cancellationToken)
                : _usersClient.UnlinkIdentityAsync(identityId, proof, cancellationToken),
            () => RunHostedPasskeyActionAsync("identity_linking", cancellationToken), cancellationToken);

    public Task<AccountEmailChangeStatusDto> RequestAccountEmailChangeAsync(string newEmail, CancellationToken cancellationToken = default) =>
        AccountStepUp.RunAsync(
            proof => proof is null
                ? _usersClient.RequestAccountEmailChangeAsync(newEmail, cancellationToken)
                : _usersClient.RequestAccountEmailChangeAsync(newEmail, proof, cancellationToken),
            () => RunHostedPasskeyActionAsync("account_email_change", cancellationToken), cancellationToken);

    public Task RevokeAuthenticatorAsync(string authenticatorId, CancellationToken cancellationToken = default) =>
        _usersClient.RevokeAuthenticatorAsync(authenticatorId, cancellationToken);

    public Task<TotpStatusDto> GetTotpStatusAsync(CancellationToken cancellationToken = default) =>
        _accountAccessClient.GetTotpStatusAsync(cancellationToken);

    public Task<StartTotpEnrollmentDto> StartTotpEnrollmentAsync(CancellationToken cancellationToken = default) =>
        _accountAccessClient.StartTotpEnrollmentAsync(cancellationToken);

    public Task<CompleteTotpEnrollmentDto> CompleteTotpEnrollmentAsync(string challengeToken, string code, CancellationToken cancellationToken = default) =>
        _accountAccessClient.CompleteTotpEnrollmentAsync(challengeToken, code, cancellationToken);

    public Task DisableTotpAsync(CancellationToken cancellationToken = default) =>
        AccountStepUp.RunAsync(
            proof => proof is null
                ? _accountAccessClient.DisableTotpAsync(cancellationToken)
                : _accountAccessClient.DisableTotpAsync(proof, cancellationToken),
            () => RunHostedPasskeyActionAsync("totp_disable", cancellationToken), cancellationToken);

    public Task<RegenerateTotpRecoveryCodesDto> RegenerateTotpRecoveryCodesAsync(CancellationToken cancellationToken = default) =>
        AccountStepUp.RunAsync(
            proof => proof is null
                ? _accountAccessClient.RegenerateTotpRecoveryCodesAsync(cancellationToken)
                : _accountAccessClient.RegenerateTotpRecoveryCodesAsync(proof, cancellationToken),
            () => RunHostedPasskeyActionAsync("totp_recovery_codes_regeneration", cancellationToken), cancellationToken);

    private async Task<IdentityLinkResult> RunBrowserLinkAsync(string provider, CancellationToken cancellationToken)
    {
        await _browserGate.WaitAsync(cancellationToken);
        try
        {
            var port = ReserveLoopbackPort();
            var clientState = CreateClientState();
            var callbackUri = AccountReturn(port, clientState);
            using var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();

            IdentityLinkStartDto start;
            try
            {
                start = await _accountAccessClient.StartIdentityLinkAsync(provider, callbackUri, cancellationToken: cancellationToken);
            }
            catch (GaiaApiException exception) when (exception.Code == "assurance_required")
            {
                var hosted = await _accountAccessClient.StartHostedPasskeyAccountAccessAsync("identity_linking", callbackUri, cancellationToken);
                OpenBrowser(hosted.AuthorizationUrl, hosted: true);
                var verification = await AwaitCallbackAsync(listener, clientState, "passkeyStatus", cancellationToken);
                if (!verification.Succeeded)
                {
                    return verification;
                }
                start = await _accountAccessClient.StartIdentityLinkAsync(provider, callbackUri, hosted.ActionToken, cancellationToken);
            }
            if (!string.Equals(start.Provider, provider, StringComparison.OrdinalIgnoreCase) ||
                start.Flow is not ("provider_redirect" or "hosted_provider") ||
                (string.Equals(provider, "msentra", StringComparison.OrdinalIgnoreCase) && start.Flow != "hosted_provider") ||
                string.IsNullOrWhiteSpace(start.AuthorizationUrl))
                throw new InvalidOperationException($"{provider} returned an unsupported Account Access flow.");

            OpenBrowser(start.AuthorizationUrl, start.Flow == "hosted_provider");
            return await AwaitCallbackAsync(listener, clientState, "linkStatus", cancellationToken, provider);
        }
        catch (GaiaApiException exception)
        {
            return CreateIdentityLinkFailure(provider, exception.Code, exception.Message, exception.StatusCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Error(ex, $"{provider} Account Access linking failed.");
            throw;
        }
        finally
        {
            _browserGate.Release();
        }
    }

    private async Task<string> RunHostedPasskeyActionAsync(string action, CancellationToken cancellationToken)
    {
        await _browserGate.WaitAsync(cancellationToken);
        try
        {
            var port = ReserveLoopbackPort();
            var clientState = CreateClientState();
            var callbackUri = AccountReturn(port, clientState);
            using var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            var hosted = await _accountAccessClient.StartHostedPasskeyAccountAccessAsync(action, callbackUri, cancellationToken);
            OpenBrowser(hosted.AuthorizationUrl, hosted: true);
            var result = await AwaitCallbackAsync(listener, clientState, "passkeyStatus", cancellationToken, passkeyEnrollment: action == "passkey_enrollment");
            if (!result.Succeeded) throw new InvalidOperationException("Passkey verification did not complete.");
            return hosted.ActionToken;
        }
        finally
        {
            _browserGate.Release();
        }
    }

    private string AccountReturn(int port, string state)
    {
        if (_servers.Current is null) throw new InvalidOperationException("Connect to a GAIA server first.");
        return $"http://127.0.0.1:{port}/account-access/callback?client_state={state}&native_mode=self_hosted";
    }

    private void OpenBrowser(string address, bool hosted)
    {
        var server = _servers.Current ?? throw new InvalidOperationException("Connect to a GAIA server first.");
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
             uri.UserInfo.Length != 0 || (hosted && uri.GetLeftPart(UriPartial.Authority) != server.Profile.Website))
        {
            throw new InvalidDataException("GAIA returned an unexpected Account Access address.");
        }

        _launchBrowser(address);
    }

    private async Task<IdentityLinkResult> AwaitCallbackAsync(
        HttpListener listener,
        string clientState,
        string statusParameter,
        CancellationToken cancellationToken,
        string? provider = null,
        bool passkeyEnrollment = false)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var context = await listener.GetContextAsync().WaitAsync(timeout.Token);
        var requestUrl = context.Request.Url;
        var returnedProvider = context.Request.QueryString["linkProvider"];
        var validCallback = requestUrl is not null
            && requestUrl.Host == "127.0.0.1"
            && requestUrl.AbsolutePath == "/account-access/callback"
            && (provider is null || returnedProvider is null || string.Equals(provider, returnedProvider, StringComparison.OrdinalIgnoreCase))
            && CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(context.Request.QueryString["client_state"] ?? string.Empty),
                Encoding.ASCII.GetBytes(clientState));
        var status = context.Request.QueryString[statusParameter];
        var succeeded = validCallback && string.Equals(status, "success", StringComparison.OrdinalIgnoreCase);
        var passkey = statusParameter == "passkeyStatus";
        var title = (passkey, succeeded) switch
        {
            (false, true) => "Account linked",
            (false, false) => "Account linking failed",
            (true, false) => "Passkey request failed",
            (true, true) => passkeyEnrollment ? "Passkey added" : "Passkey verified",
        };
        var continuing = succeeded && passkey && !passkeyEnrollment;
        await WriteCallbackPageAsync(context.Response, succeeded, title, continuing, validCallback);
        if (!validCallback)
        {
            throw new InvalidOperationException("Account Access callback validation failed.");
        }

        if (succeeded)
        {
            return IdentityLinkResult.Success;
        }

        if (!string.Equals(status, "error", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Account Access callback did not contain a valid result.");
        }

        return CreateIdentityLinkFailure(
            provider,
            context.Request.QueryString["errorCode"],
            context.Request.QueryString["error"]);
    }

    private static bool IsExpectedIdentityLinkFailure(string? errorCode) =>
        errorCode is "identity_link_conflict" or "identity_already_linked" or "last_sign_in_method";

    private static IdentityLinkResult CreateIdentityLinkFailure(
        string? provider,
        string? errorCode,
        string? detail,
        HttpStatusCode? statusCode = null)
    {
        var providerLabel = provider?.ToLowerInvariant() switch
        {
            "msentra" => "Microsoft",
            "apple" => "Apple",
            "google" => "Google",
            "discord" => "Discord",
            "slack" => "Slack",
            "telegram" => "Telegram",
            _ => "This",
        };
        if (errorCode is "identity_link_conflict" or "identity_already_linked")
        {
            return IdentityLinkResult.Failure(
                "identity_link_conflict",
                $"This {providerLabel} account is already linked to another GAIA account. Sign in with that account or unlink it there before linking it here.");
        }

        if (providerLabel == "Microsoft" && statusCode == HttpStatusCode.Unauthorized)
        {
            return IdentityLinkResult.Failure(
                "msentra_authorization_rejected",
                "Microsoft could not authorize this account. Its organization may require administrator approval or may not be allowed by this GAIA deployment.");
        }

        var message = string.IsNullOrWhiteSpace(detail)
            ? $"{providerLabel} could not be linked. Return to Account Access and try again."
            : detail.Trim();
        return IdentityLinkResult.Failure(errorCode, message.Length <= 240 ? message : message[..240]);
    }

    private static int ReserveLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static string CreateClientState() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=')
        .Replace('+', '-')
        .Replace('/', '_');

    private async Task WriteCallbackPageAsync(HttpListenerResponse response, bool succeeded, string title, bool continuing, bool validCallback)
    {
        var message = continuing ? "Continue in the next sign-in window." : "Return to Account Access in the GAIA app.";
        var openApp = validCallback && !continuing ? DesktopLaunchLink.Render(_launchScheme) : string.Empty;
        var html = $$"""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>GAIA - {{title}}</title><style>:root{color-scheme:light dark;font-family:'Segoe UI',system-ui,sans-serif}body{min-height:100vh;margin:0;display:grid;place-items:center;background:Canvas;color:CanvasText}main{width:min(32rem,calc(100% - 3rem));text-align:center}a{display:inline-block;margin-top:.5rem;padding:.6rem 1.2rem;border:1px solid ButtonText;border-radius:.35rem;background:ButtonFace;color:ButtonText;text-decoration:none}a:focus-visible{outline:2px solid Highlight;outline-offset:3px}</style></head>
            <body><main><h1>{{title}}</h1><p>{{message}}</p>{{openApp}}</main><script>history.replaceState(null,document.title,'/account-access/callback');</script></body></html>
            """;
        var payload = Encoding.UTF8.GetBytes(html);
        response.StatusCode = succeeded ? 200 : 400;
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = payload.Length;
        response.Headers["Cache-Control"] = "no-store";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'";
        await response.OutputStream.WriteAsync(payload);
        response.Close();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _browserGate.Dispose();
        GC.SuppressFinalize(this);
    }
}
