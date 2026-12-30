using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Fact]
    public async Task StartingBranchesAreScopedToOneTargetAndPreserveTheServerLimit()
    {
        using var peer = new Peer(HttpStatusCode.OK,
            """{"defaultBranch":"main","branches":["main","release/one","Release/one"],"truncated":true}""");
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var result = await client.BranchesAsync("demo #2");
        Assert.Equal("main", result.DefaultBranch);
        Assert.Equal(["main", "release/one", "Release/one"], result.Branches);
        Assert.True(result.Truncated);
        await Assert.ThrowsAsync<ArgumentException>(() => client.BranchesAsync("../other"));
        Assert.Equal("/api/v1/code/targets/demo%20%232/branches", Assert.Single(peer.Requests).Path);
    }

    [Fact]
    public async Task OlderServersAndMalformedListsAreDistinguishable()
    {
        using var old = new Peer(HttpStatusCode.NotFound, "{}");
        using var oldHttp = new HttpClient(old);
        var legacy = new CodeSessionsClient(oldHttp, old, old, old);
        var error = await Assert.ThrowsAsync<GaiaApiException>(() => legacy.BranchesAsync("demo"));
        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);

        using var peer = new Peer(HttpStatusCode.OK, """{"defaultBranch":"main","branches":["dev",null]}""");
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        await Assert.ThrowsAsync<JsonException>(() => client.BranchesAsync("demo"));
    }
}
