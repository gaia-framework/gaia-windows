using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Contracts.Models.Notifications;
using Gaia.Sdk.Contracts.Services.Common;
using Gaia.Sdk.Notifications;
using GaiaDesktop.Services.Notifications;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Services.Authentication;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.ViewModels.Insights;
using Stub = GaiaDesktop.Tests.ChatImageDraftSettingsTests.InterfaceStub;

namespace GaiaDesktop.Tests.Insights;

public sealed partial class InsightsTests
{
    [Theory]
    [InlineData(null, "toast", 0)]
    [InlineData(PushChannel.Address, "toast", 0)]
    [InlineData(PushChannel.Address, "raw", 0)]
    [InlineData("https://push.test/expired", "toast", 1)]
    [InlineData(PushChannel.Address, "toast", 0, true)]
    public async Task WindowsAdvertisesRawInsightsAndActivityOnceWithoutReplacingAnUnchangedChannel(
        string? previousAddress, string defaultType, int expectedUnregisters, bool previouslyReceivedInsights = false)
    {
        using var api = new Fixture();
        using var server = new NotificationServer { DefaultType = defaultType };
        if (previousAddress != null)
        {
            server.Endpoint = new()
            {
                Provider = "windows_push",
                DeviceId = "desktop",
                Address = previousAddress,
                Metadata = new() { ["platform"] = "winui", ["notificationType"] = defaultType }
            };

            if (previouslyReceivedInsights)
                server.Endpoint.Metadata["insightNotificationType"] = "raw";
        }

        using var http = new HttpClient(server, false);
        var service = CreateNotifications(api, http, new PushChannel());
        await service.RefreshAsync();
        await service.RefreshAsync();

        Assert.Equal(1, server.Registrations);
        Assert.Equal(expectedUnregisters, server.Unregisters);
        var endpoint = Assert.IsType<NotificationPushEndpoint>(server.Endpoint);
        Assert.Equal(PushChannel.Address, endpoint.Address);
        Assert.Equal("desktop", endpoint.DeviceId);
        Assert.Equal("winui", endpoint.Metadata!["platform"]?.ToString());
        Assert.Equal(defaultType, endpoint.Metadata["notificationType"]?.ToString());
        Assert.Equal("raw", endpoint.Metadata["insightNotificationType"]?.ToString());
        Assert.Equal("raw", endpoint.Metadata["activityNotificationType"]?.ToString());
    }

    [Theory]
    [InlineData("toast", null, true, false)]
    [InlineData("raw", null, true, true)]
    [InlineData("toast", null, false, true)]
    [InlineData("toast", "raw", true, true)]
    [InlineData("raw", "toast", true, false)]
    public async Task VideoAlertsDeferToAnOptedInWindowsToastOnRegistrationAndReuse(
        string defaultType, string? subscriptionType, bool push, bool expectLocal)
    {
        using var api = new Fixture();
        using var server = new NotificationServer
        {
            DefaultType = defaultType,
            SubscriptionType = subscriptionType,
            VideoPush = push
        };
        using var http = new HttpClient(server, false);
        var channel = new PushChannel { ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) };
        var service = CreateNotifications(api, http, channel);

        await service.RefreshAsync();
        service.ApplyCreated(new()
        {
            Id = "saved", UserId = "owner", Type = "media.video_saved", SourceType = "media", SourceId = "clip"
        }, false, false, null);
        Assert.Contains(service.Notifications, item => item.Id == "saved");
        Assert.Empty(channel.Banners);
        if (expectLocal)
            Assert.Equal(new AppNotificationTarget("library", "clip"), Assert.Single(channel.Alerts));
        else
            Assert.Empty(channel.Alerts);

        channel.Alerts.Clear();
        await service.RefreshAsync();
        Assert.Equal(1, server.Registrations);
        Assert.Equal(0, server.Unregisters);
        channel.IsWindowActive = true;
        service.ApplyCreated(new() { Id = "failed", UserId = "owner", Type = "media.video_failed" }, false, true, null);
        Assert.Contains(service.Notifications, item => item.Id == "failed");
        Assert.Empty(channel.Alerts);
        if (expectLocal)
            Assert.Equal("Video generation needs attention", Assert.Single(channel.Banners));
        else
            Assert.Empty(channel.Banners);
    }

    [Theory]
    [InlineData("disabled", false)]
    [InlineData("active", true)]
    public async Task DisabledOrExpiredWindowsToastsLeaveVideoAlertsLocal(string status, bool expired)
    {
        using var api = new Fixture();
        using var server = new NotificationServer { VideoPush = true, EndpointStatus = status };
        using var http = new HttpClient(server, false);
        var channel = new PushChannel { ExpiresAt = DateTimeOffset.UtcNow.AddHours(expired ? -1 : 1) };
        var service = CreateNotifications(api, http, channel);

        await service.RefreshAsync();
        service.ApplyCreated(new() { Id = "failed", UserId = "owner", Type = "media.video_failed" }, false, false, null);

        Assert.Equal(1, server.Registrations);
        Assert.Equal(new AppNotificationTarget("library"), Assert.Single(channel.Alerts));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnInconclusivePushRefreshDoesNotDuplicateVideoAlerts(bool endpointFailure)
    {
        using var api = new Fixture();
        using var server = new NotificationServer { VideoPush = true };
        using var http = new HttpClient(server, false);
        var channel = new PushChannel { ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) };
        var service = CreateNotifications(api, http, channel);
        await service.RefreshAsync();

        if (endpointFailure)
        {
            server.BeforeEndpointLookup = () => throw new HttpRequestException("Endpoint lookup failed.");
            await Assert.ThrowsAsync<HttpRequestException>(() => service.RefreshAsync());
        }
        else
        {
            channel.Unavailable = true;
            await service.RefreshAsync();
        }

        service.ApplyCreated(new() { Id = "new", Type = "media.video_failed" }, false, false, null);
        Assert.Empty(channel.Alerts);
        Assert.Equal(1, server.Registrations);
        Assert.Equal(0, server.Unregisters);
    }

    [Fact]
    public async Task OldPreferenceRepliesCannotReplaceTheNewAccountsVideoSettings()
    {
        using var api = new Fixture();
        using var server = new NotificationServer();
        using var http = new HttpClient(server, false);
        var channel = new PushChannel();
        var service = CreateNotifications(api, http, channel);
        await service.RefreshAsync();

        server.BeforePreferenceReply = async () =>
        {
            api.SignOut();
            service.Reset();
            await service.RefreshAsync();
        };
        await service.UpdatePreferencesAsync(new());

        Assert.Equal("owner", service.Preferences?.UserId);
        service.ApplyCreated(new() { Id = "saved", Type = "media.video_saved", UserId = "owner" }, false, false, null);
        Assert.Single(channel.Alerts);
    }

    [Fact]
    public async Task VideoDeliveryIgnoresStaleOwnersAndSignOutBeforeReset()
    {
        using var api = new Fixture();
        using var server = new NotificationServer();
        using var http = new HttpClient(server, false);
        var channel = new PushChannel();
        var service = CreateNotifications(api, http, channel);
        await service.RefreshAsync();
        service.ApplyCreated(new() { Id = "other", UserId = "another", Type = "media.video_failed" }, false, false, null);
        api.SignOut();
        service.ApplyCreated(new() { Id = "late", UserId = "owner", Type = "media.video_failed" }, false, false, null);
        Assert.Empty(channel.Alerts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VideoEventAfterAFeedRefreshRespectsTheExistingReadState(bool read)
    {
        using var api = new Fixture();
        using var server = new NotificationServer();
        server.Notice.Type = "media.video_failed";
        server.Notice.Read = read;
        using var http = new HttpClient(server, false);
        var channel = new PushChannel();
        var service = CreateNotifications(api, http, channel);
        await service.RefreshAsync();
        var live = new NotificationItem { Id = server.Notice.Id, UserId = "owner", Type = server.Notice.Type };
        service.ApplyCreated(live, false, false, null);
        service.ApplyCreated(live, false, false, null);

        Assert.Equal(read, Assert.Single(service.Notifications).Read);
        Assert.Equal(read ? 0 : 1, channel.Alerts.Count);
    }

    [Fact]
    public async Task VideoPushStaysActiveDuringRefreshAndYieldsToLocalAlertsForAnotherChannel()
    {
        using var api = new Fixture();
        using var server = new NotificationServer { VideoPush = true };
        using var http = new HttpClient(server, false);
        var channel = new PushChannel();
        var service = CreateNotifications(api, http, channel);
        await service.RefreshAsync();
        Assert.NotNull(server.Endpoint);
        server.Endpoint.Subscription["channelUri"] = "https://push.test/another-device";
        server.BeforeEndpointLookup = () =>
            service.ApplyCreated(new() { Id = "during", Type = "media.video_failed" }, false, false, null);

        await service.RefreshAsync();
        Assert.Contains(service.Notifications, item => item.Id == "during");
        Assert.Empty(channel.Alerts);
        service.ApplyCreated(new() { Id = "after", Type = "media.video_failed" }, false, false, null);
        Assert.Equal(new AppNotificationTarget("library"), Assert.Single(channel.Alerts));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WindowsVerifiesRawAndLiveDeliveryButOnlyShowsAndConfirmsOnce(bool pushFirst)
    {
        using var server = new NotificationServer();
        using var http = new HttpClient(server, false);
        using var api = PushVerificationApi(server.Notice.Id);
        var channel = new PushChannel();
        var service = CreateNotifications(api, http, channel);

        // A cold activation may arrive before the first feed refresh.
        if (pushFirst)
            await channel.ReceiveAsync(server.Payload);

        service.ApplyCreated(server.Notice, false, false, null);
        await channel.Presented.Task.WaitAsync(TimeSpan.FromSeconds(5));

        if (!pushFirst)
            await channel.ReceiveAsync(server.Payload);

        await channel.VerifiedBoth.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new AppNotificationTarget("insight", "item") { NotificationId = server.Notice.Id },
            Assert.Single(channel.Alerts));
        Assert.Equal(1, api.Writes);
        Assert.Equal(server.Notice.Id, Assert.Single(service.Notifications).Id);
    }

    [Fact]
    public async Task WindowsRejectsAColdPushWhenConsentChangesDuringVerification()
    {
        using var server = new NotificationServer();
        using var http = new HttpClient(server, false);
        using var api = PushVerificationApi(server.Notice.Id);
        var channel = new PushChannel();
        var service = CreateNotifications(api, http, channel);
        api.BeforePreferences = () => service.InvalidateInsights(InsightChange.Preferences);

        await channel.ReceiveAsync(server.Payload);
        Assert.Empty(channel.Alerts);
        Assert.Equal(0, api.Writes);

        // A cancelled check must not mark a subsequent authorized delivery as a duplicate.
        api.BeforePreferences = null;
        await channel.ReceiveAsync(server.Payload);
        Assert.Single(channel.Alerts);
        Assert.Equal(1, api.Writes);
    }

    private static Fixture PushVerificationApi(string id)
    {
        var api = new Fixture
        {
            PushEnabled = true,
            Delivery = new("sent", 1, false, false, false, [], NotificationId: id)
        };
        api.Clock.Advance(TimeSpan.FromHours(12));
        return api;
    }

    [Theory]
    [InlineData("allowed", 1)]
    [InlineData("inbox", 0)]
    [InlineData("read", 0)]
    [InlineData("wrong-owner", 0)]
    [InlineData("reviewed", 0)]
    [InlineData("delayed", 0)]
    [InlineData("edited-settings", 0)]
    [InlineData("account", 0)]
    [InlineData("consent", 0)]
    [InlineData("stale", 0)]
    [InlineData("assistant", 0)]
    [InlineData("project", 0)]
    [InlineData("newer", 0)]
    [InlineData("completion", 0)]
    public async Task OnlyAnAuthorizedRawAssignmentHintCanAlertOnce(string scenario, int expected)
    {
        using var server = new NotificationServer();
        using var http = new HttpClient(server, false);
        using var api = PushVerificationApi(server.Notice.Id);
        var channel = new PushChannel();
        var service = CreateNotifications(api, http, channel);
        var id = Guid.NewGuid().ToString();
        var notice = server.Notice;
        notice.Type = "activity.updated";
        notice.Action = new() { Type = "open_activity", TargetId = id };
        notice.Read = scenario == "read";
        if (scenario == "wrong-owner")
            notice.UserId = "another";
        if (scenario == "stale")
            notice.CreatedAt = DateTimeOffset.UtcNow.AddHours(-1);
        if (scenario == "consent")
            api.BeforePreferences = () => service.InvalidateInsights(InsightChange.Preferences);
        if (scenario == "edited-settings")
            channel.BeforePresentation = service.InvalidateAssignmentAlerts;
        if (scenario == "account")
            channel.BeforePresentation = api.SignOut;

        var eventTime = scenario switch
        {
            "newer" => notice.CreatedAt.AddHours(1),
            "delayed" => notice.CreatedAt.AddMinutes(-2),
            _ => notice.CreatedAt
        };

        server.Assignment = new()
        {
            Id = id, SourceId = id, Source = "delegation", Title = "Private title", Objective = "Private title",
            Permission = "track", Status = scenario == "completion" ? "completed" : "waiting",
            NeedsYou = scenario != "completion", ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
            Events = [new(eventTime, "Private detail")],
            AssistantId = scenario == "assistant" ? Guid.NewGuid().ToString() : null,
            ProjectId = scenario == "project" ? Guid.NewGuid().ToString() : null
        };
        server.Continuity = new(1, DateTimeOffset.UtcNow, [], 0, [], scenario == "inbox" ? "inbox" : "important",
            false, [], [], [], [], scenario switch
            {
                "reviewed" => notice.CreatedAt,
                "delayed" => notice.CreatedAt.AddMinutes(-1),
                _ => null
            });

        service.ApplyCreated(notice, false, false, null);
        Assert.Empty(channel.Alerts);
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            data = new { notificationType = notice.Type, notificationId = notice.Id, url = "/activity/" + Guid.NewGuid() }
        });
        Assert.Null(InsightPush.NotificationId(payload));
        await channel.ReceiveAsync(payload);
        await channel.ReceiveAsync(payload);
        Assert.Equal(expected, channel.Alerts.Count);
        if (expected == 1)
            Assert.Equal(new AppNotificationTarget("activity", id) { NotificationId = notice.Id }, channel.Alerts[0]);
        Assert.Equal(0, api.Writes);
    }

    [Fact]
    public async Task AssignmentSettingsFailuresDoNotDiscardOtherInsightsEditsOrRetryAStaleRevision()
    {
        using var server = new NotificationServer
        {
            Continuity = new(4, DateTimeOffset.UtcNow, [], 0, [], "inbox", false, [], [], [], [])
        };
        using var http = new HttpClient(server, false);
        using var api = new Fixture();
        var vm = new InsightsViewModel(api.Client(), api, api, clock: api.Clock, activity: new ActivityClient(http, api, api, api));
        await vm.LoadAsync(InsightTab.Settings, new(), default);
        var settings = vm.Settings!;
        var original = settings.Assignments!;
        settings.Paused = true;
        server.Continuity = server.Continuity with { Revision = 5 };
        server.Conflict = true;
        await vm.SaveAssignmentSettingsAsync(original, ActivityChange.Settings("all", false), default);
        Assert.Equal(5, settings.Assignments!.Revision);
        Assert.Contains("changed", vm.Message);
        await vm.SaveAssignmentSettingsAsync(original, ActivityChange.Settings("all", false), default);
        Assert.Equal(1, server.Writes);
        Assert.Same(settings, vm.Settings);
        Assert.True(settings.Paused);
        server.Continuity = server.Continuity with { Goals = null! };
        await vm.LoadAsync(InsightTab.Settings, new(), default);
        Assert.NotNull(vm.Settings);
        Assert.Null(vm.Settings.Assignments);
    }

    private static NotificationService CreateNotifications(Fixture api, HttpClient http, PushChannel channel)
    {
        var tokens = DispatchProxy.Create<ITokenStorageService, Stub>();
        ((Stub)tokens).Handler = (method, _) => method.Name == nameof(ITokenStorageService.GetToken)
            ? api.GetAccessToken() : Stub.Empty(method.ReturnType);
        var settings = DispatchProxy.Create<IUserSettingsService, Stub>();
        ((Stub)settings).Handler = (_, _) => "desktop";

        return new NotificationService(tokens, settings, channel, channel,
            channel, new NotificationsClient(http, api, api, api), DispatchProxy.Create<ILoggerService, Stub>(),
            channel, api.Client(), api, api, new ActivityClient(http, api, api, api));
    }

    private sealed class PushChannel : IWindowsPushChannelService, IInsightPushEvents, IActivityPushEvents,
        IAppNotificationService, IInAppNotificationService, IDispatcherService
    {
        public const string Address = "https://push.test/channel";

        public bool IsSupported => true;

        public bool IsWindowActive { get; set; }

        public bool Unavailable { get; set; }

        public DateTimeOffset? ExpiresAt { get; init; }

        public Action? BeforePresentation { get; set; }

        public event Func<string, Task>? InsightReceived;

        public event Func<string, Task>? ActivityReceived;

        public List<AppNotificationTarget?> Alerts { get; } = [];

        public List<string> Banners { get; } = [];

        public void Display(string message, int duration = 3000) => Banners.Add(message);

        public TaskCompletionSource Presented { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource VerifiedBoth { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int verifications;

        public void Initialize() { }

        public Task ActivateAsync(string arguments) => Task.CompletedTask;

        public Task<WindowsPushChannelInfo?> TryCreateChannelAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<WindowsPushChannelInfo?>(Unavailable ? null : new() { Uri = Address, ExpiresAt = ExpiresAt });

        public Task ReceiveAsync(ReadOnlyMemory<byte> payload) =>
            InsightPush.AssignmentNotificationId(payload) is { } id ? ActivityReceived!(id) :
                InsightReceived!(Assert.IsType<string>(InsightPush.NotificationId(payload)));

        public Task RunOnUIThreadAsync(Action action)
        {
            BeforePresentation?.Invoke();
            action();
            if (Interlocked.Increment(ref verifications) == 2)
                VerifiedBoth.TrySetResult();

            return Task.CompletedTask;
        }

        public void ShowNotification(string title, string message, AppNotificationTarget? target = null, bool allowWhenUnfocused = false)
        {
            Alerts.Add(target);
            Presented.TrySetResult();
        }
    }

    private sealed class NotificationServer : HttpMessageHandler
    {
        public string DefaultType { get; init; } = "toast";

        public string? SubscriptionType { get; init; }

        public string EndpointStatus { get; init; } = "active";

        public bool VideoPush { get; init; }

        public Action? BeforeEndpointLookup { get; set; }

        public Func<Task>? BeforePreferenceReply { get; set; }

        public NotificationPushEndpoint? Endpoint { get; set; }

        public Assignment? Assignment { get; set; }

        public ActivityContinuity? Continuity { get; set; }

        public bool Conflict { get; set; }

        public int Writes { get; private set; }

        public int Registrations { get; private set; }

        public int Unregisters { get; private set; }

        public NotificationItem Notice { get; } = new()
        {
            Id = Guid.NewGuid().ToString(),
            UserId = "owner",
            Type = "insight.available",
            CreatedAt = DateTimeOffset.UtcNow,
            Action = new() { Type = "open_insight", TargetId = "item" }
        };

        public byte[] Payload => JsonSerializer.SerializeToUtf8Bytes(new
        {
            data = new { notificationType = "insight.available", notificationId = Notice.Id }
        });

        private async Task<HttpResponseMessage> RegisterEndpointAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Registrations++;
            Endpoint = Assert.IsType<NotificationPushEndpoint>(
                await request.Content!.ReadFromJsonAsync<NotificationPushEndpoint>(cancellationToken));
            Endpoint.Status = EndpointStatus;
            if (SubscriptionType != null)
                Endpoint.Subscription["notificationType"] = SubscriptionType;

            return new(HttpStatusCode.Created) { Content = JsonContent.Create(Endpoint) };
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.Segments[^1];
            if (path == "preferences" && request.Method == HttpMethod.Patch && BeforePreferenceReply != null)
            {
                await BeforePreferenceReply();
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { userId = "previous", categories = new { } }) };
            }

            if (path == "endpoints" && request.Method == HttpMethod.Get)
                BeforeEndpointLookup?.Invoke();
            if (path == "continuity" && request.Method == HttpMethod.Post)
            {
                Writes++;
                if (Conflict)
                    return new(HttpStatusCode.PreconditionFailed);
            }

            if (path == "endpoints" && request.Method == HttpMethod.Post)
                return await RegisterEndpointAsync(request, cancellationToken);

            if (path == "unregister")
            {
                Unregisters++;
                return new(HttpStatusCode.NoContent);
            }

            object result = path switch
            {
                "config" => new
                {
                    supportedProviders = new[] { "windows_push" },
                    windows = new { enabled = true, defaultNotificationType = DefaultType }
                },
                "endpoints" => new { endpoints = Endpoint == null ? Array.Empty<NotificationPushEndpoint>() : [Endpoint] },
                "preferences" => new
                {
                    userId = "owner",
                    categories = new { insights = new { push = true }, scheduled_tasks = new { toast = true, push = VideoPush } }
                },
                "notifications" => new { notifications = new[] { Notice } },
                "continuity" when Continuity != null => Continuity,
                _ when Assignment?.Id == path => Assignment,
                _ => throw new InvalidOperationException(path)
            };
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(result) };
        }
    }
}
