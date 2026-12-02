using System.Net;
using System.Text.Json;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Services.Media;
using Gaia.Sdk.Contracts.Dto.Media;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Media;

namespace GaiaDesktop.Tests;

public sealed class MediaImageServiceTests
{
    private static (byte[] Bytes, string Mime) Fixture(string format)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "image-fixtures.json")));
        var item = json.RootElement.GetProperty("images").EnumerateArray().Single(image => image.GetProperty("format").GetString() == format);
        return (Convert.FromBase64String(item.GetProperty("base64").GetString()!), item.GetProperty("mime").GetString()!);
    }

    [Theory]
    [InlineData("png", ".png")]
    [InlineData("jpeg", ".jpg")]
    [InlineData("webp", ".webp")]
    public async Task ReturnsOriginalBytesAndMatchingExtensionWithoutDeliveryCredentials(string format, string extension)
    {
        var fixture = Fixture(format);
        var media = new MediaStub { Mime = fixture.Mime };
        using var handler = new DeliveryHandler((request, _) =>
        {
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            Assert.Equal("storage.test", request.RequestUri!.Host);
            return Task.FromResult(Ok(fixture.Bytes));
        });
        using var service = new MediaImageService(media, new EventAggregator(), handler);
        var image = await service.ReadAsync("saved-id");
        Assert.Equal(fixture.Bytes, image.Bytes);
        Assert.Equal(fixture.Mime, image.MimeType);
        Assert.Equal("original" + extension, image.FileName);
        Assert.Equal(1, media.Calls);
    }

    [Fact]
    public async Task ConcurrentReadsCoalesceAndOneCancelledReaderDoesNotCancelTheOther()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var media = new MediaStub();
        using var handler = new DeliveryHandler(async (_, token) => { entered.SetResult(); await finish.Task.WaitAsync(token); return Ok(Fixture("png").Bytes); });
        using var service = new MediaImageService(media, new EventAggregator(), handler);
        using var firstCancellation = new CancellationTokenSource();
        var first = service.ReadAsync("saved-id", firstCancellation.Token);
        await entered.Task;
        var second = service.ReadAsync("saved-id");
        firstCancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        finish.SetResult();
        Assert.Equal(Fixture("png").Bytes, (await second).Bytes);
        Assert.Equal(1, media.Calls);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LastReaderCancellationAndLogoutCancelTheActualDelivery(bool logout)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new DeliveryHandler(async (_, token) =>
        {
            entered.SetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Observe cancellation at the operation itself. A separate registration can be
                // disposed by the delay's continuation before its callback runs (LIFO callbacks).
                cancelled.TrySetResult();
                throw;
            }
            throw new InvalidOperationException("Unreachable");
        });
        var events = new EventAggregator();
        using var service = new MediaImageService(new MediaStub(), events, handler);
        using var cancellation = new CancellationTokenSource();
        var read = service.ReadAsync("saved-id", cancellation.Token);
        await entered.Task;
        if (logout) events.PublishLogoutRequested(new LogoutRequestedEvent()); else cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task ExpiredDeliveryResolvesAtMostTwiceAndNeverRetriesAForbiddenMediaApi(int code)
    {
        var media = new MediaStub();
        using var handler = new DeliveryHandler((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)code)));
        using var service = new MediaImageService(media, new EventAggregator(), handler);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ReadAsync("saved-id"));
        Assert.Equal(2, media.Calls);
        Assert.Equal(2, handler.Calls);
        media.Failure = new HttpRequestException("Forbidden", null, HttpStatusCode.Forbidden);
        await Assert.ThrowsAsync<HttpRequestException>(() => service.ReadAsync("other-id"));
        Assert.Equal(3, media.Calls);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task ExpiredDeliveryRecoversOnceUsingFreshMetadata()
    {
        var media = new MediaStub();
        var calls = 0;
        using var handler = new DeliveryHandler((_, _) => Task.FromResult(++calls == 1 ? new HttpResponseMessage(HttpStatusCode.Forbidden) : Ok(Fixture("png").Bytes)));
        using var service = new MediaImageService(media, new EventAggregator(), handler);
        Assert.Equal(Fixture("png").Bytes, (await service.ReadAsync("saved-id")).Bytes);
        Assert.Equal(2, media.Calls);
    }

    [Theory]
    [InlineData("http://storage.test/private")]
    [InlineData("https://user:password@storage.test/private")]
    [InlineData("file:///C:/private.png")]
    public async Task RejectsUnsafeDeliveryAddressesBeforeNetwork(string address)
    {
        using var handler = new DeliveryHandler((_, _) => throw new InvalidOperationException("Must not send"));
        using var service = new MediaImageService(new MediaStub { Url = address }, new EventAggregator(), handler);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ReadAsync("saved-id"));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ReadLegacyAsync(new Uri(address)));
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("mismatch")]
    [InlineData("html")]
    [InlineData("redirect")]
    [InlineData("oversized-header")]
    [InlineData("oversized-stream")]
    public async Task RejectsMalformedAndOversizedDelivery(string mode)
    {
        using var handler = new DeliveryHandler((_, _) =>
        {
            var response = mode switch
            {
                "redirect" => new HttpResponseMessage(HttpStatusCode.Redirect),
                "html" => Ok("<html>not an image</html>"u8.ToArray()),
                "oversized-stream" => Ok(new byte[MediaImageService.MaximumBytes + 1]),
                _ => Ok(Fixture("png").Bytes),
            };
            if (mode == "oversized-header") response.Content.Headers.ContentLength = MediaImageService.MaximumBytes + 1L;
            if (mode == "oversized-stream") response.Content.Headers.ContentLength = null;
            return Task.FromResult(response);
        });
        using var service = new MediaImageService(new MediaStub { Mime = mode == "mismatch" ? "image/webp" : "image/png" }, new EventAggregator(), handler);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.ReadAsync("saved-id"));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task LegacyImagesUseBoundedDeliveryWithoutInventingAMediaReference()
    {
        var media = new MediaStub { Failure = new InvalidOperationException("No ID lookup for URL-only images") };
        using var handler = new DeliveryHandler((_, _) => Task.FromResult(Ok(Fixture("webp").Bytes)));
        using var service = new MediaImageService(media, new EventAggregator(), handler);
        var result = await service.ReadLegacyAsync(new Uri("https://storage.test/legacy"));
        Assert.Equal("image/webp", result.MimeType);
        Assert.Equal("gaia-image.webp", result.FileName);
        Assert.Equal(0, media.Calls);
    }

    private static HttpResponseMessage Ok(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private sealed class DeliveryHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return send(request, cancellationToken);
        }
    }

    private sealed class MediaStub : IMediaService
    {
        public int Calls { get; private set; }
        public string Mime { get; init; } = "image/png";
        public string Url { get; init; } = "https://storage.test/original";
        public Exception? Failure { get; set; }
        public Task<MediaDto> GetAsync(string id, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Failure != null ? Task.FromException<MediaDto>(Failure) : Task.FromResult(new MediaDto
            { Id = id, Type = "image", MimeType = Mime, FileName = "original.wrong", SignedUrl = Url });
        }
        public Task<MediaListResponseDto> ListAsync(MediaListQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MediaDto> RemoveFromLibraryAsync(string id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteAsync(string id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
