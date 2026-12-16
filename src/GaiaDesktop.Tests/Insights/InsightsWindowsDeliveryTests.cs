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

        server.Assignment = new()
        {
            Id = id, SourceId = id, Source = "delegation", Title = "Private title", Objective = "Private title",
            Permission = "track", Status = scenario == "completion" ? "completed" : "waiting",
            NeedsYou = scenario != "completion", ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
            Events = [new(scenario == "newer" ? notice.CreatedAt.AddHours(1) : notice.CreatedAt, "Private detail")],
            AssistantId = scenario == "assistant" ? Guid.NewGuid().ToString() : null,
            ProjectId = scenario == "project" ? Guid.NewGuid().ToString() : null
        };
        server.Continuity = new(1, DateTimeOffset.UtcNow, [], 0, [], scenario == "inbox" ? "inbox" : "important",
            false, [], [], [], [], scenario == "reviewed" ? notice.CreatedAt : null);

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

    private static NotificationService CreateNotifications(Fixture api, HttpClient http, PushChannel channel)
    {
        var tokens = DispatchProxy.Create<ITokenStorageService, Stub>();
        ((Stub)tokens).Handler = (method, _) => method.Name == nameof(ITokenStorageService.GetToken)
            ? api.GetAccessToken() : Stub.Empty(method.ReturnType);
        var settings = DispatchProxy.Create<IUserSettingsService, Stub>();
        ((Stub)settings).Handler = (_, _) => "desktop";

        return new NotificationService(tokens, settings, channel, DispatchProxy.Create<IInAppNotificationService, Stub>(),
            channel, new NotificationsClient(http, api, api, api), DispatchProxy.Create<ILoggerService, Stub>(),
            channel, api.Client(), api, api, new ActivityClient(http, api, api, api));
    }

    private sealed class PushChannel : IWindowsPushChannelService, IInsightPushEvents, IActivityPushEvents,
        IAppNotificationService, IDispatcherService
    {
        public const string Address = "https://push.test/channel";

        public bool IsSupported => true;

        public bool IsWindowActive => false;

        public event Func<string, Task>? InsightReceived;

        public event Func<string, Task>? ActivityReceived;

        public List<AppNotificationTarget?> Alerts { get; } = [];

        public TaskCompletionSource Presented { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource VerifiedBoth { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int verifications;

        public void Initialize() { }

        public Task ActivateAsync(string arguments) => Task.CompletedTask;

        public Task<WindowsPushChannelInfo?> TryCreateChannelAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<WindowsPushChannelInfo?>(new() { Uri = Address });

        public Task ReceiveAsync(ReadOnlyMemory<byte> payload) =>
            InsightPush.AssignmentNotificationId(payload) is { } id ? ActivityReceived!(id) :
                InsightReceived!(Assert.IsType<string>(InsightPush.NotificationId(payload)));

        public Task RunOnUIThreadAsync(Action action)
        {
            action();
            if (Interlocked.Increment(ref verifications) == 2)
                VerifiedBoth.TrySetResult();

            return Task.CompletedTask;
        }

        public void ShowNotification(string title, string message, AppNotificationTarget? target = null)
        {
            Alerts.Add(target);
            Presented.TrySetResult();
        }
    }

    private sealed class NotificationServer : HttpMessageHandler
    {
        public string DefaultType { get; init; } = "toast";

        public NotificationPushEndpoint? Endpoint { get; set; }

        public Assignment? Assignment { get; set; }

        public ActivityContinuity? Continuity { get; set; }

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

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.Segments[^1];
            if (path == "endpoints" && request.Method == HttpMethod.Post)
            {
                Registrations++;
                Endpoint = await request.Content!.ReadFromJsonAsync<NotificationPushEndpoint>(cancellationToken);
                return new(HttpStatusCode.Created) { Content = JsonContent.Create(Endpoint) };
            }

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
                "preferences" => new { userId = "owner", categories = new { insights = new { push = true } } },
                "notifications" => new { notifications = new[] { Notice } },
                "continuity" when Continuity != null => Continuity,
                _ when Assignment?.Id == path => Assignment,
                _ => throw new InvalidOperationException(path)
            };
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(result) };
        }
    }
}
