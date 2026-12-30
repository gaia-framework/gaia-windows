using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.ViewModels.Insights;

namespace GaiaDesktop.Tests.Insights;

public sealed partial class InsightsTests
{
    private static InsightSettings Draft(bool actions = true) => new(new()
    {
        Enabled = true, Personalize = true, Investigate = true, DailyLimit = 3,
        Categories = ["commitment", "dependency"],
        Sources = ["learned", "activity", "project:alpha", "assistant:beta", "github:repo"],
        Reliability = new()
        {
            AutoReminders = actions, DiscoverDependencies = true, LearnOutcomes = true, AlertProjects = ["alpha"],
            CriticalCategories = ["commitment"], CriticalSources = ["learned", "github:repo"]
        }
    }, [
        new("learned", "Learned", "memory", ""), new("activity", "Activity", "activity", ""),
        new("project:alpha", "Alpha", "project", ""), new("assistant:beta", "Beta", "assistant", ""),
        new("github:repo", "Repo", "github", "")
    ], true, actionsAvailable: actions);

    [Fact]
    public void DependentPermissionsCannotSurviveARevokeOrReturnWithoutPermission()
    {
        var draft = Draft();
        var editor = Assert.IsType<InsightReliabilityEditor>(draft.Reliability);
        Assert.True(editor.CanSetReminders && editor.CanDiscover && editor.CanLearn);
        Assert.False(editor.GrantingReminders);
        Assert.Equal("alpha", Assert.Single(editor.Projects).Id);
        Assert.DoesNotContain(editor.Sources, item => item.Id.Contains("assistant") || item.Id.Contains("project"));
        foreach (var item in draft.Sources.Concat(draft.Categories).Where(item => item.Selected))
        {
            item.Selected = false;
            item.Selected = true;
        }
        draft.Personalize = false;
        draft.Personalize = true;
        var request = Assert.IsType<InsightReliability>(draft.ToRequest().Reliability);
        Assert.False(request.AutoReminders || request.DiscoverDependencies || request.LearnOutcomes);
        Assert.Empty(request.CriticalSources);
        Assert.Empty(request.CriticalCategories);
        Assert.Empty(request.AlertProjects);
        editor.AutoReminders = true;
        Assert.True(draft.ToRequest().Reliability!.AutoReminders);
        draft.Enabled = false;
        Assert.False(draft.ToRequest().Reliability!.AutoReminders);
        Assert.False(Draft(false).Reliability!.CanSetReminders);
    }

    [Fact]
    public async Task DeploymentPauseDeniesNewReminderGrantsAndPermitsRevocation()
    {
        using var off = new Fixture { Policy = new(), AutomaticRemindersEnabled = false };
        var vm = off.ViewModel();
        await vm.LoadAsync(InsightTab.Settings, new(), default);
        var disabled = Assert.IsType<InsightReliabilityEditor>(vm.Settings?.Reliability);
        Assert.False(disabled.CanSetReminders);
        disabled.AutoReminders = true;
        Assert.Throws<ArgumentException>(() => vm.Settings!.ToRequest());

        using var granted = new Fixture { Policy = new() { AutoReminders = true }, AutomaticRemindersEnabled = false };
        vm = granted.ViewModel();
        await vm.LoadAsync(InsightTab.Settings, new(), default);
        var existing = Assert.IsType<InsightReliabilityEditor>(vm.Settings?.Reliability);
        Assert.True(existing.CanSetReminders);
        existing.AutoReminders = false;
        Assert.False(existing.CanSetReminders);
        await vm.SaveAsync(default);
        Assert.False(granted.LastSaved?.Reliability?.AutoReminders);
    }

    [Fact]
    public void ValidateCapsTimingAndPriorityOrderWithoutEnablingOptionalFeatures()
    {
        var draft = Draft(false);
        var editor = draft.Reliability!;
        editor.Priorities = " Production \r\n\n Releases ";
        editor.Reserve = 4;
        Assert.Throws<ArgumentException>(() => draft.ToRequest());
        editor.Reserve = 1;
        editor.RetryLimit = 1;
        editor.RetryMinutes = 4;
        Assert.Throws<ArgumentException>(() => draft.ToRequest());
        editor.RetryMinutes = 5;
        editor.EffortMinutes = double.NaN;
        Assert.Throws<ArgumentException>(() => draft.ToRequest());
        editor.EffortMinutes = 45;
        var request = draft.ToRequest();
        Assert.Equal(["Production", "Releases"], request.Reliability!.Priorities);
        Assert.False(request.Reliability.Planning || request.Reliability.AutoReminders || request.Voice || request.Push);
        editor.Priorities = new string('a', 141);
        Assert.Throws<ArgumentException>(() => draft.ToRequest());
        editor.Priorities = "Duplicate\nduplicate";
        Assert.Throws<ArgumentException>(() => draft.ToRequest());
        editor.Priorities = "Topic\tsubtopic";
        Assert.Throws<ArgumentException>(() => draft.ToRequest());
        var legacy = new InsightSettings(new(), [], true);
        Assert.False(legacy.HasReliability);
        Assert.Null(legacy.ToRequest().Reliability);
    }

    [Fact]
    public void PriorityValidationPrecedesReminderChecksAndIsSkippedWhenTurningOff()
    {
        var draft = Draft(false);
        var editor = draft.Reliability!;
        editor.AutoReminders = true;
        editor.Priorities = " Release \r\nrelease ";

        Assert.Equal("List each priority only once.", Assert.Throws<ArgumentException>(() => draft.ToRequest()).Message);
        draft.Enabled = false;
        var disabled = draft.ToRequest().Reliability!;
        Assert.Empty(disabled.Priorities);
        Assert.False(disabled.AutoReminders);

        draft.Enabled = true;
        editor.AutoReminders = false;
        editor.Priorities = string.Join('\n', Enumerable.Range(1, 10).Select(i => $"Priority {i}"));
        Assert.Equal(editor.Priorities.Split('\n'), draft.ToRequest().Reliability!.Priorities);
        editor.Priorities += "\nOne too many";
        Assert.Throws<ArgumentException>(() => draft.ToRequest());
    }

    [Fact]
    public void PredictiveAndBehaviorChoicesPreserveAbsentFieldsAndRequireSeparatePermissions()
    {
        var legacy = Draft().Reliability!;
        Assert.False(legacy.SupportsBehavior || legacy.SupportsPredictiveAlerts);
        var settings = new InsightSettings(new()
        {
            Enabled = true, Personalize = true,
            Reliability = new() { LearnBehavior = true, Planning = true, PredictiveAlerts = true }
        }, [], true);
        var options = settings.Reliability!;
        Assert.True(options.SupportsBehavior && options.SupportsPredictiveAlerts);
        var request = settings.ToRequest().Reliability!;
        Assert.True(request.PredictiveAlerts);
        Assert.True(request.LearnBehavior);
        Assert.False(request.LearnOutcomes);
        options.Planning = false;
        options.Planning = true;
        settings.Personalize = false;
        settings.Personalize = true;
        Assert.False(options.PredictiveAlerts || options.LearnBehavior);
        request = settings.ToRequest().Reliability!;
        Assert.False(request.PredictiveAlerts);
        Assert.False(request.LearnBehavior);

        var unsupported = Draft().ToRequest().Reliability!;
        Assert.Null(unsupported.LearnBehavior);
        Assert.Null(unsupported.PredictiveAlerts);
    }

    [Fact]
    public async Task DeliveryChangesStayScopedAndCannotAcceptAChannelOrAnUnknownEffect()
    {
        using var api = new Fixture
        {
            Policy = new() { LearnBehavior = true }, ReviewEnabled = true, ContinuityEnabled = true,
            Suggestions =
            [
                new("channel", "Review notifications") { Effect = "channels" },
                new("brief", "Group for briefing") { Effect = "briefing" },
                new("later", "Future option") { Effect = "unknown" },
                new("rank", "Rank higher")
            ]
        };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new("project"), default);
        var panel = Assert.IsType<InsightContinuityPanel>(vm.Continuity);
        Assert.Equal(2, panel.Suggestions.Count);
        var channel = panel.Suggestions[0];
        Assert.True(channel.ReviewChannels && channel.CanDismiss);
        await vm.ReviewSuggestionAsync(panel, channel, true, default);
        Assert.Empty(api.ContinuityWrites);
        var brief = panel.Suggestions[1];
        Assert.Equal("Hold for briefing", brief.Label);
        var undo = new InsightSuggestionCard(brief.Data with { Undo = true });
        Assert.False(undo.CanDismiss);
        Assert.Equal("Restore normal timing", undo.Label);
        await vm.ReviewSuggestionAsync(panel, brief, true, default);
        await vm.ReviewSuggestionAsync(panel, channel, false, default);
        var write = Assert.Single(api.ContinuityWrites);
        Assert.Equal("project", write.GetProperty("projectId").GetString());
        Assert.Equal("brief", write.GetProperty("id").GetString());
        Assert.Equal("accept_suggestion", write.GetProperty("action").GetString());
        var latest = Assert.IsType<InsightContinuityPanel>(vm.Continuity);
        await vm.ReviewSuggestionAsync(latest, latest.Suggestions[0], false, default);
        Assert.Equal("dismiss_suggestion", api.ContinuityWrites[^1].GetProperty("action").GetString());
    }

    [Theory]
    [InlineData("behavior_snoozed", "snoozed")]
    [InlineData("behavior_dismissed", "dismissed")]
    [InlineData("behavior_resolved_early", "resolved")]
    [InlineData("behavior_investigated", "investigated")]
    [InlineData("useful", "found this update useful")]
    [InlineData("incorrect", "marked this update incorrect")]
    [InlineData("already_done", "already completed")]
    [InlineData("missed", "missed something")]
    public void BehaviorSignalsHaveReadableLabels(string reason, string expected)
    {
        var signal = new InsightSignalCard(new("id", "commitment", reason, DateTimeOffset.UtcNow));
        Assert.Contains(expected, signal.Reason);
        Assert.DoesNotContain("_", signal.Reason);
    }

    [Fact]
    public async Task ReadAlertsNeedVerifiedCurrentDeliveryAndProjectOptIn()
    {
        using var api = new Fixture
        {
            Policy = new() { AlertProjects = ["project"], RetryLimit = 1, RetryMinutes = 5, CriticalQuiet = true },
            ReviewEnabled = true, ItemScope = new("project"),
            Delivery = new("created", 1, false, false, true, [], NotificationId: "current")
        };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item");
        Assert.Null(vm.Selected);
        Assert.Null(vm.Scope.ProjectId);
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item", fromAlert: true);
        var selected = Assert.IsType<InsightRow>(vm.Selected);
        Assert.Equal("project", vm.Scope.ProjectId);
        var read = selected.Data with { Read = true };
        var status = await api.Client().GetStatusAsync();
        var saved = await api.Client().GetPreferencesAsync();
        Assert.False(InsightPush.IsCurrent(read, vm.Now, saved, "earlier"));
        Assert.False(InsightPush.IsCurrent(read, vm.Now, saved with { Sources = [] }, "current"));
        Assert.False(InsightPush.IsCurrent(read, vm.Now, saved with { Reliability = null }, "current"));
        Assert.True(InsightPush.IsCurrent(read, vm.Now, saved, "current"));
        var noRetries = saved with { Reliability = api.Policy with { RetryLimit = 0 } };
        var deadline = read with { Kind = "commitment", Urgent = true, ConfirmedDueAt = vm.Now.AddMinutes(20) };
        Assert.True(InsightPush.IsCurrent(deadline, vm.Now, noRetries, "current"));
        Assert.False(InsightPush.IsCurrent(deadline, vm.Now, noRetries, "earlier"));
        Assert.False(InsightPush.IsCurrent(deadline with { Urgent = false }, vm.Now, noRetries, "current"));
        Assert.False(InsightPush.IsCurrent(read, vm.Now, noRetries, "current"));
        Assert.False(InsightPush.IsCurrent(read with { Delivery = api.Delivery with { Acknowledged = true } }, vm.Now, saved, "current"));
        var quiet = saved with { QuietStart = "00:00", QuietEnd = "23:59" };
        Assert.True(InsightSettings.CanRequestVoiceOffer(status, quiet));
        Assert.False(InsightSettings.CanRequestVoiceOffer(status, quiet with { Voice = false }));
        Assert.False(InsightSettings.CanRequestVoiceOffer(status, quiet with { Reliability = new() }));
        Assert.False(InsightSettings.CanRequestVoiceOffer(status, quiet with { FocusUntil = vm.Now.AddHours(1) }));
        Assert.False(InsightSettings.CanRequestVoiceOffer(status with { ReliabilityEnabled = false }, quiet));
        Assert.True(InsightSettings.SuppressInterruptions(status, quiet));
        Assert.False(InsightSettings.SuppressInterruptions(status, quiet, read));
        Assert.True(InsightSettings.SuppressInterruptions(status, quiet, read with { Priority = "urgent" }));
        Assert.True(InsightSettings.SuppressInterruptions(status, quiet with { FocusUntil = vm.Now.AddDays(1) }, read));
    }

    [Fact]
    public async Task DistinguishesSourceVerificationFromProviderAndDeviceDelivery()
    {
        using var api = new Fixture { Delivery = new("verified", 0, false, false, true, []) };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item");
        var row = Assert.IsType<InsightRow>(vm.Selected);
        Assert.Equal("Source checked · No alerts sent", row.DeliveryStatus);

        var push = new InsightRow(row.Data with { Delivery = api.Delivery with { Stage = "accepted", Attempts = 1 } });
        Assert.Equal("Push accepted by provider · 1 attempt", push.DeliveryStatus);
        var receipt = new InsightRow(row.Data with { Delivery = api.Delivery with { Stage = "received", Attempts = 2 } });
        Assert.Equal("Received by a device · 2 attempts", receipt.DeliveryStatus);
    }

    [Fact]
    public async Task ResponsesAndSuggestionsCannotCrossViewsOrWriteFromStaleRows()
    {
        using var api = new Fixture
        {
            Policy = new() { LearnOutcomes = true }, ReviewEnabled = true, ContinuityEnabled = true,
            Delivery = new("received", 1, false, false, true, [new("received", DateTimeOffset.UnixEpoch, "On this device")])
        };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item");
        var row = Assert.IsType<InsightRow>(vm.Selected);
        Assert.Contains("Critical", row.Status);
        Assert.True(row.IsCritical);
        Assert.Equal("Critical", row.PriorityLabel);
        Assert.Equal("Meeting · Verified", row.ContextLabel);
        Assert.Contains(row.Status, row.AccessibleName);
        var legacy = new InsightRow(row.Data with { Priority = null, Urgent = true });
        Assert.Equal("Time sensitive", legacy.PriorityLabel);
        Assert.False(legacy.IsCritical);
        var inactive = new InsightRow(legacy.Data with { State = "resolved" });
        Assert.Empty(inactive.PriorityLabel);
        Assert.StartsWith("Resolved · ", inactive.ContextLabel);
        Assert.False(inactive.Unread);
        Assert.Equal("On this device", Assert.Single(row.Timeline).Detail);
        Assert.True(row.CanProtect && row.CanAcknowledge && row.CanRate);
        await vm.RespondAsync(row, "received", default);
        await vm.RespondAsync(row, "unprotect", default);
        Assert.Equal(0, api.Writes);
        await vm.RespondAsync(row, "protect", default);
        Assert.Equal(1, api.Writes);
        await vm.RespondAsync(row, "useful", default);
        Assert.Equal(1, api.Writes);
        await vm.LoadAsync(InsightTab.Continuity, new("project"), default);
        var panel = Assert.IsType<InsightContinuityPanel>(vm.Continuity);
        var suggestion = Assert.Single(panel.Suggestions);
        await vm.ReviewSuggestionAsync(panel, suggestion, true, default);
        var write = Assert.Single(api.ContinuityWrites);
        Assert.Equal("project", write.GetProperty("projectId").GetString());
        Assert.Equal("accept_suggestion", write.GetProperty("action").GetString());
        await vm.ReviewSuggestionAsync(panel, suggestion, false, default);
        Assert.Single(api.ContinuityWrites);
    }
}
