using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Fact]
    public async Task SessionPermissionsRequireExplicitScopeAndRevokeWithTheCurrentVersion()
    {
        const string withGrants = """
            "version":2,"permissions":{"autoApprove":true,"debug":true}
            """;
        using var peer = new Peer(HttpStatusCode.OK, Review.Replace("\"version\":2", withGrants))
        {
            More = new([Review, Review, Review])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var grants = new CodePermissions(true, true);
        var session = await api.CreateTurnAsync(Guid.NewGuid(), "target", "Inspect", null, default, false, grants, default);
        Assert.Equal(grants, session.Permissions);
        await api.SubmitTurnAsync("abc", Guid.NewGuid(), 2, "Check", null, "attempt", default, false);
        await api.SubmitTurnAsync("abc", Guid.NewGuid(), 2, "Once", null, null, default, true, CodePermissions.Ask, default);
        await api.RevokePermissionsAsync(session);
        var bodies = peer.Requests.Select(request => JsonSerializer.Deserialize<JsonElement>(request.Body)).ToArray();
        Assert.True(bodies[0].GetProperty("permissions").GetProperty("debug").GetBoolean());
        Assert.True(bodies[0].GetProperty("permissions").GetProperty("autoApprove").GetBoolean());
        Assert.False(bodies[0].TryGetProperty("allowDebug", out _));
        Assert.False(bodies[1].TryGetProperty("permissions", out _));
        Assert.True(bodies[2].GetProperty("allowDebug").GetBoolean());
        Assert.False(bodies[2].GetProperty("permissions").GetProperty("debug").GetBoolean());
        Assert.Equal("/api/v1/code/sessions/abc/permissions", peer.Requests[3].Path);
        Assert.Equal(2, bodies[3].GetProperty("version").GetInt32());
        Assert.False(bodies[3].GetProperty("permissions").GetProperty("debug").GetBoolean());
        Assert.False(bodies[3].GetProperty("permissions").GetProperty("autoApprove").GetBoolean());
        await Assert.ThrowsAsync<ArgumentException>(() =>
            api.CreateTurnAsync(Guid.NewGuid(), "target", "Inspect", null, default, true, grants, default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            api.SubmitTurnAsync("abc", Guid.NewGuid(), 2, "Check", null, "attempt", default, false, grants, default));
        Assert.Equal(4, peer.Requests.Count);
    }
}
