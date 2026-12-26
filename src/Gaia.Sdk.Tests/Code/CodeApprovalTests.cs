using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    private const string PendingApproval = """
        {"id":"abc","title":"Fix time","repository":"Calendar","branch":"develop","host":"Local Docker",
        "model":"qa","state":"running","version":1,"updatedAt":"2026-12-23T12:00:00Z",
        "approval":{"id":"pending","summary":"Verify formatting","createdAt":"2026-12-23T12:00:00Z",
        "tools":[{"name":"check","summary":"Check the code","detail":"dotnet test"},{"name":"read","summary":"Read the result"}]}}
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DecidesOnlyTheDisplayedToolRequest(bool approve)
    {
        using var peer = new Peer(HttpStatusCode.OK, PendingApproval) { More = new([Review]) };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var session = await api.GetAsync("abc");
        Assert.True(session.Approval!.Complete);
        Assert.Equal("dotnet test", session.Approval.Tools[0].Detail);
        var updated = await api.DecideToolApprovalAsync(session, approve);
        Assert.Null(updated.Approval);
        Assert.Equal("/api/v1/code/sessions/abc/approval", peer.Requests[1].Path);
        using var json = JsonDocument.Parse(peer.Requests[1].Body);
        Assert.Equal(2, json.RootElement.EnumerateObject().Count());
        Assert.Equal("pending", json.RootElement.GetProperty("approvalId").GetString());
        Assert.Equal(approve ? "approve" : "reject", json.RootElement.GetProperty("decision").GetString());
    }

    [Fact]
    public async Task RefusesIncompleteToolsAndNeverResendsApprovalOnUnauthorized()
    {
        using var peer = new Peer(HttpStatusCode.Unauthorized, "{}") { RefreshResult = "fixture" };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var session = JsonSerializer.Deserialize<CodeSession>(PendingApproval, GaiaJson.Options)!;
        var missing = session with { Approval = session.Approval! with { Tools = [] } };
        await Assert.ThrowsAsync<ArgumentException>(() => api.DecideToolApprovalAsync(missing, true));
        await Assert.ThrowsAsync<GaiaApiException>(() => api.DecideToolApprovalAsync(session, true));
        Assert.Single(peer.Requests);
    }
}
