using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Fact]
    public async Task SavingCheckGroupsRequiresPairingAndOnlySendsIdentifiersAndPreconditions()
    {
        var row = JsonSerializer.Deserialize<CodeSession>(Review, GaiaJson.Options)!;
        var other = row with { Id = "other" };
        var group = new CodeProjects([], [], 8)
        {
            CheckBatch = [new(row.Id, 2, "r2", Guid.NewGuid()), new(other.Id, 2, "r2", Guid.NewGuid())]
        };
        using var peer = new Peer(HttpStatusCode.OK, JsonSerializer.Serialize(group, GaiaJson.Options));
        peer.More.Enqueue(JsonSerializer.Serialize(new CodeProjects([], [], 9), GaiaJson.Options));
        using var http = new HttpClient(peer);
        var assistant = new CodeSessionsClient(http, peer, peer, peer);
        var paired = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => assistant.SaveCheckBatchAsync(7, [row, other]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => assistant.ForgetCheckBatchAsync(7));
        await Assert.ThrowsAsync<ArgumentException>(() => paired.SaveCheckBatchAsync(7, [row, row]));
        await Assert.ThrowsAsync<ArgumentException>(() => paired.SaveCheckBatchAsync(7, [row, other with { QueuedPrompt = "pending" }]));
        Assert.Empty(peer.Requests);
        Assert.Equal(group.CheckBatch, (await paired.SaveCheckBatchAsync(7, [row, other])).CheckBatch);
        Assert.Null((await paired.ForgetCheckBatchAsync(8)).CheckBatch);
        Assert.All(peer.Requests, request => Assert.Equal("/api/v1/code/projects", request.Path));
        using var request = JsonDocument.Parse(peer.Requests[0].Body);
        Assert.Equal("saveCheckBatch", request.RootElement.GetProperty("action").GetString());
        var entries = request.RootElement.GetProperty("reviews");
        Assert.Equal(2, entries.GetArrayLength());
        Assert.Equal(3, entries[0].EnumerateObject().Count());
        Assert.Equal("r2", entries[0].GetProperty("revision").GetString());
        Assert.Equal(2, entries[0].GetProperty("version").GetInt64());
        Assert.Equal("other", entries[1].GetProperty("sessionId").GetString());
        Assert.Contains("forgetCheckBatch", peer.Requests[1].Body);
    }

    [Fact]
    public async Task CheckGroupsRejectMalformedOrMismatchedReceipts()
    {
        var row = JsonSerializer.Deserialize<CodeSession>(Review, GaiaJson.Options)!;
        var one = new CodeLinkedCheck(row.Id, 2, "r2", Guid.NewGuid());
        var two = one with { SessionId = "other", RequestId = Guid.NewGuid() };
        using var peer = new Peer(HttpStatusCode.OK, "{}");
        using var http = new HttpClient(peer);
        var paired = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        await Assert.ThrowsAsync<JsonException>(() => paired.ProjectsAsync());
        foreach (var second in new[] { one, two with { RequestId = one.RequestId }, two with { Revision = "wrong" },
            two with { Version = 0 }, two with { SessionId = "elsewhere" } })
        {
            var saved = new CodeProjects([], [], 3) { CheckBatch = [one, second] };
            peer.More.Enqueue(JsonSerializer.Serialize(saved, GaiaJson.Options));
            await Assert.ThrowsAsync<JsonException>(() => paired.SaveCheckBatchAsync(2, [row, row with { Id = "other" }]));
        }
    }
}
