using Gaia.Sdk.Core;
using Gaia.Sdk.Speech;
using Gaia.Sdk.Models;
using Gaia.Sdk.Contracts.Dto;
using GaiaDesktop.Shared.Services.Audio;
using System.Net;
using System.Net.Http.Headers;

namespace GaiaDesktop.Tests;

public sealed class SpeechClientTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SynthesizeAsync_BoundsKnownAndUnknownLengthBeforeBuffering(bool declaredLength)
    {
        using var source = new TrackedSpeechStream(new byte[32 * 1024 * 1024 + 1]);
        var content = new StreamContent(source);
        if (declaredLength) content.Headers.ContentLength = source.Length;
        var client = CreateClient(new DelegateHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.SynthesizeAsync(new() { Text = "fixture" }));
        Assert.Equal(declaredLength ? 0 : 32 * 1024 * 1024 + 1, source.BytesRead);
        Assert.True(source.Disposed);
    }

    [Fact]
    public async Task SynthesizeAsync_ClosesResponseWhenCancelledDuringRead()
    {
        using var cancellation = new CancellationTokenSource();
        using var source = new TrackedSpeechStream([1, 2, 3]) { BeforeRead = cancellation.Cancel };
        var client = CreateClient(new DelegateHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(source) })));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SynthesizeAsync(
            new() { Text = "fixture" }, cancellation.Token));
        Assert.True(source.Disposed);
    }

    [Fact]
    public async Task SynthesizeAsync_RejectsEmptyAudio()
    {
        var client = CreateClient(new DelegateHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) })));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.SynthesizeAsync(new() { Text = "fixture" }));
    }

    private sealed class TrackedSpeechStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
        public int BytesRead { get; private set; }
        public bool Disposed { get; private set; }
        public Action? BeforeRead { get; init; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            BeforeRead?.Invoke();
            var count = await base.ReadAsync(buffer, cancellationToken);
            BytesRead += count;
            return count;
        }
        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    [Theory]
    [InlineData("{\"models\":null}")]
    [InlineData("{}")]
    public async Task SpeechDiscovery_ToleratesMissingOrNullModelLists(string json)
    {
        using var http = new HttpClient(new DelegateHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) })));
        var client = new ModelsClient(http, new Endpoint(), new Token(), new Refresh());
        Assert.Empty(await client.GetSpeechModelsAsync());
    }

    [Fact]
    public async Task SpeechDiscovery_ExcludesUnrelatedCatalogTypes()
    {
        using var http = new HttpClient(new DelegateHandler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
                {"models":[{"id":"google/model","type":"text_to_speech"},{"id":"chat","type":"llm"}]}
                """) })));
        var client = new ModelsClient(http, new Endpoint(), new Token(), new Refresh());
        Assert.Equal("google/model", Assert.Single(await client.GetSpeechModelsAsync()).Id);
    }

    [Theory]
    [InlineData("google/gemini-3.8-flash-lite-tts")]
    [InlineData("google/gemini-3.8-flash-tts")]
    public async Task SynthesizeAsync_PreservesExplicitGoogleModelAndInstructions(string model)
    {
        string? body = null;
        var client = CreateClient(new DelegateHandler(async request =>
        {
            body = await request.Content!.ReadAsStringAsync();
            var content = new ByteArrayContent([1, 2]);
            content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }));
        await using var result = await client.SynthesizeAsync(new SpeechSynthesisRequestDto
        {
            Text = "Hello", Platform = "google", VoiceName = "Kore", Model = model, Instructions = "calm",
        });
        Assert.Contains(model, body);
        Assert.Contains("\"instructions\":\"calm\"", body);
        Assert.Equal("audio/wav", result.ContentType);
    }
    [Fact]
    public async Task RecognizeAsync_SendsAuthenticatedMultipartAndReturnsText()
    {
        HttpRequestMessage? captured = null;
        string? body = null;
        var handler = new DelegateHandler(async request =>
        {
            captured = request;
            body = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"text\":\"  hello world  \"}"),
            };
        });
        var client = CreateClient(handler);

        var result = await client.RecognizeAsync([1, 2, 3], "recording.mp3", "openai", "whisper-1");

        Assert.Equal("hello world", result);
        Assert.Equal("https://gaia.test/audio/speech/stt/recognize", captured!.RequestUri!.ToString());
        Assert.Equal(new AuthenticationHeaderValue("Bearer", "token"), captured.Headers.Authorization);
        Assert.Equal("multipart", captured.Content!.Headers.ContentType!.MediaType!.Split('/')[0]);
        Assert.Contains("recording.mp3", body);
        Assert.Contains("openai", body);
        Assert.Contains("whisper-1", body);
    }

    [Fact]
    public async Task RecognizeAsync_RejectsEmptyRecordingBeforeNetworkCall()
    {
        var calls = 0;
        var client = CreateClient(new DelegateHandler(request =>
        {
            calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }));

        await Assert.ThrowsAsync<ArgumentException>(() => client.RecognizeAsync([]));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task RecognizeAsync_PropagatesBackendFailure()
    {
        var client = CreateClient(new DelegateHandler(request => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("{\"message\":\"unsupported audio\",\"code\":\"invalid_audio\"}"),
            })));

        var error = await Assert.ThrowsAsync<GaiaApiException>(() => client.RecognizeAsync([1]));
        Assert.Equal("invalid_audio", error.Code);
    }

    [Fact]
    public async Task SynthesizeAsync_SendsBackendRequestAndReturnsAudio()
    {
        string? body = null;
        var client = CreateClient(new DelegateHandler(async request =>
        {
            body = await request.Content!.ReadAsStringAsync();
            var content = new ByteArrayContent([4, 5, 6]);
            content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = content,
            };
        }));

        await using var audio = await client.SynthesizeAsync(new SpeechSynthesisRequestDto
        {
            Text = "hello",
            VoiceName = "marin",
            Platform = "openai",
        });
        using var result = new MemoryStream();
        await audio.Content.CopyToAsync(result);

        Assert.Equal([4, 5, 6], result.ToArray());
        Assert.Equal("audio/wav", audio.ContentType);
        Assert.Contains("\"text\":\"hello\"", body);
        Assert.Contains("\"voiceName\":\"marin\"", body);
        Assert.DoesNotContain("\"model\"", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0, 0, 0, 0, (byte)'W', (byte)'A', (byte)'V', (byte)'E' }, "audio/mpeg", "audio/wav")]
    [InlineData(new byte[] { (byte)'I', (byte)'D', (byte)'3', 4 }, "audio/wav", "audio/mpeg")]
    [InlineData(new byte[] { (byte)'O', (byte)'g', (byte)'g', (byte)'S' }, null, "audio/ogg")]
    [InlineData(new byte[] { 1, 2, 3, 4 }, "audio/flac; charset=binary", "audio/flac")]
    [InlineData(new byte[] { 0xFF, 0xFB, 0x90, 0x64 }, null, "audio/mpeg")]
    [InlineData(new byte[] { 1, 2, 3, 4 }, null, "application/octet-stream")]
    public void AudioContentTypeDetector_PrefersAudioSignatureAndNormalizesFallback(
        byte[] content,
        string? declaredContentType,
        string expected)
    {
        Assert.Equal(expected, AudioContentTypeDetector.Resolve(content, declaredContentType));
    }

    private static SpeechClient CreateClient(HttpMessageHandler handler) =>
        new(new HttpClient(handler), new Endpoint(), new Token(), new Refresh());

    private sealed class Endpoint : IGaiaEndpointProvider
    {
        public string ApiBaseUrl => "https://gaia.test";
    }

    private sealed class Token : IGaiaTokenProvider
    {
        public string? GetAccessToken() => "token";
    }

    private sealed class Refresh : IGaiaAuthRefreshHandler
    {
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>("refreshed-token");
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            callback(request);
    }
}
