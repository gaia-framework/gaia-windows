using System.Net;
using Gaia.Sdk.Core;
using Gaia.Sdk.Protocol;
using Gaia.Sdk.Speech;

namespace Gaia.Sdk.Tests;

public sealed class TranscriptionTests
{
    private sealed class Endpoint : IGaiaEndpointProvider
    {
        public string ApiBaseUrl => "https://example.test/api/v1";
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<string>> send) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            new(HttpStatusCode.OK) { Content = new StringContent(await send(request)) };
    }

    private static readonly UploadFile File = new("speech.wav", () => new ByteArrayContent([1, 2, 3]));

    [Fact]
    public async Task TranscriptionPreservesOptionsAndReadsAnnotatedResults()
    {
        using var http = new HttpClient(new Handler(async request =>
        {
            Assert.EndsWith("/audio/speech/stt/recognize", request.RequestUri!.AbsolutePath);
            var fields = Assert.IsType<MultipartFormDataContent>(request.Content).ToDictionary(p => p.Headers.ContentDisposition!.Name!.Trim('"'));
            Assert.Equal("speech.wav", fields["file"].Headers.ContentDisposition!.FileName!.Trim('"'));
            Assert.Equal("""["en","de"]""", await fields["languages"].ReadAsStringAsync());
            Assert.Equal("[]", await fields["keywords"].ReadAsStringAsync());
            Assert.Equal("false", await fields["diarization"].ReadAsStringAsync());
            Assert.Equal("true", await fields["timestamps"].ReadAsStringAsync());
            Assert.False(fields.ContainsKey("stream"));
            return """{"text":"Hi","segments":[{"id":"s1","text":"Hi","speaker":"Ada"}],"words":[{"text":"Hi","startSeconds":0.25}],"languages":[{"code":"en"}]}""";
        }));
        var result = await new GaiaProtocolClient(http, new Endpoint()).TranscribeAsync(File,
            new(Keywords: [], Languages: ["en", "de"], Diarization: false, Timestamps: true));
        Assert.Equal("Hi", result.Text);
        Assert.Equal("Ada", Assert.Single(result.Segments!).Speaker);
        Assert.Equal(0.25, Assert.Single(result.Words!).StartSeconds);
        Assert.Equal("en", Assert.Single(result.Languages!).Code);
    }

    [Fact]
    public async Task StreamReadsMultilineEventsAcrossBufferBoundariesAndIgnoresExtensions()
    {
        using var http = new HttpClient(new Handler(async request =>
        {
            var form = Assert.IsType<MultipartFormDataContent>(request.Content);
            Assert.Equal("true", await form.Single(p => p.Headers.ContentDisposition!.Name!.Trim('"') == "stream").ReadAsStringAsync());
            return ":" + new string('x', 4094) + "\r\n\r\n"
                + "data: {\"type\":\"transcript.delta\",\r\ndata: \"delta\":\"hi\"}\r\n\r\n"
                + "data: {\"type\":\"future.event\"}\n\n"
                + "data: {\"type\":\"transcript.snapshot\",\"result\":{\"text\":\"hi\"}}\n\n"
                + "data: {\"type\":\"transcript.completed\",\"result\":{\"text\":\"hi!\"}}\n\n";
        }));
        var events = new List<TranscriptEvent>();
        await foreach (var item in new GaiaProtocolClient(http, new Endpoint()).StreamTranscriptionAsync(File)) events.Add(item);
        Assert.Collection(events, e => Assert.Equal("hi", Assert.IsType<TranscriptDelta>(e).Delta),
            e => Assert.Equal("hi", Assert.IsType<TranscriptSnapshot>(e).Result.Text),
            e => Assert.Equal("hi!", Assert.IsType<TranscriptCompleted>(e).Result.Text));
    }

    [Theory]
    [InlineData("failure", "provider unavailable")]
    [InlineData("unfinished", "before completion")]
    [InlineData("oversized", "event limit")]
    public async Task StreamReportsProviderFailuresAndIncompleteOrOversizedEvents(string scenario, string expected)
    {
        string body = scenario switch
        {
            "failure" => "data: {\"type\":\"transcript.failure\",\"message\":\"provider unavailable\"}\n\n",
            "oversized" => new string('x', 1_048_577),
            _ => "data: {\"type\":\"transcript.delta\",\"delta\":\"hi\"}\n\n"
        };
        using var http = new HttpClient(new Handler(_ => Task.FromResult(body)));
        var error = await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var _ in new GaiaProtocolClient(http, new Endpoint()).StreamTranscriptionAsync(File)) { }
        });
        Assert.Contains(expected, error.Message);
    }
}
