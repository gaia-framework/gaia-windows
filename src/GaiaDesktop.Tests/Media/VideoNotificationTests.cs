using System.Net;
using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Models.Notifications;
using Gaia.Sdk.Contracts.Services.Common;
using Gaia.Sdk.Media;
using Gaia.Sdk.Notifications;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Services.Notifications;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Services.Authentication;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.ViewModels.Media;
using Stub = GaiaDesktop.Tests.ChatImageDraftSettingsTests.InterfaceStub;

namespace GaiaDesktop.Tests;

public sealed partial class MediaCreationTests
{
    [Theory]
    [InlineData("socket-first", true, "Video saved")]
    [InlineData("receipt-first", true, "Video saved")]
    [InlineData("disconnected", true, "Video saved")]
    [InlineData("lost-reply", true, "Video saved")]
    [InlineData("unconfirmed", true, null)]
    [InlineData("socket-first", false, null)]
    [InlineData("rejected", false, null)]
    [InlineData("rejected", true, "Video saved. The notification could not be delivered.")]
    public async Task VideoRendererMatchesReceiptsAndLiveEvents(string delivery, bool enabled, string? expected)
    {
        var toast = new Toast();
        var alerts = new List<AppNotificationTarget>();
        using var feed = VideoNotificationHttp(enabled);
        var service = VideoNotices(feed, toast, alerts);
        await service.RefreshAsync();
        var notice = new NotificationItem { Id = "receipt", Type = "media.video_saved", SourceType = "media", SourceId = "clip" };
        var requests = new List<string>();
        string? posted = null;
        using var transport = new Handler(async (request, token) =>
        {
            requests.Add(request.RequestUri!.AbsolutePath);
            if (request.RequestUri.AbsolutePath == "/videos")
                return Response("""{"media":[{"id":"clip","type":"video"}],"videos":[]}""");

            posted = await request.Content!.ReadAsStringAsync(token);
            if (delivery is "socket-first" or "lost-reply")
                service.ApplyCreated(notice, false, true, null);
            if (delivery is "lost-reply" or "unconfirmed")
                throw new HttpRequestException("Reply lost.");
            return delivery == "rejected"
                ? Response("{}", HttpStatusCode.BadRequest)
                : Response("""{"id":"receipt","type":"media.video_saved"}""", HttpStatusCode.Created);
        });
        var authority = new Authority();
        using var http = new HttpClient(transport);
        using var renders = new VideoRenderService(new MediaCreationClient(http, authority, authority, authority),
            service, new EventAggregator());
        using var cancel = new CancellationTokenSource();
        var result = await renders.RenderAsync(new("fixture", "private prompt"), cancel);
        if (delivery == "receipt-first")
        {
            await service.RefreshAsync();
            service.ApplyCreated(notice, false, false, null);
        }

        Assert.Equal("clip", Assert.Single(result.Media).Id);
        Assert.Equal(["/videos", "/notifications"], requests);
        Assert.NotNull(posted);
        Assert.DoesNotContain("private", posted, StringComparison.Ordinal);
        Assert.Empty(alerts);
        Assert.Equal(0, renders.Pending);
        if (expected == null)
            Assert.Empty(toast.Messages);
        else
            Assert.Equal(expected, Assert.Single(toast.Messages));
    }

    [Fact]
    public async Task LateReceiptDoesNotReviveAnAlreadyReadVideoAlert()
    {
        var toast = new Toast();
        var alerts = new List<AppNotificationTarget>();
        using var feed = VideoNotificationHttp(true);
        var service = VideoNotices(feed, toast, alerts);
        await service.RefreshAsync();
        service.ApplyCreated(new() { Id = "receipt", Type = "media.video_saved", Read = true }, false, true, null);
        service.PresentVideoResult(new VideoResultAlert(true, "clip"), "receipt");
        Assert.Empty(alerts);
        Assert.Empty(toast.Messages);
    }

    [Theory]
    [InlineData(true, "clip", "Video saved")]
    [InlineData(false, "clip", "Video saved")]
    [InlineData(true, null, "Video generation needs attention")]
    [InlineData(false, null, "Video generation needs attention")]
    public async Task VideoResultAlertsOnlyOncePerIdAndKeepsPreviewsPrivate(bool foreground, string? mediaId, string expected)
    {
        var toast = new Toast();
        var alerts = new List<AppNotificationTarget>();
        using var http = VideoNotificationHttp(true);
        var service = VideoNotices(http, toast, alerts);
        await service.RefreshAsync();
        var notice = new NotificationItem
        {
            Id = "first",
            Type = mediaId == null ? "media.video_failed" : "media.video_saved",
            SourceId = mediaId,
            SourceType = mediaId == null ? null : "media",
            Preview = "private",
            Action = new() { Type = "open_watcher", TargetId = "unrelated" }
        };

        service.ApplyCreated(notice, false, foreground, null);
        service.ApplyCreated(notice, false, !foreground, null);
        service.ApplyCreated(notice, true, foreground, null);
        Assert.Single(service.Notifications);
        Assert.Equal(1, service.UnreadCount);
        if (foreground)
        {
            Assert.Equal(expected, Assert.Single(toast.Messages));
            Assert.Empty(alerts);
        }
        else
        {
            Assert.Equal(new AppNotificationTarget("library", mediaId), Assert.Single(alerts));
            Assert.Empty(toast.Messages);
        }

        service.ApplyCreated(new() { Id = "second", Type = notice.Type }, false, true, null);
        Assert.Equal(2, toast.Messages.Count + alerts.Count);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, false, true)]
    public async Task QuietVideoEventsOnlyUpdateTheFeed(bool enabled, bool replayed, bool read, bool archived)
    {
        var toast = new Toast();
        var alerts = new List<AppNotificationTarget>();
        using var http = VideoNotificationHttp(enabled);
        var service = VideoNotices(http, toast, alerts);
        await service.RefreshAsync();
        service.ApplyCreated(new()
        {
            Id = "notice", Type = "media.video_failed", Read = read, Archived = archived
        }, replayed, true, null);
        Assert.Single(service.Notifications);
        Assert.Empty(toast.Messages);
        Assert.Empty(alerts);
    }

    private static HttpClient VideoNotificationHttp(bool enabled) => new(new Handler((request, _) =>
        Task.FromResult(Response(request.RequestUri!.AbsolutePath switch
        {
            "/notifications/preferences" => JsonSerializer.Serialize(new { categories = new { scheduled_tasks = new { toast = enabled } } }),
            "/notifications/push/config" => """{"windows":{"enabled":false}}""",
            "/notifications" => """{"notifications":[]}""",
            _ => throw new InvalidOperationException()
        }))));

    private static NotificationService VideoNotices(HttpClient http, Toast toast, List<AppNotificationTarget> alerts)
    {
        var desktop = DispatchProxy.Create<IAppNotificationService, Stub>();
        ((Stub)desktop).Handler = (method, args) =>
        {
            if (method.Name == "get_IsWindowActive")
                return true;
            if (method.Name == nameof(IAppNotificationService.ShowNotification))
            {
                Assert.DoesNotContain("private", Assert.IsType<string>(args![1]), StringComparison.Ordinal);
                Assert.True(Assert.IsType<bool>(args[3]));
                alerts.Add(Assert.IsType<AppNotificationTarget>(args[2]));
            }

            return Stub.Empty(method.ReturnType);
        };
        var tokens = DispatchProxy.Create<ITokenStorageService, Stub>();
        ((Stub)tokens).Handler = (_, _) => "fixture";
        var authority = new Authority();
        return new NotificationService(tokens, DispatchProxy.Create<IUserSettingsService, Stub>(), desktop, toast,
            DispatchProxy.Create<IWindowsPushChannelService, Stub>(), new NotificationsClient(http, authority, authority, authority),
            DispatchProxy.Create<ILoggerService, Stub>());
    }
}
