using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Realtime;
using Gaia.Sdk.Voice;

namespace GaiaDesktop.Tests;

public sealed class VoiceSnapshotStreamingTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task LargeSnapshotsParseWithoutBuffering(bool recordings, bool typed)
    {
        var text = new string('x', 120000) + " Montréal 🌦";
        var json = recordings ? JsonSerializer.Serialize(new { status = "partial", recordings = new[] { new { id = "clip", sessionId = "s", status = "partial", timing = text } } }) : JsonSerializer.Serialize(new { session = new { sessionId = "s", conversationId = "c", status = "disconnected" }, entries = new[] { new { text, revision = 4 } } });
        var content = new UnbufferedContent(json);
        using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = content }));

        if (recordings)
            Assert.Equal(text, Assert.Single((await Client(http).GetRecordingsAsync("s")).Recordings).Timing);
        else if (typed)
        {
            var result = await Client(http).GetSessionSnapshotAsync("s");

            Assert.Equal("s", result.Session.GetProperty("sessionId").GetString());
            Assert.Equal(text, Assert.Single(result.Entries).GetProperty("text").GetString());
            Assert.Equal(4, result.Entries[0].GetProperty("revision").GetInt32());
        }
        else
        {
            var result = await Client(http).GetSessionAsync("s");
            VoiceClient.ValidateRecoveryState(result, "s", "c");

            Assert.Equal(text, result.GetProperty("entries")[0].GetProperty("text").GetString());
            Assert.Equal(4, result.GetProperty("entries")[0].GetProperty("revision").GetInt32());
        }

        Assert.True(content.Disposed);
        Assert.True(content.Body.Reads > 1);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task UnauthorizedSnapshotsStillRefresh(bool recordings, bool typed)
    {
        var requests = 0;
        var refresh = new Refresh();
        using var http = new HttpClient(new Handler(request =>
        {
            requests++;

            Assert.Equal(requests == 1 ? "old" : "fresh", request.Headers.Authorization!.Parameter);

            return requests == 1 ? new(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("{}")
            }

            : new(HttpStatusCode.OK)
            {
                Content = new UnbufferedContent(recordings ? "{\"recordings\":[]}" : "{\"session\":{\"sessionId\":\"s\"}}")
            };
        }));

        if (recordings)
            Assert.Empty((await Client(http, refresh).GetRecordingsAsync("s")).Recordings);
        else if (typed)
            Assert.Equal("s", (await Client(http, refresh).GetSessionSnapshotAsync("s")).Session.GetProperty("sessionId").GetString());
        else
            Assert.Equal("s", (await Client(http, refresh).GetSessionAsync("s")).GetProperty("session").GetProperty("sessionId").GetString());

        Assert.Equal(2, requests);
        Assert.Equal(1, refresh.Calls);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task MalformedSnapshotsDisposeTheirResponse(bool recordings, bool typed)
    {
        var content = new UnbufferedContent("{ malformed");
        using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = content }));
        await Assert.ThrowsAsync<JsonException>(async () =>
        {
            if (recordings)
                await Client(http).GetRecordingsAsync("s");
            else if (typed)
                await Client(http).GetSessionSnapshotAsync("s");
            else
                await Client(http).GetSessionAsync("s");
        });

        Assert.True(content.Disposed);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CancellationStopsReadingAndDisposesResponse(bool recordings, bool typed)
    {
        var content = new UnbufferedContent("{}", block: true);
        using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = content }));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(40));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            if (recordings)
                await Client(http).GetRecordingsAsync("s", cancellation.Token);
            else if (typed)
                await Client(http).GetSessionSnapshotAsync("s", cancellation.Token);
            else
                await Client(http).GetSessionAsync("s", cancellation.Token);
        });

        Assert.True(content.Disposed);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task StalledSnapshotBodyRetainsConfiguredHttpTimeout(bool recordings, bool typed)
    {
        var content = new UnbufferedContent("{}", block: true);
        using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = content }))
        {
            Timeout = TimeSpan.FromMilliseconds(80)
        };
        using var caller = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            if (recordings)
                await Client(http).GetRecordingsAsync("s", caller.Token);
            else if (typed)
                await Client(http).GetSessionSnapshotAsync("s", caller.Token);
            else
                await Client(http).GetSessionAsync("s", caller.Token);
        });

        Assert.False(caller.IsCancellationRequested);
        Assert.True(content.Disposed);
    }

    [Fact]
    public async Task TypedHistoryPreservesEveryRecordAndNestedDecisionIdentity()
    {
        var entries = Enumerable.Range(0, 600).Select(index => new { entryId = $"entry-{index}", revision = index, text = new string('x', 250), content = new[] { new { type = "image", mediaId = $"image-{index}" } }, clip = new { status = "partial", revision = index, missingCoverageMs = 200 }, }).ToArray();
        var json = JsonSerializer.Serialize(new { session = new { sessionId = "s", conversationId = "c", epoch = 5 }, entries, tasks = new[] { new { runId = "r", taskRevision = 7, approval = new { id = "exact", argsHash = "hash" } } } });

        Assert.True(Encoding.UTF8.GetByteCount(json) > 85000);

        var content = new UnbufferedContent(json);
        using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = content }));
        var result = await Client(http).GetSessionSnapshotAsync("s");

        Assert.True(content.Disposed);
        Assert.Equal(600, result.Entries.Count);
        Assert.Equal(5, result.Session.GetProperty("epoch").GetInt32());

        for (var index = 0; index < entries.Length; index++)
        {
            var entry = result.Entries[index];

            Assert.Equal($"entry-{index}", entry.GetProperty("entryId").GetString());
            Assert.Equal(index, entry.GetProperty("revision").GetInt32());
            Assert.Equal($"image-{index}", entry.GetProperty("content")[0].GetProperty("mediaId").GetString());
            Assert.Equal("partial", entry.GetProperty("clip").GetProperty("status").GetString());
            Assert.Equal(200, entry.GetProperty("clip").GetProperty("missingCoverageMs").GetInt32());
        }

        var task = Assert.Single(result.Tasks);

        Assert.Equal(7, task.GetProperty("taskRevision").GetInt32());
        Assert.Equal("exact", task.GetProperty("approval").GetProperty("id").GetString());
        Assert.Equal("hash", task.GetProperty("approval").GetProperty("argsHash").GetString());
    }

    [Fact]
    public void SnapshotFallbackDetachesRecordsFromDisposedDocument()
    {
        Gaia.Sdk.Contracts.Dto.Voice.VoiceSessionSnapshotDto snapshot;
        using (var document = JsonDocument.Parse("{\"session\":{\"sessionId\":\"s\"},\"entries\":[{\"entryId\":\"e\"}],\"tasks\":[{\"runId\":\"r\"}]}"))
            snapshot = Gaia.Sdk.Contracts.Dto.Voice.VoiceSessionSnapshotDto.FromJson(document.RootElement);

        Assert.Equal("s", snapshot.Session.GetProperty("sessionId").GetString());
        Assert.Equal("e", Assert.Single(snapshot.Entries).GetProperty("entryId").GetString());
        Assert.Equal("r", Assert.Single(snapshot.Tasks).GetProperty("runId").GetString());
    }

    [Fact]
    public async Task SdkSnapshotPreservesOptionalAuthoritativeTaskNamesAndLegacyFallback()
    {
        var json = "{\"session\":{\"sessionId\":\"s\",\"conversationId\":\"c\"},\"pendingRequests\":[{\"id\":\"request\",\"revision\":4,\"runId\":\"run\",\"displayName\":\"Inspect image\"}]}";
        using var http = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = new UnbufferedContent(json) }));
        var value = await Client(http).GetSessionSnapshotAsync("s");
        var request = Assert.Single(value.PendingRequests);

        Assert.Equal("request", request.Id);
        Assert.Equal(4, request.Revision);
        Assert.Equal("run", request.RunId);
        Assert.Equal("Inspect image", request.DisplayName);

        using var legacy = new HttpClient(new Handler(_ => new(HttpStatusCode.OK) { Content = new UnbufferedContent("{\"session\":{\"sessionId\":\"s\"}}") }));

        Assert.Empty((await Client(legacy).GetSessionSnapshotAsync("s")).PendingRequests);
    }

    private static VoiceClient Client(HttpClient http, Refresh? refresh = null) => new(http, new Endpoint(), new Token(), refresh ?? new Refresh(), DispatchProxy.Create<IRealtimeClient, UnusedLegacy>());

    public class UnusedLegacy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new InvalidOperationException("Snapshots must not enter legacy Realtime.");
    }

    private sealed class Endpoint : IGaiaEndpointProvider
    {
        public string ApiBaseUrl => "https://gaia.test";
    }

    private sealed class Token : IGaiaTokenProvider
    {
        public string? GetAccessToken() => "old";
    }

    private sealed class Refresh : IGaiaAuthRefreshHandler
    {
        public int Calls;

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default)
        {
            Calls++;

            return Task.FromResult<string?>("fresh");
        }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(response(request));
    }

    private sealed class UnbufferedContent : HttpContent
    {
        public FragmentedStream Body;
        public bool Disposed;

        public UnbufferedContent(string json, bool block = false) => Body = new(Encoding.UTF8.GetBytes(json), block);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;

            return false;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => throw new InvalidOperationException("Full-response buffering is not permitted.");

        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(Body);

        protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) => Task.FromResult<Stream>(Body);

        protected override void Dispose(bool disposing)
        {
            Disposed = true;

            if (disposing)
                Body.Dispose();

            base.Dispose(disposing);
        }
    }

    private sealed class FragmentedStream(byte[] bytes, bool block) : MemoryStream(bytes, writable: false)
    {
        public int Reads;

        public override bool CanSeek => false;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reads++;

            if (block)
                await Task.Delay(Timeout.Infinite, cancellationToken);

            return await base.ReadAsync(buffer[..Math.Min(buffer.Length, 257)], cancellationToken);
        }
    }
}
