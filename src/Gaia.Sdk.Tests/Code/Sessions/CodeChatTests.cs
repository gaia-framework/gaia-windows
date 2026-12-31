using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Theory]
    [InlineData("gaia-code://other/id")]
    [InlineData("gaia-code://session/id/next")]
    [InlineData("gaia-code://session/../id")]
    [InlineData("gaia-code://session/")]
    [InlineData("gaia-code://session/id?key")]
    [InlineData("gaia-code://session/id#")]
    [InlineData("gaia-code://user@session/id")]
    [InlineData("gaia-code://session:22/id")]
    [InlineData("gaia-code://session/A%2FB")]
    [InlineData("gaia-code://session/AＢ")]
    [InlineData("gaia-code://session/A ")]
    public void NativeLinksRejectEverythingButOpaqueIds(string input) =>
        Assert.Null(CodeSessionLinks.ParseNative(input));

    [Theory]
    [InlineData("http://code.example.org")]
    [InlineData("https://code.example.org/#")]
    [InlineData("https://code.example.org:443/path/..")]
    [InlineData("https://code.example.org?x=1")]
    [InlineData("https://user@code.example.org")]
    [InlineData("https://code.example.org/api")]
    [InlineData(null)]
    public void RejectWebOriginWithExtraData(string? input) => Assert.Null(CodeSessionLinks.Web(input, "abc"));

    [Fact]
    public void LinksCarryOnlyTheSessionId()
    {
        var id = "aB_7-" + new string('x', 123);
        Assert.Equal(id, CodeSessionLinks.ParseNative(CodeSessionLinks.Native(id)!.OriginalString));
        Assert.Equal($"https://code.example.org:8888/?session={id}", CodeSessionLinks.Web("https://code.example.org:8888/", id)!.AbsoluteUri);
        Assert.Null(CodeSessionLinks.Native(id + "x"));
        Assert.Null(CodeSessionLinks.Web("https://code.example.org", "abc&t"));
    }

    [Fact]
    public async Task OptionalChatAndScopedAttachRequireExplicitPermission()
    {
        var local = new CodeTarget("calendar", "Calendar", "main", "Studio", Local: true)
            { AccessModes = ["read"] };
        var access = new CodeCapabilities(true, 1, true, true, [local]) { CustomBranches = true };
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.StartChatAsync(access, Guid.NewGuid(), "Plan"));
        access = access with { RepositoryOptional = true };
        var done = await client.StartChatAsync(access, Guid.NewGuid(), "Plan");
        var chat = done with { ChatOnly = true, Review = null, TargetId = "@chat" };
        var choice = new CodeRepositorySelection("calendar", "feature/weekly", new("read", "develop"), new string('a', 40));
        Task<CodeSession> Attach(CodeSession session, CodeRepositorySelection target) =>
            client.AttachRepositoryAsync(access, session, Guid.NewGuid(), target, "Apply");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Attach(done, choice));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Attach(chat with { State = "running" }, choice));
        await Assert.ThrowsAsync<ArgumentException>(() => Attach(chat, choice with { TargetId = "other" }));
        await Assert.ThrowsAsync<ArgumentException>(() => Attach(chat, choice with { Checkout = new("full") }));
        await Assert.ThrowsAsync<ArgumentException>(() => Attach(chat, choice with { ExpectedBase = "short" }));
        await Attach(chat, choice);
        Assert.Equal(2, peer.Requests.Count);
        Assert.DoesNotContain("targetId", peer.Requests[0].Body);
        Assert.Equal("/api/v1/code/sessions/abc/turns", peer.Requests[1].Path);
        using var write = JsonDocument.Parse(peer.Requests[1].Body);
        Assert.Equal("calendar", write.RootElement.GetProperty("targetId").GetString());
        Assert.Equal("develop", write.RootElement.GetProperty("baseBranch").GetString());
        Assert.Equal(choice.ExpectedBase, write.RootElement.GetProperty("expectedBase").GetString());
        Assert.Equal("read", write.RootElement.GetProperty("accessMode").GetString());
    }
}
