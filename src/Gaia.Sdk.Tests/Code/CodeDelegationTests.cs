using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Fact]
    public async Task DelegationIsOptInAndLimitedToSupportedModes()
    {
        var capabilities = new CodeCapabilities(true, 1, true, true, []);
        Assert.False(capabilities.SupportsDelegation("team"));
        capabilities = capabilities with { DelegationModes = ["standard", "unknown"] };
        Assert.True(capabilities.SupportsDelegation("standard"));
        Assert.False(capabilities.SupportsDelegation("team"));
        Assert.False(capabilities.SupportsDelegation("unknown"));
        Assert.False((capabilities with { CanCreate = false }).SupportsDelegation("standard"));

        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        await api.CreateAsync(Guid.NewGuid(), "demo", "inspect");
        Assert.DoesNotContain("delegation", peer.Requests.Last().Body);
        foreach (var mode in new[] { "standard", "team" })
        {
            await api.CreateTurnAsync(Guid.NewGuid(), "demo", "inspect", "m", default, false, null, [], mode, default);
            var body = JsonSerializer.Deserialize<JsonElement>(peer.Requests.Last().Body);
            Assert.Equal(mode, body.GetProperty("delegation").GetString());
            Assert.False(body.TryGetProperty("attachmentIds", out _));
        }

        await Assert.ThrowsAsync<ArgumentException>(() =>
            api.CreateTurnAsync(Guid.NewGuid(), "demo", "inspect", "m", default, false, null, [], "other", default));
        Assert.Equal(3, peer.Requests.Count);
    }
}
