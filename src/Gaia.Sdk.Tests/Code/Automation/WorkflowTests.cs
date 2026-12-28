using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Fact]
    public async Task WorkflowsSendOnlyApprovedReferencesInDependencyOrder()
    {
        var first = new CodeRoutine("a", "First", "remote", "one", "review", "private instructions", "ra");
        var last = first with { Id = "b", Revision = "rb", RequiresPassing = "a" };
        var plan = new CodeWorkflow("current", "running",
            [new("a", "ra", "running", []), new("b", "rb", "waiting", ["a"])]);
        using var peer = new Peer(HttpStatusCode.OK, "{}");
        peer.More.Enqueue(JsonSerializer.Serialize(new { workflow = plan }, GaiaJson.Options));
        peer.More.Enqueue(JsonSerializer.Serialize(new { workflow = plan with { State = "cancelled" } }, GaiaJson.Options));
        using var http = new HttpClient(peer);
        var paired = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        var assistant = new CodeSessionsClient(http, peer, peer, peer);
        await Assert.ThrowsAsync<InvalidOperationException>(() => assistant.WorkflowAsync());
        await Assert.ThrowsAsync<ArgumentException>(() => paired.StartWorkflowAsync(Guid.NewGuid(),
            [new(first, []), new(last, [])]));
        Assert.Empty(peer.Requests);
        Assert.Null(await paired.WorkflowAsync());
        var result = await paired.StartWorkflowAsync(Guid.NewGuid(), [new(first, []), new(last, ["a"])]);
        Assert.Equal("running", result.State);
        Assert.Equal("cancelled", (await paired.CancelWorkflowAsync(result.Id)).State);
        Assert.All(peer.Requests, request => Assert.Equal("/api/v1/code/workflow", request.Path));
        Assert.DoesNotContain("private instructions", peer.Requests[1].Body);
        using var payload = JsonDocument.Parse(peer.Requests[1].Body);
        Assert.Equal("a", payload.RootElement.GetProperty("steps")[1].GetProperty("after")[0].GetString());
        Assert.Equal(3, payload.RootElement.GetProperty("steps")[0].EnumerateObject().Count());
        Assert.Equal("""{"cancel":"current"}""", peer.Requests[2].Body);
    }
}
