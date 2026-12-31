using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    private const string ReasoningCatalog = """
        {"enabled":true,"version":1,"canCreate":true,"canReview":true,"turnModels":true,
         "model":"qa","models":["qa","simple","small"],
         "reasoningEfforts":{"qa":["low","xhigh","low","","invalid label",null],"small":["low"],"other":["high"]}}
        """;

    [Fact]
    public async Task ReasoningRequiresTheExactAdvertisedModelAndLevel()
    {
        using var peer = new Peer(HttpStatusCode.OK, ReasoningCatalog);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var caps = (await api.DiscoverAsync())!;
        Assert.Equal(["low", "xhigh"], caps.EffortsFor("qa"));
        Assert.Empty(caps.EffortsFor("QA"));
        Assert.Empty(caps.EffortsFor("other"));
        Assert.Empty(caps.EffortsFor("simple"));
        Assert.Empty((caps with { ReasoningEfforts = null }).EffortsFor("qa"));
        Assert.Equal(["low"], (caps with { Model = "small", Models = null }).EffortsFor("small"));
        Assert.Throws<ArgumentException>(() => CodeReasoning.Select(caps, "small", "xhigh"));
        var selected = CodeReasoning.Select(caps, "qa", "xhigh");
        await Assert.ThrowsAsync<ArgumentException>(() =>
            api.CreateTurnAsync(Guid.NewGuid(), "target", "Inspect", "small", selected, false));
        Assert.Single(peer.Requests);
    }

    [Fact]
    public async Task ReasoningRoundTripsAndExplicitAutomaticIsDistinctFromOmitted()
    {
        const string withChoice = """
            "version":2,"reasoningEffort":"low","queuedReasoningEffort":"xhigh",
            "history":[{"prompt":"Review","summary":"Done","reasoningEffort":"low"}]
            """;
        using var peer = new Peer(HttpStatusCode.OK, ReasoningCatalog)
        {
            More = new([Review.Replace("\"version\":2", withChoice), Review, Review, Review])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var caps = (await api.DiscoverAsync())!;
        var first = await api.CreateTurnAsync(Guid.NewGuid(), "target", "Review", null,
            CodeReasoning.Select(caps, "qa", "low"), false);
        Assert.Equal("low", first.ReasoningEffort);
        Assert.Equal("low", first.History!.Single().ReasoningEffort);
        Assert.Equal("xhigh", first.QueuedReasoningEffort);
        await api.SubmitTurnAsync("abc", Guid.NewGuid(), 2, "Check",
            new CodeTurnOptions("qa", CodeReasoning.Select(caps, "qa", "xhigh")), "attempt");
        await api.SubmitTurnAsync("abc", Guid.NewGuid(), 3, "Clear", new CodeTurnOptions("qa", CodeReasoning.Automatic));
        await api.ContinueAsync("abc", Guid.NewGuid(), 4, "Inherit");
        var bodies = peer.Requests.Skip(1).Select(request => JsonSerializer.Deserialize<JsonElement>(request.Body)).ToArray();
        Assert.Equal("low", bodies[0].GetProperty("reasoningEffort").GetString());
        Assert.Equal("xhigh", bodies[1].GetProperty("reasoningEffort").GetString());
        Assert.Equal("attempt", bodies[1].GetProperty("attempt").GetString());
        Assert.Equal(JsonValueKind.Null, bodies[2].GetProperty("reasoningEffort").ValueKind);
        Assert.False(bodies[3].TryGetProperty("reasoningEffort", out _));
    }
}
