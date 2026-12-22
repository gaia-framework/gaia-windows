using Gaia.Sdk.Core;
using Gaia.Sdk.Integrations;
using Gaia.Sdk.Integrations.Desk;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Gaia.Sdk.Tests.Integrations;

public sealed class DeskClientTests
{
    private const string Id = "5edb8ab5-a024-4f27-b621-6d4432922449";
    private static readonly string[] ExtraAddresses = ["two@example.test"];

    [Theory]
    [InlineData("permissions", false)]
    [InlineData("permissions", true)]
    [InlineData("google-default", false)]
    [InlineData("microsoft-default", true)]
    [InlineData("google-consent", true)]
    [InlineData("microsoft-consent", false)]
    [InlineData("google-accounts", false)]
    [InlineData("microsoft-accounts", true)]
    [InlineData("google-disconnect", false)]
    [InlineData("microsoft-disconnect", true)]
    [InlineData("calendar-default", false)]
    [InlineData("calendar-list", true)]
    public async Task AccountSettingsNeverRetryWithAnotherSession(string operation, bool serverChanged)
    {
        using var transport = new Transport { RequireRefresh = true };
        transport.OnRefresh = () =>
        {
            if (serverChanged)
                transport.ApiBaseUrl = "https://other.invalid/api/v1";
            else
                transport.SwitchAccounts();
        };
        using var http = new HttpClient(transport);
        var client = new IntegrationsClient(http, transport, transport, transport);
        Task PerformAsync() => operation switch
        {
            "permissions" => client.UpdateProviderCapabilitiesV2Async("google", Id, ["contacts.write"]),
            "google-default" => client.SetGoogleDefaultAsync("contacts", Id),
            "microsoft-default" => client.SetProviderDefaultAsync("microsoft", "contacts", Id),
            "google-consent" => client.StartGoogleIntegrationAsync(["contacts.write"], Id, "https://app.invalid"),
            "microsoft-consent" => client.StartProviderIntegrationAsync("microsoft", ["contacts.read"], Id, "https://app.invalid"),
            "google-accounts" => client.GetGoogleAccountsAsync(),
            "microsoft-accounts" => client.GetProviderAccountsAsync("microsoft"),
            "google-disconnect" => client.DisconnectGoogleAccountAsync(Id),
            "microsoft-disconnect" => client.DisconnectProviderAccountAsync("microsoft", Id),
            "calendar-default" => client.SetProviderDefaultCalendarAsync("microsoft", Id, "calendar"),
            "calendar-list" => client.GetProviderCalendarsAsync("google", Id),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(PerformAsync);
        Assert.Equal(1, transport.Requests);
    }

    [Fact]
    public async Task CalendarContinuationCannotRetryWithAnotherAccount()
    {
        using var transport = new Transport();
        using var http = new HttpClient(transport);
        var client = new IntegrationsClient(http, transport, transport, transport);
        transport.OnRefresh = transport.SwitchAccounts;
        transport.Respond = _ =>
        {
            transport.RequireRefresh = true;
            return Task.FromResult(JsonContent.Create(new { calendars = Array.Empty<object>(), nextPageToken = "next" }));
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetProviderCalendarsAsync("microsoft", Id));
        Assert.Equal(2, transport.Requests);
    }

    [Theory]
    [InlineData("approve", true)]
    [InlineData("reject", false)]
    [InlineData("recovery", true)]
    [InlineData("result", false)]
    public async Task RunReviewsCannotRetryAcrossAccountOrServerChanges(string operation, bool serverChanged)
    {
        using var transport = new Transport { RequireRefresh = true };
        transport.OnRefresh = () =>
        {
            if (serverChanged)
                transport.ApiBaseUrl = "https://other.invalid/api/v1";
            else
                transport.SwitchAccounts();
        };
        transport.Respond = _ => Task.FromResult(JsonContent.Create(new { }));
        using var http = new HttpClient(transport);
        var client = new Gaia.Sdk.Runs.RunsClient(http, transport, transport, transport);
        Task PerformAsync() => operation switch
        {
            "approve" => client.ApproveRunApprovalAsync("run", Id),
            "reject" => client.RejectRunApprovalAsync("run", Id),
            "result" => client.GetRunResultAsync("run"),
            "recovery" => client.GetRunRecoveryAsync("run"),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(PerformAsync);
        Assert.Equal(1, transport.Requests);
    }

    [Fact]
    public async Task RefreshingTheSameSessionPreservesThePermissionUpdate()
    {
        using var transport = new Transport { RequireRefresh = true };
        using var http = new HttpClient(transport);
        var client = new IntegrationsClient(http, transport, transport, transport);
        transport.Respond = async request =>
        {
            Assert.Equal(HttpMethod.Patch, request.Method);
            Assert.Equal($"/api/v1/integrations/microsoft/accounts/{Id}", request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal(2, body.RootElement.GetProperty("capabilityVersion").GetInt32());
            Assert.Equal("contacts.read", body.RootElement.GetProperty("enabledCapabilities")[0].GetString());
            return JsonContent.Create(new { });
        };

        await client.UpdateProviderCapabilitiesV2Async("microsoft", Id, ["contacts.read"]);
        Assert.Equal(2, transport.Requests);
    }

    [Fact]
    public async Task UnsupportedRecipientFieldsCannotBeSilentlyDroppedWhenPreparing()
    {
        using var transport = new Transport();
        using var http = new HttpClient(transport);
        var desk = new DeskClient(http, transport, transport, transport);
        const string body = """
            {
              "kind": "draft", "provider": "local", "title": "Notes", "to": ["person@example.test"],
              "recipientSources": [{
                "id": "person", "provider": "local", "version": "1", "email": "person@example.test",
                "futureSetting": true
              }]
            }
            """;
        var input = JsonSerializer.Deserialize<DeskInput>(body, GaiaJson.Options)!;
        await Assert.ThrowsAsync<ArgumentException>(() => desk.PrepareAsync(input));
        Assert.Equal(0, transport.Requests);
    }

    [Fact]
    public async Task CheckingADraftIsAnEmptyScopedPostAndRejectsStaleResponses()
    {
        using var transport = new Transport();
        using var http = new HttpClient(transport);
        var desk = new DeskClient(http, transport, transport, transport);
        transport.Respond = async request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal($"/api/v1/integrations/desk/items/{Id}/check-draft", request.RequestUri!.AbsolutePath);
            Assert.Equal("{}", await request.Content!.ReadAsStringAsync());
            return JsonContent.Create(new { status = "changed" });
        };

        Assert.Equal("changed", (await desk.CheckDraftAsync(Id)).Status);
        await Assert.ThrowsAsync<ArgumentException>(() => desk.CheckDraftAsync("../decision"));

        transport.Respond = _ =>
        {
            transport.SwitchAccounts();
            return Task.FromResult(JsonContent.Create(new { status = "unchanged" }));
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => desk.CheckDraftAsync(Id));
    }

    [Fact]
    public async Task OptionalSearchMetadataPreservesLegacyFieldsAndExplicitFalse()
    {
        using var transport = new Transport();
        using var http = new HttpClient(transport);
        var desk = new DeskClient(http, transport, transport, transport);
        transport.Respond = async request =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal("", json.RootElement.GetProperty("query").GetString());
            return JsonContent.Create(new
            {
                entries = new object[]
                {
                    new { id = "mail", title = "Draft", detail = "Proposed", mailState = "draft", canReply = false },
                    new { id = "legacy", title = "Report", detail = "Sender" },
                    new
                    {
                        id = "contact", title = "Jordan", detail = "Office", email = "one@example.test",
                        otherEmails = ExtraAddresses, relationship = "Colleague", importantDate = "2028-02-29"
                    }
                },
                partial = false
            });
        };
        var response = await desk.SearchAsync("mail", "microsoft", "work", "");
        Assert.Equal("draft", response.Entries[0].MailState);
        Assert.False(response.Entries[0].CanReply);
        Assert.Null(response.Entries[1].CanReply);
        Assert.Equal("two@example.test", Assert.Single(response.Entries[2].OtherEmails!));
        Assert.Equal("Colleague", response.Entries[2].Relationship);
        Assert.Equal("2028-02-29", response.Entries[2].ImportantDate);
    }

    [Theory]
    [InlineData("google", "https://mail.google.com/mail/u/0/#all/one")]
    [InlineData("microsoft", "https://outlook.office.com/mail/id/one")]
    [InlineData("microsoft", "https://outlook.office365.com/mail/id/one")]
    [InlineData("microsoft", "https://outlook.live.com/mail/id/one")]
    public async Task OriginalMessageLinkUsesOnlyTheSelectedMailboxAndMessage(string provider, string url)
    {
        using var transport = new Transport();
        using var http = new HttpClient(transport);
        var desk = new DeskClient(http, transport, transport, transport);
        transport.Respond = async request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://fixture.invalid/api/v1/integrations/desk/message-link", request.RequestUri?.AbsoluteUri);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal(3, json.RootElement.EnumerateObject().Count());
            Assert.Equal(provider, json.RootElement.GetProperty("provider").GetString());
            Assert.Equal("selected", json.RootElement.GetProperty("providerAccountId").GetString());
            Assert.Equal("opaque/+=", json.RootElement.GetProperty("messageId").GetString());
            return JsonContent.Create(new { url });
        };

        Assert.Equal(url, (await desk.GetMessageLinkAsync(provider, "selected", "opaque/+=")).AbsoluteUri);
    }

    [Theory]
    [InlineData("google", "https://outlook.live.com/mail")]
    [InlineData("google", "https://mail.google.com.example.test/message")]
    [InlineData("google", "https://host@mail.google.com/mail")]
    [InlineData("google", "https://@mail.google.com/mail")]
    [InlineData("google", "https://mail.google.com:444/mail")]
    [InlineData("microsoft", "http://outlook.office.com/mail")]
    [InlineData("microsoft", "https://mail.google.com/mail")]
    [InlineData("microsoft", "ms-settings:emailandaccounts")]
    [InlineData("microsoft", "/mail")]
    public async Task RejectsUnsupportedAndCrossProviderLinks(string provider, string url)
    {
        using var transport = new Transport();
        using var http = new HttpClient(transport);
        var desk = new DeskClient(http, transport, transport, transport);
        transport.Respond = _ => Task.FromResult(JsonContent.Create(new { url }));

        await Assert.ThrowsAsync<InvalidDataException>(() => desk.GetMessageLinkAsync(provider, "selected", "message"));
    }

    [Fact]
    public async Task DoesNotReturnALinkAfterTheSessionChanges()
    {
        using var transport = new Transport();
        using var http = new HttpClient(transport);
        var desk = new DeskClient(http, transport, transport, transport);
        transport.Respond = _ =>
        {
            transport.SwitchAccounts();

            return Task.FromResult(JsonContent.Create(new { url = "https://mail.google.com/mail" }));
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => desk.GetMessageLinkAsync("google", "selected", "message"));
    }

    private sealed class Transport : HttpMessageHandler, IGaiaEndpointProvider, IGaiaTokenProvider,
        IGaiaAuthRefreshHandler, IGaiaAuthorizationNotifications
    {
        public string ApiBaseUrl { get; set; } = "https://fixture.invalid/api/v1";

        public bool RequireRefresh { get; set; }

        private bool refreshed;

        public Action? OnRefresh { get; set; }

        public int Requests { get; private set; }

        public long AuthorizationGeneration { get; private set; }

        public event Action? AuthorizationChanged;

        public Func<HttpRequestMessage, Task<JsonContent>> Respond { get; set; } = _ => throw new InvalidOperationException();

        public string GetAccessToken() => "fixture";

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default)
        {
            refreshed = true;
            OnRefresh?.Invoke();
            return Task.FromResult<string?>("renewed");
        }

        public void SwitchAccounts()
        {
            AuthorizationGeneration++;
            AuthorizationChanged?.Invoke();
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            Assert.Equal(refreshed ? "renewed" : "fixture", request.Headers.Authorization?.Parameter);
            if (RequireRefresh && !refreshed)
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = await Respond(request) };
        }
    }
}
