using Gaia.Sdk.Auth;
using Gaia.Sdk.Core;
using Gaia.Sdk.Users;
using System.Net;
using System.Text.Json;

namespace Gaia.Sdk.Tests;

public sealed class AccountAccessClientTests
{
    [Fact]
    public async Task StartIdentityLinkAsyncSendsTheExactClientBoundReturnUri()
    {
        HttpRequestMessage? captured = null;
        string? body = null;
        var client = CreateClient(new DelegateHandler(async request =>
        {
            captured = request;
            body = await request.Content!.ReadAsStringAsync();
            return Json("{\"flow\":\"hosted_provider\",\"provider\":\"google\",\"authorizationUrl\":\"https://gaia.test/account-access/google/link\",\"expiresAt\":\"2099-01-01T00:00:00Z\"}");
        }));
        var callback = $"http://127.0.0.1:54321/account-access/callback?client_state={new string('a', 43)}";

        var result = await client.StartIdentityLinkAsync("google", callback);

        Assert.Equal(HttpMethod.Post, captured?.Method);
        Assert.Equal("https://gaia.test/auth/link-tokens", captured?.RequestUri?.ToString());
        Assert.Contains("\"provider\":\"google\"", body, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(body!);
        Assert.Equal(callback, document.RootElement.GetProperty("redirectUri").GetString());
        Assert.Equal("hosted_provider", result.Flow);
        Assert.Equal("google", result.Provider);
    }

    [Fact]
    public async Task CompleteMicrosoftLinkAsyncUsesTheProviderCredentialOnlyForVerification()
    {
        HttpRequestMessage? captured = null;
        string? body = null;
        var client = CreateClient(new DelegateHandler(async request =>
        {
            captured = request;
            body = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        await client.CompleteMicrosoftLinkAsync("one-time-link-token", "microsoft-access-token");

        Assert.Equal("Bearer", captured?.Headers.Authorization?.Scheme);
        Assert.Equal("microsoft-access-token", captured?.Headers.Authorization?.Parameter);
        Assert.Contains("\"linkToken\":\"one-time-link-token\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompleteMicrosoftLinkAsyncPreservesTypedIdentityConflict()
    {
        var client = CreateClient(new DelegateHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict)
        {
            Content = new StringContent("{\"error\":\"This Microsoft account is linked to another GAIA account.\",\"code\":\"identity_link_conflict\"}"),
        })));

        var failure = await Assert.ThrowsAsync<GaiaApiException>(() =>
            client.CompleteMicrosoftLinkAsync("one-time-link-token", "microsoft-access-token"));

        Assert.Equal(HttpStatusCode.Conflict, failure.StatusCode);
        Assert.Equal("identity_link_conflict", failure.Code);
        Assert.Equal("This Microsoft account is linked to another GAIA account.", failure.Message);
    }

    [Fact]
    public async Task StartIdentityLinkAsyncOmitsAbsentRedirectAndSendsScopedPasskeyVerification()
    {
        string? body = null;
        var client = CreateClient(new DelegateHandler(async request =>
        {
            body = await request.Content!.ReadAsStringAsync();
            return Json("{\"flow\":\"native_credential\",\"provider\":\"msentra\",\"linkToken\":\"link-token\",\"expiresAt\":\"2099-01-01T00:00:00Z\"}");
        }));

        var result = await client.StartIdentityLinkAsync("msentra", string.Empty, "passkey-verification");

        using var document = JsonDocument.Parse(body!);
        Assert.Equal("msentra", document.RootElement.GetProperty("provider").GetString());
        Assert.False(document.RootElement.TryGetProperty("redirectUri", out _));
        Assert.Equal("passkey-verification", document.RootElement.GetProperty("passkeyVerificationToken").GetString());
        Assert.Equal("native_credential", result.Flow);
    }

    [Fact]
    public async Task StartIdentityLinkAsyncOmitsAllAbsentOptionalProperties()
    {
        string? body = null;
        var client = CreateClient(new DelegateHandler(async request =>
        {
            body = await request.Content!.ReadAsStringAsync();
            return Json("{\"flow\":\"native_credential\",\"provider\":\"msentra\",\"linkToken\":\"link-token\",\"expiresAt\":\"2099-01-01T00:00:00Z\"}");
        }));

        _ = await client.StartIdentityLinkAsync("msentra", string.Empty);

        using var document = JsonDocument.Parse(body!);
        Assert.Equal("msentra", document.RootElement.GetProperty("provider").GetString());
        Assert.False(document.RootElement.TryGetProperty("redirectUri", out _));
        Assert.False(document.RootElement.TryGetProperty("passkeyVerificationToken", out _));
    }

    [Fact]
    public async Task StartHostedPasskeyAccountAccessAsyncBindsTheActionToTheLoopbackReturn()
    {
        string? body = null;
        var client = CreateClient(new DelegateHandler(async request =>
        {
            body = await request.Content!.ReadAsStringAsync();
            return Json("{\"action\":\"passkey_enrollment\",\"actionToken\":\"action-token\",\"authorizationUrl\":\"https://gaia.test/account-access/passkeys?action_token=action-token\",\"expiresAt\":\"2099-01-01T00:00:00Z\"}");
        }));
        var callback = $"http://127.0.0.1:54321/account-access/callback?client_state={new string('a', 43)}";

        var result = await client.StartHostedPasskeyAccountAccessAsync("passkey_enrollment", callback);

        using var document = JsonDocument.Parse(body!);
        Assert.Equal("passkey_enrollment", document.RootElement.GetProperty("action").GetString());
        Assert.Equal(callback, document.RootElement.GetProperty("redirectUri").GetString());
        Assert.Equal("action-token", result.ActionToken);
    }

    [Fact]
    public async Task AddEmailSignInMethodAsyncSendsCredentialsOnlyToTheGaiaIdentityEndpoint()
    {
        HttpRequestMessage? captured = null;
        string? body = null;
        var users = new UsersClient(
            new HttpClient(new DelegateHandler(async request =>
            {
                captured = request;
                body = await request.Content!.ReadAsStringAsync();
                return new HttpResponseMessage(HttpStatusCode.OK);
            })),
            new Endpoint(),
            new Token(),
            new Refresh());

        await users.AddEmailSignInMethodAsync("owner@example.com", "local-password");

        Assert.Equal(HttpMethod.Post, captured?.Method);
        Assert.Equal("https://gaia.test/users/me/email-sign-in-method", captured?.RequestUri?.ToString());
        using var document = JsonDocument.Parse(body!);
        Assert.Equal("owner@example.com", document.RootElement.GetProperty("email").GetString());
        Assert.Equal("local-password", document.RootElement.GetProperty("password").GetString());
    }

    [Fact]
    public async Task AccountDeletesOmitRequestContent()
    {
        var paths = new List<string>();
        var handler = new DelegateHandler(request =>
        {
            Assert.Equal(HttpMethod.Delete, request.Method);
            Assert.Null(request.Content);
            paths.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        });
        var users = new UsersClient(new HttpClient(handler), new Endpoint(), new Token(), new Refresh());

        await users.UnlinkIdentityAsync("identity");
        await CreateClient(handler).DisableTotpAsync();

        Assert.Collection(paths,
            path => Assert.Equal("/users/me/identities/identity", path),
            path => Assert.Equal("/auth/totp", path));
    }

    [Fact]
    public async Task AccountAssuranceUsesTheOperationSpecificHeaderOrBody()
    {
        var handler = new DelegateHandler(async request =>
        {
            if (request.Method == HttpMethod.Delete)
            {
                Assert.Equal("proof", Assert.Single(request.Headers.GetValues("x-passkey-verification-token")));
                Assert.Null(request.Content);
            }
            else
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                if (request.RequestUri!.AbsolutePath.EndsWith("/actions", StringComparison.Ordinal))
                    Assert.Equal("Laptop", body.RootElement.GetProperty("nickname").GetString());
                else
                    Assert.Equal("proof", body.RootElement.GetProperty("passkeyVerificationToken").GetString());
            }
            return Json("{}");
        });
        var client = CreateClient(handler);
        var users = new UsersClient(new HttpClient(handler), new Endpoint(), new Token(), new Refresh());

        await client.StartHostedPasskeyAccountAccessAsync("passkey_enrollment", "https://gaia.test/return", "Laptop", CancellationToken.None);
        await users.UnlinkIdentityAsync("identity", "proof", CancellationToken.None);
        await users.RequestAccountEmailChangeAsync("new@example.test", "proof", CancellationToken.None);
        await client.DisableTotpAsync("proof", CancellationToken.None);
        await client.RegenerateTotpRecoveryCodesAsync("proof", CancellationToken.None);
    }

    private static AccountAccessClient CreateClient(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new Endpoint(), new Token(), new Refresh());

    private static HttpResponseMessage Json(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(content),
    };

    private sealed class Endpoint : IGaiaEndpointProvider
    {
        public string ApiBaseUrl => "https://gaia.test";
    }

    private sealed class Token : IGaiaTokenProvider
    {
        public string? GetAccessToken() => "gaia-access-token";
    }

    private sealed class Refresh : IGaiaAuthRefreshHandler
    {
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>("refreshed-token");
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            callback(request);
    }
}
