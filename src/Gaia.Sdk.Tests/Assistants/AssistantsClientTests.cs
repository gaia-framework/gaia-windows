using Gaia.Sdk.Assistants;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Assistants;
using System.Net;

namespace Gaia.Sdk.Tests;

public sealed class AssistantsClientTests
{
    [Fact]
    public async Task CreateAssistantAsyncSendsSelectedToolReferences()
    {
        HttpRequestMessage? captured = null;
        string? body = null;
        var client = CreateClient(new DelegateHandler(async request =>
        {
            captured = request;
            body = await request.Content!.ReadAsStringAsync();
            return AssistantResponse();
        }));

        await client.CreateAssistantAsync(new CreateAssistantParams
        {
            Name = "Researcher",
            Description = "Research assistant",
            Model = "openai/gpt-5.6-terra",
            Instructions = "Research carefully.",
            Tools = [new AssistantToolReference { Name = "get_repo_issues" }],
        });

        Assert.Equal(HttpMethod.Post, captured?.Method);
        Assert.Equal("https://gaia.test/assistants", captured?.RequestUri?.ToString());
        Assert.Contains("\"tools\":[{\"name\":\"get_repo_issues\"}]", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateAssistantAsyncUsesPatchAndCanClearTools()
    {
        HttpRequestMessage? captured = null;
        string? body = null;
        var client = CreateClient(new DelegateHandler(async request =>
        {
            captured = request;
            body = await request.Content!.ReadAsStringAsync();
            return AssistantResponse();
        }));

        await client.UpdateAssistantAsync(
            "fc04a5e6-d475-4771-8ad8-0fe9483e081f",
            new UpdateAssistantParams
            {
                Model = "openai/gpt-5.6-terra",
                Tools = [],
            });

        Assert.Equal(HttpMethod.Patch, captured?.Method);
        Assert.Equal(
            "https://gaia.test/assistants/fc04a5e6-d475-4771-8ad8-0fe9483e081f",
            captured?.RequestUri?.ToString());
        Assert.Contains("\"model\":\"openai/gpt-5.6-terra\"", body, StringComparison.Ordinal);
        Assert.Contains("\"tools\":[]", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"description\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AssistantUpdatesDistinguishOmissionFromAnExplicitReset()
    {
        var bodies = new List<System.Text.Json.Nodes.JsonObject>();
        var client = CreateClient(new DelegateHandler(async request =>
        {
            bodies.Add(System.Text.Json.Nodes.JsonNode.Parse(await request.Content!.ReadAsStringAsync())!.AsObject());
            return AssistantResponse();
        }));

        await client.UpdateAssistantAsync("assistant", new() { Delegation = new(false) });
        await client.UpdateAssistantAsync("assistant", new() { VoiceDelegationMode = null, Tools = null });
        Assert.False(bodies[0].ContainsKey("voiceDelegationMode"));
        Assert.False(bodies[0]["delegation"]!["enabled"]!.GetValue<bool>());
        Assert.True(bodies[1].ContainsKey("voiceDelegationMode"));
        Assert.Null(bodies[1]["voiceDelegationMode"]);
        Assert.False(bodies[0].ContainsKey("tools"));
        Assert.True(bodies[1].ContainsKey("tools"));
        Assert.Null(bodies[1]["tools"]);
    }

    [Fact]
    public async Task ConversationRequestsPreserveProjectInheritanceAndExplicitOverrides()
    {
        var bodies = new List<System.Text.Json.Nodes.JsonObject>();
        using var http = new HttpClient(new DelegateHandler(async request =>
        {
            bodies.Add(System.Text.Json.Nodes.JsonNode.Parse(await request.Content!.ReadAsStringAsync())!.AsObject());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"delegation":{"enabled":true}}""") };
        }));
        var client = new Gaia.Sdk.Conversations.ConversationsClient(http, new Endpoint(), new Token(), new Refresh());

        var result = await client.CreateConversationAsync(new() { Title = "Project chat", ProjectId = "project" });
        await client.CreateConversationAsync(new() { Title = "No assistant", ProjectId = "project", AssistantId = null });
        await client.UpdateConversationAsync(new() { Id = "chat", Title = "Updated" });
        await client.UpdateConversationAsync(new() { Id = "chat", Instructions = null, Delegation = null });
        Assert.True(result?.Delegation?.Enabled);
        Assert.False(bodies[0].ContainsKey("assistantId"));
        Assert.Equal("project", bodies[0]["projectId"]!.GetValue<string>());
        Assert.True(bodies[1].ContainsKey("assistantId"));
        Assert.Null(bodies[1]["assistantId"]);
        Assert.Single(bodies[2]);
        Assert.True(bodies[3].ContainsKey("instructions"));
        Assert.True(bodies[3].ContainsKey("delegation"));
        Assert.Null(bodies[3]["instructions"]);
        Assert.Null(bodies[3]["delegation"]);
    }

    private static AssistantsClient CreateClient(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new Endpoint(), new Token(), new Refresh());

    private static HttpResponseMessage AssistantResponse() =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "{\"id\":\"fc04a5e6-d475-4771-8ad8-0fe9483e081f\",\"name\":\"Researcher\",\"description\":\"\",\"model\":\"openai/gpt-5.6-terra\",\"instructions\":\"Research carefully.\",\"tools\":[]}"),
        };

    private sealed class Endpoint : IGaiaEndpointProvider
    {
        public string ApiBaseUrl => "https://gaia.test";
    }

    private sealed class Token : IGaiaTokenProvider
    {
        public string? GetAccessToken() => "token";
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
