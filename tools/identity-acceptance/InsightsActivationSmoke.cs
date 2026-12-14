using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Gaia.Sdk.Contracts.Models.Notifications;
using Gaia.Sdk.Insights;
using Gaia.Sdk.Notifications;
using GaiaDesktop.Services.WinUI.Notification;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Services.Authentication;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.ViewModels.Insights;
using GaiaDesktop.WinUI.Services.Startup;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private static void ConfigureSyntheticActivation(IServiceCollection services, Access access)
    {
        var server = new ActivationServer();
        var transport = new HttpClient(server);
        services.AddSingleton(server);
        services.AddSingleton(new InsightsClient(transport, access, access, access));
        services.AddSingleton<INotificationsClient>(new NotificationsClient(transport, access, access, access));
        var capture = new NotificationCapture();
        services.AddSingleton(capture);
        services.AddSingleton<IWindowManagerService>(capture);
        services.AddSingleton<IInAppNotificationService>(capture);
        services.AddSingleton<IAppNotificationService>(capture);
        services.AddSingleton<AppNotificationService>();
    }

    // Keep OS registration, real toast delivery and foreground changes outside this test.
    private sealed class NotificationCapture : IWindowManagerService, IAppNotificationService, IInAppNotificationService
    {
        public bool IsWindowActive { get; set; }
        public int ForegroundRequests { get; private set; }
        public int Alerts { get; private set; }
        public int InApp { get; private set; }
        public string Payload { get; private set; } = "";
        public void BringToForeground() => ForegroundRequests++;
        public void ToggleCompactOverlayMode() => throw new NotSupportedException();
        public bool IsCompactOverlayMode() => false;
        public void Initialize() => throw new NotSupportedException();
        public Task ActivateAsync(string arguments) => throw new NotSupportedException();

        public void ShowNotification(string title, string message, AppNotificationTarget? target = null)
        {
            Payload = AppNotificationService.BuildNotification(title, message, target).Payload;
            Alerts++;
        }

        public void Display(string message, int duration = 3000)
        {
            if (message == "You have an update to review in Insights.")
                InApp++;
        }
    }

    private sealed class ActivationServer : HttpMessageHandler
    {
        public Action? BeforeItem { get; set; }
        public bool Shadow { get; set; }
        public bool Paused { get; set; }
        public string State { get; set; } = "active";
        public NotificationItem Notice { get; } = new()
        {
            Id = "notice", UserId = "owner", Type = "insight.available", CreatedAt = DateTimeOffset.UtcNow,
            Title = "Private title", Preview = "Private preview",
            Action = new() { Type = "open_insight", TargetId = "observation" }
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Require(request.Method == HttpMethod.Get && request.RequestUri.IsLoopback, "Unexpected network request.");
            var now = DateTimeOffset.UtcNow;
            var settings = new NotificationPreferences { UserId = "owner" };
            settings.Categories["insights"] = new() { Push = true, Toast = true };
            var item = new Insight
            {
                Id = "observation", Title = "Observatory report", Summary = "Check the observation schedule.",
                Why = "The report is due tomorrow.", State = State, Kind = "commitment",
                Revision = 1, Classification = "verified", ExpiresAt = now.AddHours(2),
                CreatedAt = now, VerifiedAt = now,
                Investigation = "The observation schedule also lists the report as due tomorrow.",
                Evidence = [new("Commitment", "I will send the observatory report tomorrow.", now, "learned")]
            };
            if (path.EndsWith("/observation", StringComparison.Ordinal))
                BeforeItem?.Invoke();

            object body = path switch
            {
                "/api/v1/notifications/preferences" => settings,
                "/api/v1/notifications" => new NotificationListResponse { Notifications = [Notice], UnreadCount = 1 },
                "/api/v1/notifications/push/config" => new NotificationPushConfig(),
                "/api/v1/me/insights/status" => new InsightStatus(true, Shadow, true, null, true, true, now)
                    { ReviewEnabled = true, ContinuityEnabled = true },
                "/api/v1/me/insights/continuity" => new InsightContinuity(1, true, true, true, true,
                    [new("goal", "Publish the observatory report", "active",
                        [new("Check the observation schedule", true, ""), new("pr owner/repo#123", false, "Awaiting a review"),
                         new("release owner/repo v1.2.3", false, "Release not found"),
                         new("npm @scope/pkg@1.2.3", true, "Published"),
                         new("consumer owner/app @scope/pkg@1.2.3", false, "Version not verified")], ["observation"]),
                     new("paused", "Monitor the next release", "paused",
                        [new("release owner/repo v1.2.4", false, "Tracking stopped.")], []),
                     new("complete", "Publish the archive", "completed",
                        [new("npm @scope/archive@1.0.0", false, "Tracking stopped.")], [])],
                    [new("signal", "commitment", "You asked to see fewer similar suggestions.", now.AddDays(5))],
                    [new("Upcoming commitments", "The observatory report is due tomorrow.", ["observation"], true)],
                    ["This week you asked for fewer interruptions while preparing reports."]),
                "/api/v1/me/insights/preferences" => new InsightPreferences
                {
                    Enabled = true, Paused = Paused, Toast = true, Push = true, DailyLimit = 3,
                    QuietStart = "00:00", QuietEnd = "00:00", Sources = ["learned", "identity"],
                    Categories = ["commitment", "dependency"],
                    Personalize = true, Investigate = true, ReflectOnFeedback = true
                },
                "/api/v1/me/insights/sources" => new { sources = Array.Empty<InsightSource>() },
                "/api/v1/me/insights" => new InsightPage([item], null),
                "/api/v1/me/insights/observation" => item,
                _ => throw new InvalidOperationException("Unexpected synthetic route: " + path)
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
        }
    }

    private async Task VerifyActivationAsync(INavigationService navigation)
    {
        var services = ServiceHost.Services;
        var feed = services.GetRequiredService<INotificationService>();
        var channel = services.GetRequiredService<IWindowsPushChannelService>();
        var clicks = services.GetRequiredService<AppNotificationService>();
        var server = services.GetRequiredService<ActivationServer>();
        var capture = services.GetRequiredService<NotificationCapture>();
        var token = services.GetRequiredService<ITokenStorageService>();
        var frame = new Frame();
        navigation.MainFrame = frame;
        var surface = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" RequestedTheme="Dark" Background="{ThemeResource SolidBackgroundFillColorBaseBrush}" />
            """);
        surface.Children.Add(frame);
        var window = new Window { Content = surface, Title = "GAIA local notification acceptance" };
        typeof(App).GetProperty(nameof(MainWindow))!.SetValue(null, window);
        window.AppWindow.MoveAndResize(new(-3500, 40, 1300, 860));
        var intent = AppLaunchIntent.FromCommandLineArgs(["----WindowsAppRuntimePushServer:"]);
        Require(intent is { Background: true, Push: true, StartLocalAgent: false }, "A raw push must not open a window or start the agent.");
        Require(AppLaunchIntent.FromArguments("--background --start-local-agent") is { Background: true, Push: false, StartLocalAgent: true },
            "A background agent launch must retain its normal behavior.");
        Require(!AppLaunchIntent.FromArguments("----AppNotificationActivated:").Background, "A toast click must foreground the app.");
        var raw = Encoding.UTF8.GetBytes("""
            {"data":{"notificationType":"insight.available","notificationId":"notice","url":"/insights/other","title":"Untrusted"}}
            """);
        await channel.ReceiveAsync(raw);
        await channel.ReceiveAsync(raw);
        Require(capture.Alerts == 1 && capture.ForegroundRequests == 0 && frame.Content == null, "Expected one background alert.");
        Require(!capture.Payload.Contains("Private") && !capture.Payload.Contains("Untrusted"), "Private or unverified toast text.");
        var click = XElement.Parse(capture.Payload).Attribute("launch")!.Value;
        Require(AppNotificationTarget.Parse(click) == new AppNotificationTarget("insight", "observation") { NotificationId = "notice" },
            "Windows toast should point to the authenticated target.");
        Trace("Cold background hint was verified, deduplicated and built a generic Windows toast without opening the app.");

        window.Activate();
        await clicks.ActivateAsync(click);
        await Until(() => frame.Content is InsightsPage { IsLoaded: true, DataContext: InsightsViewModel { Busy: false, Selected.Data.Id: "observation" } });
        await Shot(surface, "notification-target.png");
        Trace("First click opened the matching detail in a fresh WinUI frame.");

        server.Notice.UserId = "someone-else";
        await clicks.ActivateAsync(click);
        Require(frame.Content is NotificationsPage, "A foreign notice must stay in the bell.");
        server.Notice.UserId = "owner";
        server.State = "dismissed";
        await clicks.ActivateAsync(click);
        Require(frame.Content is NotificationsPage, "A withdrawn item must stay in the bell.");
        server.State = "active";
        var beforeSwitch = frame.Content;
        server.BeforeItem = () => token.SaveToken("changed", DateTime.MaxValue);
        await clicks.ActivateAsync(click);
        Require(frame.Content == beforeSwitch, "A change of account during validation must stop navigation.");
        server.BeforeItem = null;
        token.SaveToken("synthetic", DateTime.MaxValue);
        Trace("Wrong owner, dismissed target and account change during verification were rejected.");

        server.Notice.Action!.TargetId = null;
        await clicks.ActivateAsync((AppNotificationTarget.InsightsInbox with { NotificationId = "notice" }).ToArguments());
        await Until(() => frame.Content is InsightsPage { IsLoaded: true, DataContext: InsightsViewModel { Busy: false, Rows.Count: 1, Selected: null } });
        Trace("Warm digest click opened the inbox without selecting a detail.");
        server.Notice.Action.TargetId = "observation";
        feed.Reset();
        server.Shadow = true;
        await channel.ReceiveAsync(raw);
        server.Shadow = false;
        server.Paused = true;
        await channel.ReceiveAsync(raw);
        server.Paused = false;
        server.BeforeItem = () => ((IInsightUpdates)feed).InvalidateInsights(InsightChange.Withdrawal);
        await channel.ReceiveAsync(raw);
        server.BeforeItem = null;
        Require(capture.Alerts == 1 && feed.Notifications.Count == 0, "A suppressed notice must not be presented.");
        Trace("Preview only, pause and withdrawal while awaiting the API prevented alerts.");
        capture.IsWindowActive = true;
        await channel.ReceiveAsync(raw);
        feed.ApplyCreated(server.Notice, replayed: false, isWindowActive: true, activeConversationId: null);
        await Until(() => capture.InApp == 1);
        feed.ApplyCreated(server.Notice, replayed: true, isWindowActive: true, activeConversationId: null);
        Require(capture.Alerts == 1 && capture.InApp == 1, "Push and live delivery should not double-alert.");
        Trace("Foreground push followed by a live event and replay yielded one in-app toast.");
        await VerifyContinuityExampleAsync(frame, surface);
    }
}
