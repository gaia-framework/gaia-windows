using Gaia.Sdk.Contracts.Dto.Media;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.ViewModels.Media;

namespace GaiaDesktop.Tests;

public sealed class MediaPlaybackTests
{
    [Fact]
    public async Task OpenAlwaysResolvesFreshDeliveryThroughMediaService()
    {
        var service = new PlaybackMediaService();
        using var model = new MediaPlaybackViewModel(service, "recording-media");
        await model.LoadAsync();
        Assert.Equal("recording-media", service.RequestedId);
        Assert.Equal(1, service.Calls);
        Assert.Equal("https://media.test/recording.mp4", model.Media?.SignedUrl);
        Assert.False(model.HasError);
        Assert.False(model.IsLoading);
    }

    [Fact]
    public async Task DeliveryRecoveryIsBoundedUntilExplicitRetry()
    {
        var service = new PlaybackMediaService();
        using var model = new MediaPlaybackViewModel(service, "recording-media");
        await model.LoadAsync();
        await model.RecoverDeliveryAsync();
        await model.RecoverDeliveryAsync();
        Assert.Equal(2, service.Calls);
        Assert.Null(model.Media);
        Assert.True(model.HasError);
        await model.RetryAsync();
        Assert.Equal(3, service.Calls);
        Assert.NotNull(model.Media);
        Assert.False(model.HasError);
    }

    [Fact]
    public async Task ConcurrentOpenDoesNotDuplicateDeliveryRequest()
    {
        var pending = new TaskCompletionSource<MediaDto>();
        var service = new PlaybackMediaService { Response = pending.Task };
        using var model = new MediaPlaybackViewModel(service, "recording-media");
        var first = model.LoadAsync();
        await model.LoadAsync();
        Assert.Equal(1, service.Calls);
        pending.SetResult(PlaybackMediaService.Video());
        await first;
        Assert.NotNull(model.Media);
    }

    [Fact]
    public async Task CloseCancelsRequestAndIgnoresLateDelivery()
    {
        var pending = new TaskCompletionSource<MediaDto>();
        var service = new PlaybackMediaService { Response = pending.Task };
        var model = new MediaPlaybackViewModel(service, "recording-media");
        var loading = model.LoadAsync();
        model.Dispose();
        Assert.True(service.Token.IsCancellationRequested);
        pending.SetResult(PlaybackMediaService.Video());
        await loading;
        Assert.Null(model.Media);
        await model.RetryAsync();
        Assert.Equal(1, service.Calls);
    }

    [Theory]
    [InlineData("image", "https://media.test/image.jpg")]
    [InlineData("video", "file:///C:/private.mp4")]
    [InlineData("video", "invalid")]
    public async Task UnsupportedDeliveryDoesNotReachPlayer(string type, string url)
    {
        var service = new PlaybackMediaService { Response = Task.FromResult(new MediaDto { Type = type, SignedUrl = url }) };
        using var model = new MediaPlaybackViewModel(service, "media");
        await model.LoadAsync();
        Assert.Null(model.Media);
        Assert.True(model.HasError);
    }

    [Fact]
    public async Task FailedDeliveryIsSafeAndCanBeRetried()
    {
        var service = new PlaybackMediaService { Response = Task.FromException<MediaDto>(new HttpRequestException("signed-url-secret")) };
        using var model = new MediaPlaybackViewModel(service, "media");
        await model.LoadAsync();
        Assert.DoesNotContain("signed-url-secret", model.Error);
        Assert.True(model.HasError);
        service.Response = Task.FromResult(PlaybackMediaService.Video());
        await model.RetryAsync();
        Assert.False(model.HasError);
    }

    private sealed class PlaybackMediaService : IMediaService
    {
        public int Calls { get; private set; }
        public string? RequestedId { get; private set; }
        public CancellationToken Token { get; private set; }
        public Task<MediaDto> Response { get; set; } = Task.FromResult(Video());
        public static MediaDto Video() => new() { Id = "recording-media", Type = "video", SignedUrl = "https://media.test/recording.mp4" };
        public Task<MediaDto> GetAsync(string id, CancellationToken cancellationToken = default)
        {
            Calls++;
            RequestedId = id;
            Token = cancellationToken;
            return Response;
        }
        public Task<MediaListResponseDto> ListAsync(MediaListQuery query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MediaDto> RemoveFromLibraryAsync(string id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteAsync(string id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
