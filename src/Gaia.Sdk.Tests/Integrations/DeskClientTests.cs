using Gaia.Sdk.Core;
using Gaia.Sdk.Integrations.Desk;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Gaia.Sdk.Tests.Integrations;

public sealed class DeskClientTests
{
    private const string Id = "5edb8ab5-a024-4f27-b621-6d4432922449";
    private static readonly string[] ExtraAddresses = ["two@example.test"];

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

    private sealed class Transport : HttpMessageHandler, IGaiaEndpointProvider, IGaiaTokenProvider,
        IGaiaAuthRefreshHandler, IGaiaAuthorizationNotifications
    {
        public string ApiBaseUrl => "https://fixture.invalid/api/v1";

        public long AuthorizationGeneration { get; private set; }

        public event Action? AuthorizationChanged;

        public Func<HttpRequestMessage, Task<JsonContent>> Respond { get; set; } = _ => throw new InvalidOperationException();

        public string GetAccessToken() => "fixture";

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);

        public void SwitchAccounts()
        {
            AuthorizationGeneration++;
            AuthorizationChanged?.Invoke();
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("fixture", request.Headers.Authorization?.Parameter);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = await Respond(request) };
        }
    }
}
