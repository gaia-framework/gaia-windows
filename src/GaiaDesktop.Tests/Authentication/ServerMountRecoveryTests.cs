using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Auth;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Services.Authentication;
using GaiaDesktop.Services.Common;
using GaiaDesktop.Services.WinUI.Settings;
using Microsoft.Extensions.Configuration;

namespace GaiaDesktop.Tests;

public sealed class ServerMountRecoveryTests : IDisposable
{
    private const string Website = "https://web.example.test";
    private const string Issuer = "https://accounts.example.test";
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly DesktopServerSelection.SelectedServer saved =
        new(new(Website, Issuer, Issuer + "/api/v1"), Guid.NewGuid());
    private readonly AuthorizationStateTests.Storage storage = new();
    private readonly DesktopServerSelection selection;
    private readonly AuthClient auth;
    private readonly HttpClient client;
    private readonly List<string> tokenPaths = [];
    private ServerProfile advertised = new(Website, Issuer, Issuer + "/v1");
    private ServerProfile? issuerProfile;
    private HttpStatusCode status = HttpStatusCode.NotFound;
    private HttpStatusCode retryStatus = HttpStatusCode.OK;
    private int discoveries;
    private string PathToProfile => Path.Combine(directory.FullName, "server.json");

    public ServerMountRecoveryTests()
    {
        File.WriteAllText(PathToProfile, JsonSerializer.Serialize(saved));
        selection = new(PathToProfile, (profile, _) =>
        {
            Assert.Equal(saved.Profile.Issuer, profile.Issuer);
            if (profile != (issuerProfile ?? advertised))
                throw new InvalidDataException("Issuer disagrees");
            return Task.CompletedTask;
        }, (address, _) =>
        {
            Assert.Equal(Website, address);
            discoveries++;
            return Task.FromResult(advertised);
        });
        client = new(new TestHttpHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            tokenPaths.Add(path);
            var code = path switch
            {
                "/api/v1/oauth/token" => status,
                "/v1/oauth/token" => retryStatus,
                _ => throw new InvalidOperationException($"Unexpected token path {path}")
            };
            if (code != HttpStatusCode.OK) return new(code);
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new
            {
                access_token = "renewed", refresh_token = "rotated", expires_in = 300
            }) };
        }));
        auth = new(client, new GaiaSdkEndpointProvider(new AppSettingsService(new ConfigurationBuilder().Build(), selection), selection));
    }

    private async Task<string?> Restore()
    {
        var logger = DispatchProxy.Create<ILoggerService, ChatImageDraftSettingsTests.InterfaceStub>();
        using var handler = new GaiaSdkAuthRefreshHandler(auth, new(storage), logger, selection);
        return await handler.RefreshTokenAsync();
    }

    [Fact]
    public async Task BrowserSignInUsesVerifiedMountAndPreservesCredentialStore()
    {
        using var login = new OAuthDesktopLoginService(auth, selection: selection);
        var metadata = await login.GetSignInMetadataAsync(default);
        Assert.Equal(Issuer + "/v1/oauth/authorize", metadata.AuthorizationEndpoint);
        Assert.Equal(saved with { Profile = advertised }, DesktopServerSelection.ReadSelection(PathToProfile));
        Assert.Equal(selection.Current, DesktopServerSelection.ReadSelection(PathToProfile));
        Assert.Empty(tokenPaths);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task RestoreRetriesOnceAfterVerifiedMove(HttpStatusCode failure)
    {
        status = failure;
        Assert.Equal("renewed", await Restore());
        Assert.Equal(["/api/v1/oauth/token", "/v1/oauth/token"], tokenPaths);
        Assert.Equal("rotated", storage.GetRefreshToken());
        Assert.Equal(saved.Generation, DesktopServerSelection.ReadSelection(PathToProfile)!.Generation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IssuerChangeOrDisagreementBlocksBrowserAndRefresh(bool changedIssuer)
    {
        if (changedIssuer)
            advertised = new(Website, "https://different.example.test", "https://different.example.test/v1");
        else
            issuerProfile = saved.Profile;
        using var login = new OAuthDesktopLoginService(auth, null, selection,
            _ => Assert.Fail("An unverified server must never receive a browser handoff."));
        await Assert.ThrowsAsync<InvalidDataException>(() => login.SignInAsync());
        Assert.Null(await Restore());
        Assert.Equal(["/api/v1/oauth/token"], tokenPaths);
        Assert.Equal("original-refresh", storage.GetRefreshToken());
        Assert.Equal(saved, selection.Current);
        Assert.Equal(saved, DesktopServerSelection.ReadSelection(PathToProfile));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, 1)]
    [InlineData(HttpStatusCode.Unauthorized, 0)]
    [InlineData(HttpStatusCode.ServiceUnavailable, 0)]
    public async Task UnchangedMountAndUnrelatedFailuresNeverRetry(HttpStatusCode failure, int expectedDiscoveries)
    {
        advertised = saved.Profile;
        status = failure;
        Assert.Null(await Restore());
        Assert.Equal(expectedDiscoveries, discoveries);
        Assert.Equal(["/api/v1/oauth/token"], tokenPaths);
        Assert.Equal(saved, DesktopServerSelection.ReadSelection(PathToProfile));
    }

    [Fact]
    public async Task SuccessfulRestoreSkipsDiscovery()
    {
        status = HttpStatusCode.OK;
        Assert.Equal("renewed", await Restore());
        Assert.Equal(0, discoveries);
        Assert.Equal(["/api/v1/oauth/token"], tokenPaths);
    }

    [Fact]
    public async Task SecondNotFoundDoesNotLoopOrDiscardCredentials()
    {
        retryStatus = HttpStatusCode.NotFound;
        Assert.Null(await Restore());
        Assert.Equal(1, discoveries);
        Assert.Equal(["/api/v1/oauth/token", "/v1/oauth/token"], tokenPaths);
        Assert.Equal("original-refresh", storage.GetRefreshToken());
    }

    [Fact]
    public async Task ExplicitServerSelectionWinsOverAnOldSession()
    {
        await selection.SaveAsync(advertised, default);
        var explicitSelection = DesktopServerSelection.ReadSelection(PathToProfile);
        Assert.NotEqual(saved.Generation, explicitSelection!.Generation);
        await Assert.ThrowsAsync<InvalidDataException>(() => selection.RevalidateAsync(default));
        Assert.Equal(explicitSelection, DesktopServerSelection.ReadSelection(PathToProfile));
    }

    public void Dispose()
    {
        client.Dispose();
        directory.Delete(true);
    }

    private sealed class TestHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(reply(request));
    }
}
