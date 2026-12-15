using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.ViewModels.Insights;

namespace GaiaDesktop.Tests.Insights;

public sealed partial class InsightsTests
{
    [Theory]
    [InlineData("create_reminder", "commitmentMemoryId", "\n\n")]
    [InlineData("create_watcher", "commitmentMemoryId", "\r\n\r\n")]
    [InlineData("create_workflow_draft", "procedureMemoryId", "\n\n")]
    public void LinkedApprovalKeepsProseAndExactParameters(string action, string key, string separator)
    {
        const string terms = "Review this action.\n\nFinal approval required. Provider charges may apply.";
        var json = "{\n  \"" + key + "\": \"reference\", \"data\": {\"text\":\"café\"}\n}\n";
        var details = new InsightAction(action).ApprovalDetails(terms + separator + json);

        Assert.Equal(terms, details.Description);
        Assert.Equal(json, details.Parameters);
    }

    [Theory]
    [InlineData("create_reminder", "Reminder in one hour.")]
    [InlineData("create_reminder", "Reminder.\n\n{\"commitmentMemoryId\":\"reference\"")]
    [InlineData("create_reminder", "Reminder.\n\n{\"commitmentMemoryId\":\"reference\"}\n\nMore terms.")]
    [InlineData("create_reminder", "Reminder.\n\n{\"other\":\"unknown\"}")]
    [InlineData("create_watcher", "Watcher.\n\n{\"commitmentMemoryId\":false}")]
    [InlineData("create_workflow_draft", "\n\n{\"procedureMemoryId\":\"reference\"}")]
    [InlineData("draft", "Draft.\n\n{\"commitmentMemoryId\":\"reference\"}")]
    public void OtherApprovalFormatsRemainFullyVisible(string action, string text)
    {
        var details = new InsightAction(action).ApprovalDetails(text);

        Assert.Equal(text, details.Description);
        Assert.Null(details.Parameters);
    }

    [Fact]
    public void SourceSummaryTracksExplicitGrantsAndTopicsIndependentlyOfDestinations()
    {
        var settings = new InsightSettings(new InsightPreferences { Categories = ["commitment"] },
            [new("project:p", "Work", "project", ""), new("memory", "Memory", "memory", ""),
             new("calendar:c", "Calendar", "calendar", "")], true);
        Assert.Single(settings.Destinations).Selected = true;
        Assert.Contains("No sources", settings.SelectionSummary, StringComparison.Ordinal);
        Assert.Single(settings.SourceOptions).Selected = true;
        Assert.Equal("1 source · 1 topic selected", settings.SelectionSummary);
        Assert.Single(settings.Integrations).Selected = true;
        Assert.Equal("2 sources · 1 topic selected", settings.SelectionSummary);
        settings.Categories.First(option => option.Id == "commitment").Selected = false;
        Assert.Contains("No topics", settings.SelectionSummary, StringComparison.Ordinal);
        Assert.False(settings.ToRequest().Enabled);
    }

    [Fact]
    public void PersonalizationAndIdentityAccessMustBeGrantedSeparately()
    {
        var settings = new InsightSettings(new InsightPreferences
        {
            Enabled = true, Shadow = false, ReflectOnFeedback = false, RespectAvailability = false
        }, [new("identity", "Identity", "identity", ""), new("calendar:example", "Example", "calendar", "")], true);
        Assert.Empty(settings.ToRequest().Sources);
        Assert.False(settings.CanReflect);
        settings.Personalize = true;
        Assert.False(settings.CanReflect);
        var identity = Assert.Single(settings.SourceOptions);
        identity.Selected = true;
        Assert.True(settings.CanReflect);
        Assert.False(settings.ReflectOnFeedback);
        settings.ReflectOnFeedback = true;
        settings.RespectAvailability = true;
        settings.Shadow = true;
        var saved = settings.ToRequest();
        Assert.Equal(["identity"], saved.Sources);
        Assert.True(saved.ReflectOnFeedback);
        Assert.True(saved.RespectAvailability);
        Assert.True(saved.Shadow);
        Assert.False(saved.Toast || saved.Push || saved.Voice);
        var integration = Assert.Single(settings.Integrations);
        Assert.False(integration.Selected);
        integration.Selected = true;
        identity.Selected = false;
        Assert.False(settings.ReflectOnFeedback);
        Assert.Equal(["calendar:example"], settings.ToRequest().Sources);
        identity.Selected = true;
        Assert.False(settings.ReflectOnFeedback);
        settings.ReflectOnFeedback = true;
        settings.Personalize = false;
        Assert.False(settings.ToRequest().ReflectOnFeedback);
        var legacy = new InsightSettings(new InsightPreferences(), [], true);
        Assert.False(legacy.HasAvailability || legacy.HasShadow || legacy.HasFocus || legacy.HasReflections);
        Assert.Null(legacy.ToRequest().ReflectOnFeedback);
        Assert.False(legacy.ToRequest().HasFocusUntil);
    }

    [Fact]
    public void DisconnectedIntegrationsCanBeRevokedWithoutGrantingAccess()
    {
        var original = new InsightPreferences { Enabled = true, Sources = ["github:old", "mail:offline"] };
        var draft = new InsightSettings(original, [
            new("github:old", "Repository", "unavailable", ""),
            new("calendar:missing", "Calendar", "unavailable", ""),
            new("device:linked", "Device", "device", ""),
            new("document:recent", "Documents", "document", "")
        ], true);
        Assert.Empty(draft.SourceOptions);
        Assert.Equal(5, draft.Integrations.Count);
        Assert.False(draft.Integrations.Single(o => o.Id == "calendar:missing").CanChoose);
        Assert.Equal(original.Sources, draft.ToRequest().Sources);
        foreach (var option in draft.Integrations.Where(o => o.Selected))
        {
            Assert.True(option.CanChoose);
            option.Selected = false;
        }
        Assert.Empty(draft.ToRequest().Sources);
    }

    [Theory]
    [InlineData(" Pacific Standard Time ", "America/Los_Angeles")]
    [InlineData("America/New_York", "America/New_York")]
    [InlineData("UTC", "UTC")]
    public void SettingsSendServerCompatibleTimeZones(string input, string expected)
    {
        var draft = new InsightSettings(new(), [], false) { TimeZone = input };

        Assert.Equal(expected, draft.ToRequest().TimeZone);
    }

    [Fact]
    public void PauseStartsAtSaveUsesOwnerTimeZoneAndCanBeCleared()
    {
        var now = new DateTimeOffset(2027, 1, 2, 0, 45, 0, TimeSpan.Zero);
        var until = now.AddHours(2);
        var original = new InsightPreferences
        {
            Enabled = true, FocusUntil = until, TimeZone = "America/New_York", QuietStart = "00:00", QuietEnd = "00:00"
        };
        var draft = new InsightSettings(original, [], false, clock: () => now);
        Assert.True(draft.HasFocus);
        now = now.AddMinutes(5);
        Assert.Equal(until, draft.ToRequest().FocusUntil);
        draft.FocusChoice = 1;
        Assert.Equal(now.AddHours(1), draft.ToRequest().FocusUntil);
        draft.FocusChoice = 2;
        Assert.Equal(now.AddHours(4), draft.ToRequest().FocusUntil);
        draft.FocusChoice = 3;
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 5, 0, 0, TimeSpan.Zero), draft.ToRequest().FocusUntil);
        draft.FocusChoice = 0;
        Assert.Null(draft.ToRequest().FocusUntil);
        Assert.True(draft.ToRequest().HasFocusUntil);
        var service = new InsightStatus(true, false, true, null, true, true, now);
        Assert.True(InsightSettings.SuppressInterruptions(service, original));
        Assert.False(InsightSettings.SuppressInterruptions(service, draft.ToRequest()));
        Assert.True(InsightSettings.SuppressInterruptions(service with { NotificationCeiling = 0 }, draft.ToRequest()));
        Assert.True(InsightSettings.SuppressInterruptions(service, draft.ToRequest() with { Shadow = true }));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PreviewModeHidesDetailsButKeepsSettingsAvailable(bool server, bool personal)
    {
        using var api = new Fixture { ServerShadow = server, Shadow = personal };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item");
        Assert.Empty(vm.Rows);
        Assert.Null(vm.Selected);
        Assert.False(vm.ShowActions);
        await vm.LoadAsync(InsightTab.Settings, new(), default);
        Assert.Equal(server, vm.Settings!.ServerShadow);
        Assert.Equal(personal, vm.Settings.Shadow);
        Assert.True(vm.Settings.HasShadow);
    }

    [Fact]
    public async Task NotificationLimitIsEnforcedInSettingsAndDeliverySimulation()
    {
        using var api = new Fixture { NotificationCeiling = 2, ReviewEnabled = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Quiet, new(), default);
        Assert.Equal(2, vm.Quiet!.DailyLimit);
        vm.Quiet.DailyLimit = 3;
        await vm.CompareQuietAsync(default);
        Assert.Equal(0, api.Simulations);
        await vm.LoadAsync(InsightTab.Settings, new(), default);
        Assert.Equal(2, vm.Settings!.DailyLimit);
        vm.Settings.DailyLimit = 2.5;
        Assert.Throws<ArgumentException>(() => vm.Settings.ToRequest());
        vm.Settings.DailyLimit = 0;
        api.NotificationCeiling = 0;
        await vm.SaveAsync(default);
        Assert.Null(api.LastSaved);
        Assert.Equal(0, vm.Settings!.NotificationCeiling);
        await vm.SaveAsync(default);
        Assert.Equal(0, api.LastSaved?.DailyLimit);
    }

    [Fact]
    public void ReminderChoicesUseConfirmedDeadlineAndRejectNonexistentOrAmbiguousTimes()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var now = new DateTimeOffset(2027, 3, 13, 12, 0, 0, TimeSpan.Zero);
        var due = now.AddDays(1).AddHours(5);
        var plan = new InsightReminderSchedule(due, zone, () => now);
        Assert.Equal(due, plan.Choose("deadline").At);
        Assert.Equal(due.AddMinutes(-15), plan.Choose("before_15m").At);
        Assert.Equal(due.AddHours(-1), plan.Choose("before_1h").At);
        Assert.Equal(due.AddHours(-4), plan.Choose("morning").At);
        Assert.Equal(due, plan.Choose("custom", due.Date, TimeSpan.FromHours(13)).At);
        Assert.Throws<ArgumentException>(() => plan.Choose("custom", due.Date, TimeSpan.FromHours(2)));
        Assert.Throws<ArgumentException>(() => plan.Choose("custom", due.Date, TimeSpan.FromHours(14)));
        now = due.AddMinutes(-10);
        var near = new InsightReminderSchedule(due, zone, () => now);
        Assert.False(near.Options.Single(o => o.Timing == "before_15m").Available);
        Assert.Throws<ArgumentException>(() => plan.Choose("before_15m"));
        Assert.Throws<ArgumentException>(() => plan.Choose("in_1h"));

        var undated = new InsightReminderSchedule(null, zone, () => now);
        Assert.Equal(["in_1h", "custom"], undated.Options.Select(o => o.Timing));
        Assert.Throws<ArgumentException>(() => undated.Choose("deadline"));
        Assert.Throws<ArgumentException>(() => undated.Choose("custom", new DateTime(2027, 11, 7), TimeSpan.FromHours(1)));
        Assert.Throws<ArgumentException>(() => undated.Choose("custom", now.Date.AddDays(366), TimeSpan.FromHours(21)));
    }

    [Theory]
    [InlineData(InsightTab.Inbox)]
    [InlineData(InsightTab.CatchUp)]
    [InlineData(InsightTab.Briefing)]
    public async Task ReminderTimingIsChosenBeforePreviewAndConfirmation(InsightTab tab)
    {
        using var api = new Fixture
        {
            TimedReminders = true,
            ReviewEnabled = true,
            Policy = new() { LearnOutcomes = true },
            Delivery = new("received", 1, false, false, true, [])
        };
        var vm = api.ViewModel();
        await vm.LoadAsync(tab, new(), default);
        await vm.SelectAsync("item", default);
        Assert.Equal(tab, vm.Tab);
        var row = Assert.IsType<InsightRow>(vm.Selected);
        Assert.True(row.CanRate);
        Assert.Contains("create_reminder", row.Data.Actions);
        await vm.ReviewAsync("create_reminder", _ => Task.FromResult(true), default,
            _ => Task.FromResult<InsightReminderChoice?>(null));
        Assert.Null(api.PreviewRequest);
        await vm.ReviewAsync("create_reminder", _ => Task.FromResult(false), default,
            plan => Task.FromResult<InsightReminderChoice?>(plan.Choose("before_15m")));
        Assert.Contains("before_15m", api.PreviewRequest, StringComparison.Ordinal);
        Assert.Equal(0, api.Writes);
        await vm.ReviewAsync("create_reminder", _ => Task.FromResult(true), default,
            plan => Task.FromResult<InsightReminderChoice?>(plan.Choose("deadline")));
        Assert.Equal(1, api.Writes);
        using var old = new Fixture();
        vm = old.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item");
        await vm.ReviewAsync("create_reminder", _ => Task.FromResult(false), default,
            _ => throw new InvalidOperationException("Legacy servers cannot choose a reminder time."));
        Assert.DoesNotContain("reminderTiming", old.PreviewRequest, StringComparison.Ordinal);
        Assert.Equal(0, old.Writes);
    }
}
