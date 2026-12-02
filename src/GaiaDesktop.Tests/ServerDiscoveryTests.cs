using System.Text.Json;
using Gaia.Sdk.Auth;
using GaiaDesktop.Services.Authentication;
using GaiaDesktop.Services.WinUI.Settings;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace GaiaDesktop.Tests;

public class ServerDiscoveryTests
{
    private const string Issuer = "https://accounts.example.test:8443";
    private const string Website = "https://web.example.test";
    private const string Api = Issuer + "/custom/v1";

    private static JsonElement Metadata(string token, string capability, string method, string issuerAddress = Issuer,
        string website = Website, string api = Api) =>
        JsonSerializer.SerializeToElement(new
        {
            issuer = issuerAddress,
            authorization_endpoint = api + "/oauth/authorize",
            token_endpoint = token,
            revocation_endpoint = api + "/oauth/revoke",
            code_challenge_methods_supported = new[] { method },
            gaia_mobile = new { version = 1, frontend_url = website, api_base_url = api, winui_login = capability },
        });


    [Theory]
    [InlineData("")]
    [InlineData("/api/v1")]
    [InlineData("/custom/v1")]
    public void LocalAgentUsesDiscoveredIssuerAndKeepsRestPrefix(string prefix)
    {
        var path = Path.GetTempFileName();
        try
        {
            var profile = new ServerProfile(Website, Issuer, Issuer + prefix);
            File.WriteAllText(path, JsonSerializer.Serialize(new DesktopServerSelection.SelectedServer(profile, Guid.NewGuid())));
            var selection = new DesktopServerSelection(path, ServerDiscovery.ConfirmAsync);
            var settings = new AppSettingsService(new ConfigurationBuilder().Build(), selection);
            Assert.Equal(profile.ApiBase, settings.ApiBaseUrl);
            Assert.Equal("wss://accounts.example.test:8443/local-agent", settings.LocalAgentWebSocketUrl);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MissingSelectionDoesNotUseAnOldConfiguredEndpoint()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ApiSettings:BaseUrl"] = "https://unused.example.test/api/v1"
        }).Build();
        var selection = new DesktopServerSelection(Path.GetRandomFileName(), ServerDiscovery.ConfirmAsync);
        var settings = new AppSettingsService(config, selection);
        Assert.Empty(settings.ApiBaseUrl);
        Assert.Throws<InvalidOperationException>(() => settings.LocalAgentWebSocketUrl);
    }

    [Fact]
    public async Task ConfirmsReviewedProfileAtIndependentIssuer()
    {
        var reviewed = new ServerProfile(Website, Issuer, Api);
        using var transport = new MetadataHandler(Metadata(Api + "/oauth/token", "loopback_v1", "S256"));
        using var client = new HttpClient(transport);

        await ServerDiscovery.ConfirmAsync(reviewed, client, CancellationToken.None);

        Assert.Equal(new Uri(Issuer + "/.well-known/oauth-authorization-server"), Assert.Single(transport.Lookups));
    }

    [Theory]
    [InlineData("https://changed.example.test", Api)]
    [InlineData(Website, Issuer + "/different/v1")]
    public async Task ChangedIssuerMetadataPreservesPreviousSelection(string websiteAtIssuer, string apiAtIssuer)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "server.json");
            var previous = new DesktopServerSelection.SelectedServer(
                new("https://old.example.test", "https://old.example.test", "https://old.example.test/api"), Guid.NewGuid());
            File.WriteAllText(path, JsonSerializer.Serialize(previous));
            var originalBytes = File.ReadAllBytes(path);
            var reviewed = new ServerProfile(Website, Issuer, Api);
            var metadata = Metadata(apiAtIssuer + "/oauth/token", "loopback_v1", "S256", website: websiteAtIssuer, api: apiAtIssuer);
            Assert.NotEqual(reviewed, ServerDiscovery.Parse(metadata));
            using var transport = new MetadataHandler(metadata);
            using var client = new HttpClient(transport);
            var selection = new DesktopServerSelection(path, (profile, token) => ServerDiscovery.ConfirmAsync(profile, client, token));

            await Assert.ThrowsAsync<InvalidDataException>(() => selection.SaveAsync(reviewed, CancellationToken.None));

            Assert.Equal(new Uri(Issuer + "/.well-known/oauth-authorization-server"), Assert.Single(transport.Lookups));
            Assert.Equal(originalBytes, File.ReadAllBytes(path));
            Assert.Equal(previous, DesktopServerSelection.ReadSelection(path));
        }
        finally { directory.Delete(recursive: true); }
    }

    private sealed class MetadataHandler(JsonElement metadata) : HttpMessageHandler
    {
        public List<Uri> Lookups { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Lookups.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = System.Net.Http.Json.JsonContent.Create(metadata),
            });
        }
    }

    [Theory]
    [InlineData(Issuer)]
    [InlineData(Issuer + "/api/v1")]
    [InlineData(Api)]
    public async Task DiscoversAndConfirmsSupportedApiMounts(string api)
    {
        var metadata = Metadata(api + "/oauth/token", "loopback_v1", "S256", api: api);
        var profile = ServerDiscovery.Parse(metadata);
        Assert.Equal(new ServerProfile(Website, Issuer, api), profile);
        using var client = new HttpClient(new MetadataHandler(metadata));
        await ServerDiscovery.ConfirmAsync(profile, client, CancellationToken.None);
    }

    [Fact]
    public void RejectsIssuerThatCannotMatchTheCallbackExactly()
    {
        var metadata = Metadata(Api + "/oauth/token", "loopback_v1", "S256", Issuer + "/");
        Assert.Throws<InvalidDataException>(() => ServerDiscovery.Parse(metadata));
    }

    [Fact]
    public void ValidatesPersistedProfileBeforeUse()
    {
        Assert.False(ServerDiscovery.IsValidProfile(null));
        Assert.False(ServerDiscovery.IsValidProfile(new(Website, Issuer, Website + "/api")));
        Assert.False(ServerDiscovery.IsValidProfile(new(Website, Issuer, Issuer + "/a/../b")));
        Assert.True(ServerDiscovery.IsValidProfile(new(Website, Issuer, Api)));
    }

    [Fact]
    public async Task LockedSelectionReportsLocalStorageFailureAndCanBeRetried()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "server.json");
            var previous = new DesktopServerSelection.SelectedServer(
                new("https://old.example.test", "https://old.example.test", "https://old.example.test/api"), Guid.NewGuid());
            File.WriteAllText(path, JsonSerializer.Serialize(previous));
            var reviewed = new ServerProfile(Website, Issuer, Api);
            using var transport = new MetadataHandler(Metadata(Api + "/oauth/token", "loopback_v1", "S256"));
            using var client = new HttpClient(transport);
            var selection = new DesktopServerSelection(path, (profile, token) => ServerDiscovery.ConfirmAsync(profile, client, token));

            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var error = await Assert.ThrowsAsync<ServerSelectionStorageException>(() => selection.SaveAsync(reviewed, CancellationToken.None));
                Assert.True(error.InnerException is IOException or UnauthorizedAccessException);
                Assert.Equal(previous, DesktopServerSelection.ReadSelection(path));
                Assert.Empty(directory.GetFiles("*.tmp"));
            }

            await selection.SaveAsync(reviewed, CancellationToken.None);
            var saved = DesktopServerSelection.ReadSelection(path);
            Assert.Equal(reviewed, saved?.Profile);
            Assert.NotEqual(previous.Generation, saved!.Generation);
            Assert.Equal(2, transport.Lookups.Count);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void UnavailableSelectionCanBeReviewedAgain()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var selection = new DesktopServerSelection.SelectedServer(new(Website, Issuer, Api), Guid.NewGuid());
        try
        {
            Assert.Null(DesktopServerSelection.ReadSelection(path));
            File.WriteAllText(path, JsonSerializer.Serialize(selection));
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.Null(DesktopServerSelection.ReadSelection(path));
            }
            Assert.Equal(selection, DesktopServerSelection.ReadSelection(path));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("https://other.example.test/oauth/token", "loopback_v1", "S256")]
    [InlineData(Api + "/oauth/token", "app_scheme_v1", "S256")]
    [InlineData(Api + "/oauth/token", "loopback_v1", "plain")]
    public void RejectsUnsupportedMetadata(string token, string capability, string method)
    {
        Assert.Throws<InvalidDataException>(() => ServerDiscovery.Parse(Metadata(token, capability, method)));
    }
}
