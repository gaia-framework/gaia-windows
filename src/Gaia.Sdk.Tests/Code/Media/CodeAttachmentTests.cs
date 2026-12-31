using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Theory]
    [InlineData("audio/ogg")]
    [InlineData("audio/webm")]
    public void SharedAudioFormatsRemainVisibleInRestoredConversations(string type)
    {
        var file = new CodeAttachment(Guid.NewGuid(), "recording", type, 1024);
        Assert.True(file.Valid);
        Assert.Equal("audio", file.Kind);
        Assert.False((file with { Size = 32 * 1024 * 1024 + 1 }).Valid);
    }

    [Fact]
    public async Task StreamsBoundedMediaChunksAndChecksTheirReceipts()
    {
        const int limit = 196_608;
        byte[] source = new byte[limit + 3];
        Random.Shared.NextBytes(source);
        var file = new CodeAttachment(Guid.NewGuid(), "screenshot.png", "image/png", source.Length);
        using var peer = new Peer(HttpStatusCode.OK, JsonSerializer.Serialize(new { offset = limit }))
        {
            More = new([
                JsonSerializer.Serialize(new { offset = file.Size, attachment = file }),
                JsonSerializer.Serialize(new { offset = limit, data = source[..limit], done = false }),
                JsonSerializer.Serialize(new { offset = file.Size, data = source[limit..], done = true })
            ])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        using var input = new MemoryStream(source, false);
        await api.UploadAttachmentAsync(file, input);

        var first = JsonSerializer.Deserialize<JsonElement>(peer.Requests[0].Body);
        var last = JsonSerializer.Deserialize<JsonElement>(peer.Requests[1].Body);
        Assert.Equal(file.Id, first.GetProperty("id").GetGuid());
        Assert.Equal(0, first.GetProperty("offset").GetInt32());
        Assert.Equal(limit, last.GetProperty("offset").GetInt32());
        Assert.Equal(source[..limit], first.GetProperty("data").GetBytesFromBase64());
        Assert.Equal(source[limit..], last.GetProperty("data").GetBytesFromBase64());

        using var destination = new MemoryStream();
        await api.DownloadAttachmentAsync("abc", file, destination);
        Assert.Equal(source, destination.ToArray());
        Assert.Equal([
            "/api/v1/code/attachments",
            "/api/v1/code/attachments",
            $"/api/v1/code/sessions/abc/attachments/{file.Id}?offset=0",
            $"/api/v1/code/sessions/abc/attachments/{file.Id}?offset={limit}"
        ], peer.Requests.Select(item => item.Path));
    }

    [Fact]
    public async Task SendsOnlyReferencesOnCreateFollowUpAndQueue()
    {
        var id = Guid.NewGuid();
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        await api.CreateTurnAsync(Guid.NewGuid(), "demo", "inspect", new CodeTurnOptions("m") { AttachmentIds = [id] });
        await api.SubmitTurnAsync("abc", Guid.NewGuid(), 2, "inspect", new CodeTurnOptions("m") { AttachmentIds = [id] });
        await api.SubmitTurnAsync("abc", Guid.NewGuid(), 2, "inspect", new CodeTurnOptions("m") { AttachmentIds = [id] }, "attempt");

        Assert.Equal(["/api/v1/code/sessions", "/api/v1/code/sessions/abc/turns", "/api/v1/code/sessions/abc/queue"],
            peer.Requests.Select(request => request.Path));
        Assert.All(peer.Requests, request =>
        {
            var body = JsonSerializer.Deserialize<JsonElement>(request.Body);
            Assert.Equal(id, Assert.Single(body.GetProperty("attachmentIds").EnumerateArray()).GetGuid());
            Assert.False(body.TryGetProperty("data", out _));
        });

        await api.CreateAsync(Guid.NewGuid(), "demo", "text");
        Assert.DoesNotContain("attachmentIds", peer.Requests.Last().Body);
        await Assert.ThrowsAsync<ArgumentException>(() => api.CreateTurnAsync(Guid.NewGuid(), "demo", "inspect",
            new CodeTurnOptions("m") { AttachmentIds = [id, id] }));
    }

    [Fact]
    public async Task RefusesChangedReceiptsOversizeInputAndUnexpectedPages()
    {
        var file = new CodeAttachment(Guid.NewGuid(), "example.m4a", "audio/mp4", 3);
        using var peer = new Peer(HttpStatusCode.OK,
            JsonSerializer.Serialize(new { offset = 3, attachment = file with { Id = Guid.NewGuid() } }))
        {
            More = new([JsonSerializer.Serialize(new { offset = 3, data = "AQID", done = false })])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        using var input = new MemoryStream([1, 2, 3]);
        await Assert.ThrowsAsync<ArgumentException>(() => api.UploadAttachmentAsync(file with { Size = 40_000_000 }, input));
        await Assert.ThrowsAsync<ArgumentException>(() => api.UploadAttachmentAsync(file with { Name = "../x" }, input));
        await Assert.ThrowsAsync<JsonException>(() => api.UploadAttachmentAsync(file, input));

        using var destination = new MemoryStream();
        await Assert.ThrowsAsync<JsonException>(() => api.DownloadAttachmentAsync("abc", file, destination));
        Assert.Equal(0, destination.Length);
        Assert.Equal(2, peer.Requests.Count);
    }

    [Fact]
    public async Task StopsOnAnAccountChangeBeforeSendingTheNextChunk()
    {
        using var peer = new Peer(HttpStatusCode.OK, """{"offset":196608}""") { SwitchAccount = true };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        using var input = new MemoryStream(new byte[196_609]);
        var file = new CodeAttachment(Guid.NewGuid(), "clip.mp4", "video/mp4", (int)input.Length);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => api.UploadAttachmentAsync(file, input));
        Assert.Single(peer.Requests);
    }
}
