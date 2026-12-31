using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using System.Net;
using System.Text.Json;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Theory]
    [InlineData("start_code_task", "Start coding task")]
    [InlineData("continue_code_task", "Continue coding task")]
    [InlineData("stop_code_task", "Stop coding task")]
    public void ChatLabelsDistinguishAutomaticActionsWithoutChangingTheFunction(string function, string label)
    {
        var tool = new Gaia.Sdk.Contracts.Dto.Chat.MessageContentItem { ToolId = "gaiaCodeChat", FunctionName = function };
        Assert.Equal(label, tool.ToolDisplayName);
        tool.FunctionName += "_automatic";
        Assert.Equal(label + " · Automatic", tool.ToolDisplayName);
        Assert.Equal(function + "_automatic", tool.FunctionName);
    }

    [Fact]
    public async Task ConversationFilterIsAppliedToEveryPageAndTheResponse()
    {
        var row = new CodeSession("a", "Test", "Repo", "main", "local", "m", "review", 2, DateTimeOffset.UtcNow)
        {
            Origin = "a&b", DraftId = new string('1', 64)
        };
        var first = new CodeSessionList([row, row with { Id = "b", Origin = null }], "next&3");
        var second = new CodeSessionList([row with { Origin = "other", Version = 99 }, row with { Version = 3 }]);
        using var peer = new Peer(HttpStatusCode.OK, JsonSerializer.Serialize(first, GaiaJson.Options))
        {
            More = new Queue<string>([JsonSerializer.Serialize(second, GaiaJson.Options)])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var session = Assert.Single(await api.ListConversationAsync("a&b"));
        Assert.Equal(row with { Version = 3 }, session);
        Assert.Equal("/api/v1/code/sessions?origin=a%26b", peer.Requests[0].Path);
        Assert.Equal("/api/v1/code/sessions?origin=a%26b&cursor=next%263", peer.Requests[1].Path);
    }

    [Theory]
    [InlineData("{\"sessions\":null}")]
    [InlineData("{\"sessions\":[null]}")]
    [InlineData("{\"sessions\":[{\"id\":\"a\",\"version\":0,\"origin\":\"other\"}]}")]
    public async Task ConversationFilterDoesNotHideInvalidPages(string page)
    {
        using var peer = new Peer(HttpStatusCode.OK, page);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        await Assert.ThrowsAsync<JsonException>(() => api.ListConversationAsync("chat"));
        Assert.Single(peer.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConversationStartsIncludeOnlyTheSelectedRepositoryAndUseSharedDraftIdentity(bool reviewed)
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var id = Guid.NewGuid();
        var draft = reviewed ? new string('a', 64) : null;
        await api.CreateConversationTaskAsync(id, "chat", "selected", "check dates", "specific", draft);
        var request = Assert.Single(peer.Requests);
        Assert.Equal("/api/v1/code/sessions", request.Path);
        var payload = JsonSerializer.Deserialize<JsonElement>(request.Body);
        Assert.Equal(reviewed ? "draft-" + draft : id.ToString(), payload.GetProperty("requestId").GetString());
        Assert.Equal("selected", payload.GetProperty("targetId").GetString());
        Assert.Equal("specific", payload.GetProperty("model").GetString());
        Assert.Equal("check dates", payload.GetProperty("prompt").GetString());
        Assert.Equal("chat", payload.GetProperty("origin").GetString());
        Assert.Empty(payload.GetProperty("additionalTargetIds").EnumerateArray());
        Assert.Equal(6, payload.EnumerateObject().Count());
    }

    [Fact]
    public async Task RejectsBlankOriginsAndMalformedDraftIdsBeforeTransport()
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        await Assert.ThrowsAsync<ArgumentException>(() => api.ListConversationAsync(" "));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            api.CreateConversationTaskAsync(Guid.NewGuid(), "chat", "target", "go", draftId: new string('A', 64)));
        Assert.Empty(peer.Requests);
    }
}
