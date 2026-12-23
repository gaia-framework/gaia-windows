using Gaia.Sdk.Core;
using Gaia.Sdk.Workflows;
using Gaia.Sdk.Integrations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Gaia.Sdk.Tests.Workflows;

public sealed class WorkflowsClientTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("project")]
    public async Task ImportIncludesProjectOnlyForScopedDrafts(string? projectId)
    {
        using var http = new HttpClient(new ImportHandler(projectId));
        var client = new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh());
        var bindings = new JsonObject { ["slot-1"] = "team", ["slot-2"] = 5 };
        var draft = projectId == null
            ? await client.ImportTemplateAsync(new(), bindings, CancellationToken.None)
            : await client.ImportTemplateAsync(new(), bindings, projectId, CancellationToken.None);

        Assert.Equal("new", draft.Id);
        Assert.Equal(1, draft.Revision);
    }

    private sealed class ImportHandler(string? projectId) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("/api/v1/workflows/imports", request.RequestUri?.AbsolutePath);
            var body = await request.Content!.ReadFromJsonAsync<JsonObject>(token);
            Assert.Equal(projectId != null, body!.ContainsKey("projectId"));
            Assert.Equal(projectId, body["projectId"]?.GetValue<string>());
            Assert.Equal(5, body["bindings"]!["slot-2"]!.GetValue<int>());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"workflow":{"id":"new","name":"Workflow","revision":1,"status":"active","draft":{}}}""")
            };
        }
    }

    [Fact]
    public async Task StartSendsAnExplicitNullInputWithTheDefaultRuntime()
    {
        using var http = new HttpClient(new NullInputHandler());
        var client = new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh());
        var run = await client.StartAsync("workflow", 1, null, null, "test-start", CancellationToken.None);
        Assert.Equal("run", run.Id);
    }

    private sealed class NullInputHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var body = await request.Content!.ReadFromJsonAsync<JsonObject>(token);
            Assert.NotNull(body);
            Assert.True(body.ContainsKey("input"));
            Assert.Null(body["input"]);
            Assert.False(body.ContainsKey("runtimeProfile"));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"execution":{"id":"run","workflowId":"workflow","version":1,"status":"pending","runtimeProfile":"native","createdAt":"2026-12-07T00:00:00Z","sequence":0}}""")
            };
        }
    }

    [Fact]
    public async Task GithubTriggerPickerReadsBothInstallationShapesAndTheSelectedRepositoryCatalog()
    {
        using var http = new HttpClient(new GithubCatalogHandler());
        var integrations = new IntegrationsClient(http, new Endpoint(), new Token(), new Refresh());
        var installations = await integrations.GetLinkedGithubAppInstallationsAsync();
        Assert.Equal([15L, 22L], installations.Select(item => item.Id));
        var repo = Assert.Single(await integrations.GetGithubAppRepositoriesAsync("15"));
        Assert.Equal("113", repo.Id);
        Assert.Equal("team/project", repo.FullName);
    }

    private sealed class GithubCatalogHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var payload = request.RequestUri!.PathAndQuery switch
            {
                "/api/v1/integrations/github/app/installations?scope=linked" =>
                    """{"installations":[{"id":15,"accountLogin":"team"},{"installationId":"22","accountLogin":"legacy"}]}""",
                "/api/v1/integrations/github/app/installations/15/repositories" =>
                    """{"repositories":[{"id":"113","fullName":"team/project"}]}""",
                _ => throw new InvalidOperationException("Unexpected GitHub catalog route.")
            };
            Assert.NotNull(request.Headers.Authorization);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) });
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConditionalDraftAndExactApprovalHeadersSurviveAuthenticationRefresh(bool save)
    {
        using var handler = new Handler(save);
        using var http = new HttpClient(handler);
        var client = new WorkflowsClient(http, new Endpoint(), new Token(), new Refresh());
        if (save)
        {
            var item = await client.SaveDraftAsync("definition", new JsonObject { ["schemaVersion"] = 1 }, 7, CancellationToken.None);
            Assert.Equal(8, item.Revision);
        }
        else
        {
            var item = await client.DecideToolAsync("operation", true, "hash", "decision-key", CancellationToken.None);
            Assert.Equal("approved", item.Status);
        }
        Assert.Equal(2, handler.Calls);
    }

    private sealed class Handler(bool save) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            Assert.Equal(Calls == 1 ? "old-token" : "new-token", request.Headers.Authorization?.Parameter);
            var data = await request.Content!.ReadFromJsonAsync<JsonObject>(token);
            if (save)
            {
                Assert.Equal("/api/v1/workflows/definition/draft", request.RequestUri?.AbsolutePath);
                Assert.Equal("\"7\"", request.Headers.IfMatch.Single().Tag);
                Assert.Equal(1, data!["schemaVersion"]!.GetValue<int>());
            }
            else
            {
                Assert.Equal("/api/v1/tool-operations/operation/approval/decisions", request.RequestUri?.AbsolutePath);
                Assert.Equal("decision-key", request.Headers.GetValues("Idempotency-Key").Single());
                Assert.Equal("hash", data!["requestHash"]!.ToString());
            }
            var response = save
                ? """{"workflow":{"id":"definition","name":"Flow","revision":8,"draft":{},"status":"active"}}"""
                : """{"approval":{"id":"operation","name":"tool","requestHash":"hash","status":"approved"}}""";
            return new HttpResponseMessage(Calls == 1 ? HttpStatusCode.Unauthorized : HttpStatusCode.OK) { Content = new StringContent(response) };
        }
    }

    private sealed class Endpoint : IGaiaEndpointProvider { public string ApiBaseUrl => "https://gaia.test/api/v1"; }
    private sealed class Token : IGaiaTokenProvider { public string GetAccessToken() => "old-token"; }
    private sealed class Refresh : IGaiaAuthRefreshHandler
    {
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("new-token");
    }
}
