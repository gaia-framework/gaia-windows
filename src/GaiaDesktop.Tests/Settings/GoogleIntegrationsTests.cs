using Gaia.Sdk.Core;
using Gaia.Sdk.Integrations;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Services.Integrations;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.WinUI.Services.Navigation;
using Gaia.Sdk.Contracts.Models.Integrations;
using GaiaDesktop.Shared.Models.Integrations;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using System.Net;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed class GoogleIntegrationsTests
{
    [Theory]
    [InlineData(".txt")]
    [InlineData(".pdf")]
    [InlineData(".docx")]
    [InlineData(".tar.gz")]
    public void LongDownloadNamesPreserveTheSupportedExtension(string suffix)
    {
        var value = new string('a', 121) + suffix;
        var safe = GoogleDownloadLink.SafeFileName(value);

        Assert.Equal(120, safe.Length);
        Assert.Equal(Path.GetExtension(value), Path.GetExtension(safe));
        Assert.DoesNotContain('/', safe);
        Assert.DoesNotContain('\\', safe);
    }

    [Fact]
    public void GoogleDownloadLinks_OnlyExactRelativeMarkdownTargetsProduceButtons()
    {
        var id = new string('a', 32);
        var path = "/integrations/google/downloads/" + id;
        var text = $"[report]({path}) [duplicate]({path}) [external](https://api.example.test{path}) [query]({path}?token=x) [fragment]({path}#x) ![image]({path}) [short]({path[..^1]})";
        var link = Assert.Single(GoogleDownloadLink.ParseText(text));

        Assert.Equal(id, link.Id);
        Assert.Equal("report", link.Label);
        Assert.Null(GoogleDownloadLink.ParseId("//api.example.test" + path));
        Assert.Null(GoogleDownloadLink.ParseId(path.Replace("aaaa", "%61aaa", StringComparison.Ordinal)));
        Assert.Equal("download-CON.txt", GoogleDownloadLink.SafeFileName("CON.txt"));

        var safe = GoogleDownloadLink.SafeFileName("../private\\file\nname.txt");

        Assert.DoesNotContain('/', safe);
        Assert.DoesNotContain('\\', safe);
        Assert.DoesNotContain('\n', safe);
        Assert.False(safe.StartsWith('.'));
    }

    [Theory]
    [InlineData("google", "")]
    [InlineData("google", "`")]
    [InlineData("microsoft", "")]
    [InlineData("microsoft", "`")]
    [InlineData("microsoft", "\"")]
    [InlineData("microsoft", "'")]
    public void DownloadReadyReceipts_ExposeWholeCanonicalReferencesWithoutMarkdown(string provider, string wrapper)
    {
        var id = new string('a', 32);
        var path = $"/integrations/{provider}/downloads/{id}";
        var receipt = $"- **Status:** `download_ready`\n- **File:** `fixture.txt`\n- **Size:** 70 bytes\n- **Download:** {wrapper}{path}{wrapper}";

        var link = Assert.Single(GoogleDownloadLink.ParseText(receipt));

        Assert.Equal(id, link.Id);
        Assert.Equal(provider, link.Provider);
        Assert.Equal(provider == "google" ? "Google file" : "Microsoft file", link.Label);
    }

    [Theory]
    [InlineData("google")]
    [InlineData("microsoft")]
    public void PlainAndMarkdownReferences_DeduplicateWithoutLosingTheMarkdownLabel(string provider)
    {
        var path = $"/integrations/{provider}/downloads/{new string('a', 32)}";
        var link = Assert.Single(GoogleDownloadLink.ParseText($"{path}\n[fixture report]({path})\n`{path}`"));

        Assert.Equal("fixture report", link.Label);
    }

    [Theory]
    [InlineData("https://foreign.example{0}")]
    [InlineData("https://foreign.example/?next=\"{0}\"")]
    [InlineData("https://foreign.example/?next=`{0}`")]
    [InlineData("https://foreign.example/?next=\"[report]({0})\"")]
    [InlineData("//foreign.example{0}")]
    [InlineData("//foreign.example/?next=[report]({0})")]
    [InlineData("/prefix{0}")]
    [InlineData("{0}?token=x")]
    [InlineData("`{0}?token=x`")]
    [InlineData("{0}#fragment")]
    [InlineData("{0}/extra")]
    [InlineData("{0}a")]
    [InlineData("{0}.")]
    [InlineData("`{0}")]
    [InlineData("\"{0}'")]
    [InlineData("![image]({0})")]
    public void DownloadReferences_NeverExtractPathsFromForeignOrMalformedTokens(string template)
    {
        foreach (var provider in new[] { "google", "microsoft" })
        {
            var path = $"/integrations/{provider}/downloads/{new string('a', 32)}";

            Assert.Empty(GoogleDownloadLink.ParseText(template.Replace("{0}", path, StringComparison.Ordinal)));
            Assert.Empty(GoogleDownloadLink.ParseText(path.Replace("aaaa", "%61aaa", StringComparison.Ordinal)));
        }

        Assert.Empty(GoogleDownloadLink.ParseText("https://graph.microsoft.com/v1.0/me/drive/items/file/content?authkey=private"));
        Assert.Empty(GoogleDownloadLink.ParseText("https://download.example/temporary?tempauth=private"));
    }

    [Theory]
    [InlineData("google")]
    [InlineData("microsoft")]
    public async Task ProviderDownloads_UseContentDispositionUtf8NameAndPreserveItsExtensionAndBytes(string provider)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("Synthetic fixture bytes.");
        var client = CreateClient(request =>
        {
            Assert.Equal($"https://gaia.test/integrations/{provider}/downloads/{new string('a', 32)}", request.RequestUri!.AbsoluteUri);
            Assert.Equal("gaia-access-token", request.Headers.Authorization!.Parameter);

            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

            response.Content.Headers.TryAddWithoutValidation("Content-Disposition",
                "attachment; filename=\"fallback.bin\"; filename*=UTF-8''GAIA%20r%C3%A9sum%C3%A9.txt");

            return Task.FromResult(response);
        });

        var file = await client.DownloadProviderFileAsync(provider, new string('a', 32));

        Assert.Equal("GAIA_r_sum_.txt", file.FileName);
        Assert.Equal(bytes, file.Bytes);
    }

    [Fact]
    public async Task GoogleDownload_UsesOwnerAuthenticatedAPIAndSafeFilename()
    {
        var id = new string('a', 32);
        var client = CreateClient(request =>
        {
            Assert.Equal("https://gaia.test/integrations/google/downloads/" + id, request.RequestUri!.AbsoluteUri);
            Assert.Equal("gaia-access-token", request.Headers.Authorization!.Parameter);

            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("private report") };

            response.Content.Headers.ContentDisposition = new("attachment")
            {
                FileName = "report.txt"
            };

            return Task.FromResult(response);
        });

        var file = await client.DownloadGoogleFileAsync(id);

        Assert.Equal("report.txt", file.FileName);
        Assert.Equal("private report", System.Text.Encoding.UTF8.GetString(file.Bytes));
    }

    [Theory]
    [InlineData("../private")]
    [InlineData("https://other.example/private")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa?token=x")]
    public async Task GoogleDownload_InvalidIDsNeverReachTransport(string id)
    {
        var client = CreateClient(_ => throw new InvalidOperationException("Invalid download sent a request"));

        await Assert.ThrowsAsync<ArgumentException>(() => client.DownloadGoogleFileAsync(id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoogleDownload_RejectsDeclaredAndStreamedBodiesBeyondTenMiB(bool unknownLength)
    {
        var content = unknownLength ? (HttpContent)new UnknownLengthDownload(new byte[GoogleDownloadLink.MaximumBytes + 1])
            : new ByteArrayContent(new byte[GoogleDownloadLink.MaximumBytes + 1]);
        var client = CreateClient(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.DownloadGoogleFileAsync(new string('a', 32)));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Gone)]
    [InlineData(HttpStatusCode.Redirect)]
    public async Task GoogleDownload_ExpiredAndRedirectResponsesDoNotBecomeFiles(HttpStatusCode status)
    {
        var calls = 0;
        var client = CreateClient(_ =>
        {
            calls++;

            var response = new HttpResponseMessage(status) { Content = new StringContent("private error") };

            response.Headers.Location = new Uri("https://other.example/private");

            return Task.FromResult(response);
        });

        await Assert.ThrowsAsync<HttpRequestException>(() => client.DownloadGoogleFileAsync(new string('a', 32)));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task GoogleDownload_PropagatesCancellationWithoutReturningBytes()
    {
        using var cancellation = new CancellationTokenSource();
        var client = CreateClient(_ =>
        {
            cancellation.Cancel();

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("private report") });
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.DownloadGoogleFileAsync(new string('a', 32), cancellation.Token));
    }

    private sealed class UnknownLengthDownload(byte[] bytes) : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = 0;

            return false;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(bytes).AsTask();

        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new MemoryStream(bytes, false));
    }

    [Theory]
    [InlineData("{\"providerAccountId\":\"canonical\",\"providerAccountUsername\":\"canonical@example.com\"}")]
    [InlineData("{\"accountId\":\"canonical\",\"accountUsername\":\"canonical@example.com\"}")]
    [InlineData("{\"accountId\":\"old\",\"providerAccountId\":\"canonical\",\"accountUsername\":\"old@example.com\",\"providerAccountUsername\":\"canonical@example.com\"}")]
    [InlineData("{\"providerAccountId\":\"canonical\",\"accountId\":\"old\",\"providerAccountUsername\":\"canonical@example.com\",\"accountUsername\":\"old@example.com\"}")]
    public void IntegrationFixtures_DecodeCanonicalAndLegacyNames(string json)
    {
        var account = JsonSerializer.Deserialize<Integration>(json)!;

        Assert.Equal("canonical", account.AccountId);
        Assert.Equal("canonical@example.com", account.AccountUsername);

        using var encoded = JsonDocument.Parse(JsonSerializer.Serialize(account));

        Assert.Equal("canonical", encoded.RootElement.GetProperty("providerAccountId").GetString());
        Assert.False(encoded.RootElement.TryGetProperty("accountId", out _));
        Assert.False(encoded.RootElement.TryGetProperty("accountUsername", out _));
    }

    [Fact]
    public async Task GoogleStart_SendsExplicitSubsetAndNoProviderCredential()
    {
        string? body = null;
        string? path = null;
        var client = CreateClient(async request =>
        {
            path = request.RequestUri!.AbsolutePath;
            body = await request.Content!.ReadAsStringAsync();

            Assert.Equal("gaia-access-token", request.Headers.Authorization!.Parameter);

            return Json("{\"txnId\":\"transaction-1\",\"url\":\"https://accounts.google.com/authorize\"}");
        });

        var result = await client.StartGoogleIntegrationAsync(["drive.read"], "account/one", "gaia://oauth-callback");

        Assert.Equal("transaction-1", result.TransactionId);
        Assert.Equal("/integrations/google/oauth/start", path);

        using var payload = JsonDocument.Parse(body!);

        Assert.Equal("account/one", payload.RootElement.GetProperty("providerAccountId").GetString());
        Assert.Equal("drive.read", Assert.Single(payload.RootElement.GetProperty("capabilities").EnumerateArray()).GetString());
        Assert.Equal("gaia://oauth-callback", payload.RootElement.GetProperty("redirectUri").GetString());
        Assert.False(payload.RootElement.TryGetProperty("token", out _));
    }

    [Fact]
    public async Task GoogleAccounts_DecodeMultipleAccountsAndSeparateDefaults()
    {
        var client = CreateClient(_ => Task.FromResult(Json("""
            {"accounts":[{"provider":"google","providerAccountId":"a","providerAccountUsername":"a@example.com","grantedCapabilities":["gmail.read"],"enabledCapabilities":["gmail.read","gmail.send"],"reconnectRequired":false,"isDefaultFor":["gmail"]},{"provider":"google","providerAccountId":"b","providerAccountUsername":"b@example.com","grantedCapabilities":["drive.read"],"enabledCapabilities":["drive.read"],"reconnectRequired":true,"isDefaultFor":["drive"]}],"defaults":{"gmail":"a","drive":"b"}}
            """)));

        var result = await client.GetGoogleAccountsAsync();

        Assert.Equal(2, result.Accounts.Count);
        Assert.Equal("a", result.Defaults["gmail"]);
        Assert.Equal("b", result.Defaults["drive"]);
        Assert.Equal("gmail.send", Assert.Single(result.Accounts[0].EnabledCapabilities.Except(result.Accounts[0].GrantedCapabilities)));
        Assert.True(result.Accounts[1].ReconnectRequired);
    }

    [Fact]
    public async Task AccountActions_UseGoogleCanonicalAccountRoutesAndServiceDefaults()
    {
        var requests = new List<(string Method, string Path, string? Body)>();
        var client = CreateClient(async request =>
        {
            requests.Add((request.Method.Method, request.RequestUri!.AbsolutePath, request.Content == null ? null : await request.Content.ReadAsStringAsync()));

            return Json("{\"success\":true,\"account\":{\"providerAccountId\":\"a\"}}");
        });

        await client.UpdateGoogleAccountAsync("a", ["gmail.read"]);
        await client.SetGoogleDefaultAsync("gmail", "a");
        await client.SetGoogleDefaultAsync("drive", "b");
        await client.DisconnectGoogleAccountAsync("a");
        await client.DisconnectIntegrationAsync("spotify", "old-user");

        Assert.Equal(("PATCH", "/integrations/google/accounts/a"), (requests[0].Method, requests[0].Path));
        Assert.Contains("enabledCapabilities", requests[0].Body);
        Assert.Equal(("PUT", "/integrations/google/defaults/gmail"), (requests[1].Method, requests[1].Path));
        Assert.Contains("\"providerAccountId\":\"a\"", requests[1].Body);
        Assert.Equal("/integrations/google/defaults/drive", requests[2].Path);
        Assert.Contains("\"providerAccountId\":\"b\"", requests[2].Body);
        Assert.Equal(("DELETE", "/integrations/google/accounts/a"), (requests[3].Method, requests[3].Path));
        Assert.Equal("/integrations/spotify", requests[4].Path);
    }

    [Theory]
    [InlineData("https://evil.test/oauth-callback")]
    [InlineData("gaia://evil/oauth-callback")]
    [InlineData("gaia://oauth-callback.evil/")]
    [InlineData("gaia://oauth-callback/extra")]
    [InlineData("gaia://user@oauth-callback")]
    [InlineData("gaia://oauth-callback:123")]
    [InlineData("gaia://oauth-callback/#fragment")]
    public void IntegrationCallbacks_RejectSubstringAndLookalikeEndpoints(string value)
    {
        Assert.False(IntegrationCallback.IsIntegrationEndpoint(new Uri(value)));
    }

    [Theory]
    [InlineData("integrationTxnId=t&integrationProvider=google&integrationStatus=connected&integrationTxnId=t")]
    [InlineData("integrationTxnId=t&integrationProvider=github&integrationStatus=connected")]
    [InlineData("integrationTxnId=t&integrationProvider=google&integrationStatus=surprise")]
    [InlineData("integrationProvider=google&integrationStatus=connected")]
    public void GoogleCallbacks_RejectMissingDuplicateOrWrongProviderFields(string query)
    {
        Assert.False(IntegrationCallback.TryGetGoogleTransaction(new Uri("gaia://oauth-callback?" + query), out _));
    }

    [Fact]
    public async Task GoogleCallback_RequiresPendingTransactionAndCanonicalLookupAndRejectsReplay()
    {
        var lookups = 0;
        var service = CreateService(CreateClient(request =>
        {
            if (request.Method == HttpMethod.Post)
                return Task.FromResult(Json("{\"txnId\":\"known\",\"url\":\"https://accounts.google.com/authorize\"}"));

            lookups++;

            return Task.FromResult(Json("{\"txnId\":\"known\",\"provider\":\"google\",\"status\":\"failed\",\"error\":\"access_denied\"}"));
        }));
        var callback = new Uri("gaia://oauth-callback?integrationTxnId=known&integrationProvider=google&integrationStatus=connected");

        Assert.Null(await service.CompleteGoogleCallbackAsync(callback));
        Assert.Equal(0, lookups);

        await service.StartGoogleIntegrationAsync(["gmail.read"]);

        var result = await service.CompleteGoogleCallbackAsync(callback);

        Assert.Equal("failed", result!.Status);
        Assert.Equal(1, lookups);
        Assert.Null(await service.CompleteGoogleCallbackAsync(callback));
        Assert.Equal(1, lookups);
    }

    [Fact]
    public async Task GoogleCallback_CanonicalMismatchedTransactionCannotConnect()
    {
        var service = CreateService(CreateClient(request => Task.FromResult(Json(request.Method == HttpMethod.Post
            ? "{\"txnId\":\"known\",\"url\":\"https://accounts.google.com/authorize\"}"
            : "{\"txnId\":\"another\",\"provider\":\"google\",\"status\":\"connected\"}"))));

        await service.StartGoogleIntegrationAsync(["drive.read"]);

        Assert.Null(await service.CompleteGoogleCallbackAsync(new Uri("gaia://oauth-callback?integrationTxnId=known&integrationProvider=google&integrationStatus=connected")));
    }

    [Fact]
    public async Task MicrosoftCallback_RequiresPendingTransactionAndCanonicalLookupAndRejectsReplay()
    {
        var lookups = 0;
        var service = CreateService(CreateClient(request =>
        {
            if (request.Method == HttpMethod.Post)
                return Task.FromResult(Json("{\"txnId\":\"known\",\"url\":\"https://login.microsoftonline.com/authorize\"}"));

            lookups++;

            return Task.FromResult(Json("{\"txnId\":\"known\",\"provider\":\"microsoft\",\"status\":\"failed\",\"error\":\"access_denied\"}"));
        }));
        var callback = new Uri("gaia://oauth-callback?integrationTxnId=known&integrationProvider=microsoft&integrationStatus=connected");

        Assert.Null(await service.CompleteProviderCallbackAsync(callback));
        Assert.Equal(0, lookups);

        await service.StartProviderIntegrationAsync("microsoft", ["outlook.read"]);

        var result = await service.CompleteProviderCallbackAsync(callback);

        Assert.Equal("failed", result!.Status);
        Assert.Equal(1, lookups);
        Assert.Null(await service.CompleteProviderCallbackAsync(callback));
        Assert.Equal(1, lookups);
    }

    [Fact]
    public async Task MicrosoftCallback_CanonicalMismatchedTransactionCannotConnect()
    {
        var service = CreateService(CreateClient(request => Task.FromResult(Json(request.Method == HttpMethod.Post
            ? "{\"txnId\":\"known\",\"url\":\"https://login.microsoftonline.com/authorize\"}"
            : "{\"txnId\":\"another\",\"provider\":\"microsoft\",\"status\":\"connected\"}"))));

        await service.StartProviderIntegrationAsync("microsoft", ["onedrive.read"]);

        Assert.Null(await service.CompleteProviderCallbackAsync(new Uri("gaia://oauth-callback?integrationTxnId=known&integrationProvider=microsoft&integrationStatus=connected")));
    }

    [Fact]
    public async Task GoogleStart_RejectsEmptyImplicitConsent()
    {
        var service = CreateService(CreateClient(_ => throw new InvalidOperationException("No request expected")));

        await Assert.ThrowsAsync<ArgumentException>(() => service.StartGoogleIntegrationAsync([]));
    }

    [Theory]
    [InlineData("google")]
    [InlineData("microsoft")]
    public async Task Calendars_AreAccountBoundPagedAndUseExplicitPreferredCalendar(string provider)
    {
        var calls = 0;
        var client = CreateClient(async request =>
        {
            Assert.Equal("gaia-access-token", request.Headers.Authorization!.Parameter);

            if (request.Method == HttpMethod.Put)
            {
                Assert.EndsWith("/accounts/a%2Fb/default-calendar", request.RequestUri!.AbsoluteUri);

                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());

                Assert.Equal("cal/2", body.RootElement.GetProperty("calendarId").GetString());

                return Json("{\"calendarId\":\"cal/2\"}");
            }

            Assert.Contains($"/integrations/{provider}/accounts/a%2Fb/calendars", request.RequestUri!.AbsoluteUri);

            calls++;

            return Json(calls == 1 ? "{\"calendars\":[{\"id\":\"cal/1\",\"name\":\"Personal\",\"primary\":true,\"canWrite\":true}],\"nextPageToken\":\"opaque/a\"}"
                : "{\"calendars\":[{\"id\":\"cal/2\",\"name\":\"Shared\",\"timeZone\":\"America/New_York\",\"primary\":false,\"canWrite\":false}]}");
        });
        var calendars = await client.GetProviderCalendarsAsync(provider, "a/b");

        Assert.Equal(2, calendars.Count);
        Assert.Contains("Read only", calendars[1].Label);

        await client.SetProviderDefaultCalendarAsync(provider, "a/b", "cal/2");
    }

    [Fact]
    public void DownloadsWithTheSameIdRemainBoundToTheirProvider()
    {
        var id = new string('a', 32);
        var links = GoogleDownloadLink.ParseText($"[Google](/integrations/google/downloads/{id}) [Microsoft](/integrations/microsoft/downloads/{id})");

        Assert.Collection(links, link => Assert.Equal("google", link.Provider), link => Assert.Equal("microsoft", link.Provider));
        Assert.Null(GoogleDownloadLink.ParseMicrosoftId("/integrations/microsoft/downloads/" + id + "?token=x"));
    }

    [Theory]
    [InlineData("google", "gmail.read")]
    [InlineData("microsoft", "outlook.read")]
    public async Task ProviderConsentUsesTheSameExactIntegrationEndpointAsCanonicalCallbackVerification(string provider, string capability)
    {
        var service = CreateService(CreateClient(async request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());

                Assert.Equal(IntegrationCallback.RedirectUri, body.RootElement.GetProperty("redirectUri").GetString());

                return Json("{\"txnId\":\"same-endpoint\",\"url\":\"https://provider.example/authorize\"}");
            }

            return Json($"{{\"txnId\":\"same-endpoint\",\"provider\":\"{provider}\",\"status\":\"connected\"}}");
        }));

        Assert.Equal("gaia://oauth-callback", IntegrationCallback.RedirectUri);
        Assert.True(IntegrationCallback.IsIntegrationEndpoint(new Uri(IntegrationCallback.RedirectUri)));

        await service.StartProviderIntegrationAsync(provider, [capability]);

        var callback = new Uri(IntegrationCallback.RedirectUri + $"?integrationProvider={provider}&integrationTxnId=same-endpoint&integrationStatus=connected");

        Assert.Equal(provider, (await service.CompleteProviderCallbackAsync(callback))!.Provider);
        Assert.Null(await service.CompleteProviderCallbackAsync(callback));
    }

    [Theory]
    [InlineData("google", "gmail.read")]
    [InlineData("microsoft", "outlook.read")]
    public async Task DeepLinkPublishesOnlyAfterVerificationAndIgnoresReplay(string provider, string capability)
    {
        var lookup = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = CreateService(CreateClient(request => request.Method == HttpMethod.Post
            ? Task.FromResult(Json("""{"txnId":"known","url":"https://provider.example/authorize"}"""))
            : lookup.Task));
        var events = new EventAggregator();
        var received = new List<OAuthCallbackReceivedEvent>();
        events.OAuthCallbackReceived += (_, callback) => received.Add(callback);
        var handler = new IntegrationCallbackHandler(events, service, new Logger(), new McpAuthorization("app.test"));
        var url = $"gaia://oauth-callback?integrationProvider={provider}&integrationTxnId=known&integrationStatus=connected";

        await service.StartProviderIntegrationAsync(provider, [capability]);

        var pending = handler.ProcessAsync(url);

        Assert.False(pending.IsCompleted);
        Assert.Empty(received);

        lookup.SetResult(Json($$"""{"txnId":"known","provider":"{{provider}}","status":"failed"}"""));
        await pending;
        await handler.ProcessAsync(url);

        var verified = Assert.Single(received);
        Assert.Equal(provider, verified.Provider);
        Assert.Equal("failed", verified.Status);
    }

    [Fact]
    public async Task DeepLinkObservesVerificationFailureWithoutPublishingOrBlockingLegacyCallbacks()
    {
        using var service = CreateService(CreateClient(request => request.Method == HttpMethod.Post
            ? Task.FromResult(Json("""{"txnId":"known","url":"https://provider.example/authorize"}"""))
            : Task.FromException<HttpResponseMessage>(new HttpRequestException("Offline"))));
        var events = new EventAggregator();
        var received = new List<OAuthCallbackReceivedEvent>();
        events.OAuthCallbackReceived += (_, callback) => received.Add(callback);
        var logger = new Logger();
        var handler = new IntegrationCallbackHandler(events, service, logger, new McpAuthorization("app.test"));

        await service.StartGoogleIntegrationAsync(["gmail.read"]);
        await handler.ProcessAsync("gaia://oauth-callback?integrationProvider=google&integrationTxnId=known&integrationStatus=connected");
        await handler.ProcessAsync("https://oauth-callback");

        Assert.Equal("Could not verify integration callback.", Assert.Single(logger.Errors));
        Assert.Empty(received);

        await handler.ProcessAsync("gaia://installation-callback");

        var legacy = Assert.Single(received);
        Assert.Null(legacy.Provider);
        Assert.Null(legacy.Status);
    }

    private static IntegrationsClient CreateClient(Func<HttpRequestMessage, Task<HttpResponseMessage>> action)
        => new(new HttpClient(new Handler(action)), new Endpoint(), new Token(), new Refresh());

    private static IntegrationsService CreateService(IntegrationsClient client) => new(new Settings(), client, new Logger(),
            new GaiaDesktop.Services.Authentication.DesktopServerSelection(Path.GetRandomFileName(), (_, _) => Task.CompletedTask));

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> action) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => action(request);
    }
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
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
    private sealed class Settings : IAppSettingsService
    {
        public string ApiBaseUrl => "https://gaia.test";
        public string LocalAgentWebSocketUrl => "wss://gaia.test/local-agent";

        public string GetSetting(string key, string defaultValue = "") => defaultValue;
    }
    private sealed class Logger : ILoggerService
    {
        public List<string> Errors { get; } = [];

        public void Debug(string message)
        {
        }

        public void Info(string message)
        {
        }

        public void Warn(string message)
        {
        }

        public void Error(string message)
        {
        }

        public void Error(Exception ex, string message) => Errors.Add(message);

        public void Fatal(string message)
        {
        }

        public void Fatal(Exception ex, string message)
        {
        }
    }
}
