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
    [InlineData("unauthorized", true, "Video saved. The notification could not be delivered.")]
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
            if (delivery == "unauthorized")
                return Response("{}", HttpStatusCode.Unauthorized);

            return delivery == "rejected"
                ? Response("{}", HttpStatusCode.BadRequest)
                : Response("""{"id":"receipt","type":"media.video_saved"}""", HttpStatusCode.Created);
        });
        var authority = new Authority { RefreshResult = null };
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

    [Theory]
    [InlineData("render", 0, 0)]
    [InlineData("renew", 1, 0)]
    [InlineData("same-session", 2, 1)]
    public async Task NotificationPostingStaysOnTheRenderingServer(string switchDuring, int expectedPosts, int expectedAlerts)
    {
        var toast = new Toast();
        using var feed = VideoNotificationHttp(true);
        var service = VideoNotices(feed, toast, []);
        await service.RefreshAsync();

        var authority = new Authority();
        var posts = 0;
        var renders = 0;
        using var http = new HttpClient(new Handler((request, _) =>
        {
            if (request.RequestUri!.AbsolutePath == "/videos")
            {
                renders++;
                if (switchDuring == "render")
                    authority.ApiBaseUrl = "https://other.test";

                return Task.FromResult(Response("""{"media":[{"id":"clip","type":"video"}],"videos":[]}"""));
            }

            posts++;
            if (switchDuring == "renew")
                authority.ApiBaseUrl = "https://other.test";

            return Task.FromResult(posts == 1
                ? Response("{}", HttpStatusCode.Unauthorized)
                : Response("""{"id":"receipt","type":"media.video_saved"}""", HttpStatusCode.Created));
        }));
        using var renderer = new VideoRenderService(new MediaCreationClient(http, authority, authority, authority),
            service, new EventAggregator(), authority, authority);
        using var cancel = new CancellationTokenSource();
        var result = await renderer.RenderAsync(new("fixture", "prompt"), cancel);

        Assert.Equal("clip", Assert.Single(result.Media).Id);
        Assert.Equal(1, renders);
        Assert.Equal(expectedPosts, posts);
        Assert.Equal(expectedAlerts, toast.Messages.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Created)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task SigningOutBeforeTheReceiptSilencesLocalVideoAlerts(HttpStatusCode status)
    {
        var toast = new Toast();
        var alerts = new List<AppNotificationTarget>();
        using var feed = VideoNotificationHttp(true);
        var token = "fixture";
        var service = VideoNotices(feed, toast, alerts, () => token);
        await service.RefreshAsync();

        using var http = new HttpClient(new Handler((request, _) =>
        {
            if (request.RequestUri!.AbsolutePath == "/videos")
                return Task.FromResult(Response("""{"media":[{"id":"clip","type":"video"}],"videos":[]}"""));

            // Local credentials are cleared before the remote revocation and LogoutRequested finish.
            token = string.Empty;
            return Task.FromResult(Response("""{"id":"receipt","type":"media.video_saved"}""", status));
        }));
        var authority = new Authority();
        using var renders = new VideoRenderService(new MediaCreationClient(http, authority, authority, authority),
            service, new EventAggregator());
        using var cancel = new CancellationTokenSource();
        var result = await renders.RenderAsync(new("fixture", "prompt"), cancel);
        service.ApplyCreated(new() { Id = "late", Type = "media.video_failed" }, false, false, null);

        Assert.Equal("clip", Assert.Single(result.Media).Id);
        Assert.Empty(toast.Messages);
        Assert.Empty(alerts);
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

    private static NotificationService VideoNotices(HttpClient http, Toast toast, List<AppNotificationTarget> alerts,
        Func<string>? accessToken = null)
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
        ((Stub)tokens).Handler = (_, _) => accessToken?.Invoke() ?? "fixture";
        var authority = new Authority();
        return new NotificationService(tokens, DispatchProxy.Create<IUserSettingsService, Stub>(), desktop, toast,
            DispatchProxy.Create<IWindowsPushChannelService, Stub>(), new NotificationsClient(http, authority, authority, authority),
            DispatchProxy.Create<ILoggerService, Stub>());
    }
}
