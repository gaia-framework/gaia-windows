using Gaia.Sdk.Core;
using Gaia.Sdk.Memories;
using Gaia.Sdk.Contracts.Models.Memories;
using System.Net;
using System.Net.Http.Json;

namespace Gaia.Sdk.Tests.Memories;

public sealed class CognitiveMemoryClientTests
{
    [Fact]
    public async Task ReadsAndPinsAnObservationThroughTheMemoryClient()
    {
        var uri = Environment.GetEnvironmentVariable("GAIA_MEMORY_FIXTURE_API");
        if (uri is not null) Assert.True(Uri.TryCreate(uri, UriKind.Absolute, out var url) && url.IsLoopback);
        using var http = uri is null ? new HttpClient(new MemoryHandler()) : new HttpClient();
        var client = new MemoriesClient(http,new Endpoint(uri ?? "https://memory.test/api/v1"),
            new Token(Environment.GetEnvironmentVariable("GAIA_MEMORY_FIXTURE_TOKEN") ?? "fixture"),new Refresh());
        var pref = await client.GetLearningAsync();
        Assert.True(pref.Enabled && pref.Available);
        var item = (await client.ListLearnedAsync()).Memories.First(i => i.Kind == "procedural" && i.SupersededAt is null);
        Assert.Contains("staging",item.Quote,StringComparison.OrdinalIgnoreCase);
        var receipt = await client.ChangeLearnedAsync(item.Id,new(Pinned:true));
        Assert.Equal(item.Id,receipt.Id);
        if (uri is not null) Assert.Contains((await client.ListLearnedAsync()).Memories,i => i.Id == item.Id && i.Pinned);
    }

    [Fact]
    public async Task FreshChatPreferenceRoundTrip()
    {
        var uri = Environment.GetEnvironmentVariable("GAIA_MEMORY_FIXTURE_API");
        if (uri is not null) Assert.True(Uri.TryCreate(uri, UriKind.Absolute, out var url) && url.IsLoopback);
        using var http = uri is null ? new HttpClient(new MemoryHandler()) : new HttpClient();
        var client = new MemoriesClient(http, new Endpoint(uri ?? "https://memory.test/api/v1"), new Token(Environment.GetEnvironmentVariable("GAIA_MEMORY_FIXTURE_TOKEN") ?? "fixture"), new Refresh());
        var initial = (await client.GetChatDefaultAsync()).Fresh;
        try { Assert.Equal(!initial, (await client.SetChatDefaultAsync(!initial)).Fresh); Assert.Equal(!initial, (await client.GetChatDefaultAsync()).Fresh); }
        finally { await client.SetChatDefaultAsync(initial); }
    }

    [Fact]
    public async Task OrganizeScopes()
    {
        var uri = Environment.GetEnvironmentVariable("GAIA_MEMORY_FIXTURE_API");
        if (uri is not null) Assert.True(Uri.TryCreate(uri, UriKind.Absolute, out var url) && url.IsLoopback);
        if (uri != null && Environment.GetEnvironmentVariable("GAIA_MEMORY_FIXTURE_PROJECT") == null) return;
        var project = Environment.GetEnvironmentVariable("GAIA_MEMORY_FIXTURE_PROJECT") ?? "c8a84dd8-b00a-4888-9f0c-49a34abb6bf9";
        var handler = new ScopeHandler();
        using var http = uri is null ? new HttpClient(handler) : new HttpClient();
        var client = new MemoriesClient(http, new Endpoint(uri ?? "https://memory.test/api/v1"),
            new Token(Environment.GetEnvironmentVariable("GAIA_MEMORY_FIXTURE_TOKEN") ?? "fixture"),new Refresh());
        foreach (var id in new string?[] {null,project}) {
            Assert.True((await client.OrganizeAsync(id)).Queued >= 0);
        }
        if (uri is null) Assert.Equal(new string?[] {null,project},handler.Received);
    }
    private sealed class ScopeHandler : HttpMessageHandler
    {
        public List<string?> Received { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) {
            Assert.Equal(HttpMethod.Post,request.Method);
            Assert.Equal("/api/v1/memories/organize",request.RequestUri!.AbsolutePath);
            var body = await request.Content!.ReadFromJsonAsync<System.Text.Json.JsonElement>(ct);
            Received.Add(body.GetProperty("projectId").GetString());
            return new HttpResponseMessage(HttpStatusCode.Accepted){Content=JsonContent.Create(new {queued=2})};
        }
    }

    private sealed class Endpoint(string uri) : IGaiaEndpointProvider { public string ApiBaseUrl => uri; }
    private sealed class Token(string token) : IGaiaTokenProvider { public string GetAccessToken() => token; }
    private sealed class Refresh : IGaiaAuthRefreshHandler
    {
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
    private sealed class MemoryHandler : HttpMessageHandler
    {
        private bool fresh;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            Assert.Equal("Bearer fixture",request.Headers.Authorization?.ToString());
            object payload;
            if (request.RequestUri!.AbsolutePath == "/api/v1/memories/chat-default") {
                if (request.Method == HttpMethod.Put) fresh = (await request.Content!.ReadFromJsonAsync<FreshChatDefault>(cancellationToken))!.Fresh;
                payload = new { fresh };
            }
            else if (request.RequestUri!.AbsolutePath == "/api/v1/memories/learning") payload = new { enabled=true,available=true };
            else if (request.RequestUri.AbsolutePath == "/api/v1/memories/learned") payload = new { memories=new[]{
                new { id="procedure",kind="procedural",state="verified",quote="Repaired staging.", verification="TLS succeeded.",conversationId="chat",messageId="turn",
                    projectId=(string?)null,observedAt=1L,pinned=false,basis="owner_statement",actions=Array.Empty<object>() } }};
            else {
                Assert.Equal(HttpMethod.Patch,request.Method);
                Assert.Equal("/api/v1/memories/learned/procedure",request.RequestUri.AbsolutePath);
                Assert.Equal("{\"pinned\":true}",await request.Content!.ReadAsStringAsync(cancellationToken));
                payload=new {id="procedure"};
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(payload)};
        }
    }
}
