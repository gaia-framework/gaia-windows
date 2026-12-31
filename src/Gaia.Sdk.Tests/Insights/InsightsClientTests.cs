using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Insights;

namespace Gaia.Sdk.Tests.Insights;

public sealed class InsightsClientTests
{
    [Fact]
    public async Task SituationDecisionsPreserveRevisionScopeAndSendOnlyTheRequestedChange()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        var scope = new InsightScope("project", "assistant");
        var view = await client.GetContinuityAsync(scope);
        var situation = Assert.Single(view.Situations!);
        var link = Assert.Single(situation.Links);
        Assert.Equal("suggested", link.Relationship);
        Assert.Equal("Check the manifest", situation.Plan);
        Assert.Equal("Checks pending", situation.Investigation);
        Assert.Equal("Publisher changed", Assert.Single(situation.History).Detail);
        Assert.Equal(5, view.InvestigationLimit);
        var suggestion = Assert.Single(view.Suggestions);
        Assert.True(suggestion.Question);
        Assert.Equal("Two timing reports", suggestion.Evidence);

        foreach (var decision in new[] { "confirm", "exclude", "restore" })
        {
            await client.ReviewSituationLinkAsync(view.Revision, situation.Id, link.ItemId, decision, scope);
            using var body = JsonDocument.Parse(handler.Bodies[^1]!);
            var change = body.RootElement;
            Assert.Equal(7, change.EnumerateObject().Count());
            Assert.Equal("situation_link", change.GetProperty("action").GetString());
            Assert.Equal(situation.Id, change.GetProperty("id").GetString());
            Assert.Equal(link.ItemId, change.GetProperty("itemId").GetString());
            Assert.Equal(decision, change.GetProperty("decision").GetString());
            Assert.Equal("project", change.GetProperty("projectId").GetString());
            Assert.Equal("assistant", change.GetProperty("assistantId").GetString());
            Assert.Equal(7, change.GetProperty("revision").GetInt32());
        }

        await client.ReviewSituationLinkAsync(view.Revision, situation.Id, link.ItemId, "confirm", default, default);
        using var legacy = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.False(legacy.RootElement.TryGetProperty("itemRevision", out _));
        Assert.False(legacy.RootElement.TryGetProperty("relation", out _));

        await client.ReviewSituationEvidenceAsync(view.Revision, situation.Id, link.ItemId, "confirm", 3, "blocks", scope);
        using var evidence = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal("blocks", evidence.RootElement.GetProperty("relation").GetString());
        Assert.Equal(3, evidence.RootElement.GetProperty("itemRevision").GetInt32());
        Assert.Equal("project", evidence.RootElement.GetProperty("projectId").GetString());
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.ReviewSituationEvidenceAsync(7, situation.Id, link.ItemId, "confirm", 3, "unknown"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.ReviewSituationEvidenceAsync(7, situation.Id, link.ItemId, "exclude", 3, "blocks"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.ReviewSituationEvidenceAsync(7, situation.Id, link.ItemId, "confirm", -1, "blocks"));

        await client.UpdateLearningAsync(9, new() { InvestigationLimit = 0 });
        using var settings = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal(3, settings.RootElement.EnumerateObject().Count());
        Assert.Equal(0, settings.RootElement.GetProperty("investigationLimit").GetInt32());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.UpdateLearningAsync(9, new() { InvestigationLimit = 13 }));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ReviewSituationLinkAsync(9, situation.Id, link.ItemId, "unknown"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ReviewSituationLinkAsync(9, "", link.ItemId, "exclude"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ReviewSituationLinkAsync(9, situation.Id, "..", "confirm"));
    }

    [Fact]
    public async Task PriorityAndResponseRequestsKeepTheCurrentRevisionAndSeparateReceiptsFromUserConsent()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        var preferences = await client.GetPreferencesAsync();
        await client.SavePreferencesAsync(preferences);
        Assert.DoesNotContain("reliability", handler.Bodies[^1]);
        await client.SavePreferencesAsync(preferences with
        {
            Reliability = new() { Priorities = ["Releases", "Deadlines"], Reserve = 1, AlertProjects = ["p"] }
        });
        using var update = JsonDocument.Parse(handler.Bodies[^1]!);
        var policy = update.RootElement.GetProperty("reliability");
        Assert.Equal(17, policy.EnumerateObject().Count());
        Assert.Equal("Releases", policy.GetProperty("priorities")[0].GetString());
        Assert.Equal(1, policy.GetProperty("reserve").GetInt32());
        Assert.False(policy.GetProperty("autoReminders").GetBoolean());
        Assert.Equal("p", policy.GetProperty("alertProjects")[0].GetString());
        var item = await client.RespondAsync("abc", 2, "protect");
        Assert.Equal("POST /api/v1/me/insights/abc/response", handler.Paths[^1]);
        Assert.Equal("""{"revision":2,"action":"protect"}""", handler.Bodies[^1]);
        Assert.True(item.Delivery?.Protected);
        Assert.Equal("critical", item.Priority);
        Assert.Equal("Scheduled", Assert.Single(item.Delivery!.Events).Detail);
        var notification = Guid.NewGuid();
        await client.ConfirmReceiptAsync("abc", 3, notification);
        using var receipt = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal("received", receipt.RootElement.GetProperty("action").GetString());
        Assert.Equal(notification, receipt.RootElement.GetProperty("notificationId").GetGuid());
        await Assert.ThrowsAsync<ArgumentException>(() => client.RespondAsync("abc", 3, "received"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ConfirmReceiptAsync("abc", 3, Guid.Empty));
        await client.ReviewSuggestionAsync(4, "change", true, new("project"));
        using var review = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal("accept_suggestion", review.RootElement.GetProperty("action").GetString());
        Assert.Equal("project", review.RootElement.GetProperty("projectId").GetString());
        Assert.Equal(4, review.RootElement.GetProperty("revision").GetInt32());
        await client.ReviewSuggestionAsync(5, "change", false);
        Assert.Contains("dismiss_suggestion", handler.Bodies[^1]);
    }

    [Fact]
    public async Task ContinuityUsesScopeAndRevisionAndSendsOnlyTheRequestedChange()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        Assert.Null((await client.GetStatusAsync()).ContinuityEnabled);
        Assert.True((await client.GetStatusAsync()).ContinuityEnabled);
        var scope = new InsightScope("p/1", "a b");
        var view = await client.GetContinuityAsync(scope);
        Assert.EndsWith("/continuity?projectId=p%2F1&assistantId=a%20b", handler.Paths[^1]);
        Assert.Equal("Verified", view.Goals[0].Steps[0].Detail);
        Assert.Equal("Earlier feedback", Assert.Single(view.Signals).Reason);
        Assert.True(Assert.Single(view.Groups).Urgent);
        Assert.Equal("Recent lesson", Assert.Single(view.Reflections));
        await client.UpdateLearningAsync(view.Revision, new(SmartCatchUp: false), scope);
        using var options = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal(5, options.RootElement.EnumerateObject().Count());
        Assert.Equal("settings", options.RootElement.GetProperty("action").GetString());
        Assert.False(options.RootElement.GetProperty("smartCatchUp").GetBoolean());
        Assert.Equal("a b", options.RootElement.GetProperty("assistantId").GetString());
        Assert.Equal("p/1", options.RootElement.GetProperty("projectId").GetString());
        Assert.Equal(7, options.RootElement.GetProperty("revision").GetInt32());

        var goal = new InsightGoalUpdate("Publish", "active", [new("Ship", false)]);
        await client.SaveGoalAsync(8, goal);
        using var create = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal("save_goal", create.RootElement.GetProperty("action").GetString());
        Assert.False(create.RootElement.TryGetProperty("id", out _));
        Assert.False(create.RootElement.TryGetProperty("projectId", out _));
        Assert.False(create.RootElement.GetProperty("steps")[0].GetProperty("done").GetBoolean());
        Assert.False(create.RootElement.GetProperty("steps")[0].TryGetProperty("detail", out _));
        await client.SaveGoalAsync(9, goal with { Id = "goal", State = "paused" }, scope);
        using var edit = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal("goal", edit.RootElement.GetProperty("id").GetString());
        Assert.Equal("paused", edit.RootElement.GetProperty("state").GetString());
        await client.DeleteGoalAsync(10, "goal", scope);
        Assert.Contains("delete_goal", handler.Bodies[^1]);
        await client.ResetSignalsAsync(11, "signal", scope);
        using var single = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal("signal", single.RootElement.GetProperty("id").GetString());
        await client.ResetSignalsAsync(12, scope: scope);
        using var all = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal("reset", all.RootElement.GetProperty("action").GetString());
        Assert.False(all.RootElement.TryGetProperty("id", out _));
        Assert.All(handler.Paths.Skip(3), path => Assert.Equal("POST /api/v1/me/insights/continuity", path));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ResetSignalsAsync(13, ""));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SaveGoalAsync(13, goal with { Steps = [] }));
        await Assert.ThrowsAsync<ArgumentException>(() => client.UpdateLearningAsync(13, new()));
    }

    [Fact]
    public async Task WeeklyHoursSendAnIsolatedRevisionCheckedPatch()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        var view = await client.GetContinuityAsync();
        Assert.Equal("America/New_York", view.TimeZone);
        var sunday = Assert.Single(view.WorkSchedule!);
        Assert.Equal(new InsightWorkday(7, "22:30", "06:45"), sunday);
        var monday = new InsightWorkday(1, "06:45", "18:00");
        await client.UpdateLearningAsync(view.Revision, new() { WorkSchedule = [monday, sunday] });
        using var saved = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal(3, saved.RootElement.EnumerateObject().Count());
        Assert.Equal("settings", saved.RootElement.GetProperty("action").GetString());
        Assert.Equal(7, saved.RootElement.GetProperty("revision").GetInt32());
        Assert.Equal("06:45", saved.RootElement.GetProperty("workSchedule")[0].GetProperty("start").GetString());
        Assert.Equal(7, saved.RootElement.GetProperty("workSchedule")[1].GetProperty("day").GetInt32());

        InsightWorkday[][] invalid = [[], [monday, monday], [monday with { Start = "06:44" }, sunday],
            [monday with { Day = 0 }], [monday with { Day = 8 }], [monday with { Start = "6:45" }],
            [monday with { End = "24:00" }], [monday with { End = "06:45" }], [monday with { End = "19:60" }]];
        foreach (var week in invalid)
            await Assert.ThrowsAsync<ArgumentException>(() => client.UpdateLearningAsync(8, new() { WorkSchedule = week }));
        Assert.Equal(2, handler.Paths.Count);
        await client.UpdateLearningAsync(8, new() { TimeZone = "Europe/Paris", WorkSchedule = [sunday] });
        using var both = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal("Europe/Paris", both.RootElement.GetProperty("timeZone").GetString());
        Assert.Equal(1, both.RootElement.GetProperty("workSchedule").GetArrayLength());
        foreach (var invalidZone in new[] { "Bad/Zone", "Eastern Standard Time", "+05:30", "EST" })
            await Assert.ThrowsAsync<ArgumentException>(() => client.UpdateLearningAsync(9, new() { TimeZone = invalidZone }));
        Assert.Equal(3, handler.Paths.Count);
    }

    [Fact]
    public async Task GoalBoundsAreCheckedBeforeSendingAnyRequest()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        var step = new InsightMilestoneUpdate(new string('a', 180), false) { Minutes = 4800 };
        var goal = new InsightGoalUpdate(new string('b', 100), "active", Enumerable.Repeat(step, 10).ToArray());

        await Assert.ThrowsAsync<ArgumentException>(() => client.SaveGoalAsync(1, goal with { Title = goal.Title + "x" }));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SaveGoalAsync(1, goal with { Steps = [.. goal.Steps, step] }));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SaveGoalAsync(1, goal with { Steps = [step with { Label = step.Label + "x" }] }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.SaveGoalAsync(1, goal with { Steps = [step with { Minutes = 0 }] }));
        Assert.Empty(handler.Paths);

        await client.SaveGoalAsync(1, goal);
        Assert.Single(handler.Paths);
    }

    [Fact]
    public async Task PlansPreserveAbsentFieldsAndDistinguishExplicitClears()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        var legacy = new InsightGoalUpdate("Ship", "active", [new("Test", false)]);
        var result = await client.SaveGoalAsync(1, legacy);
        Assert.True(result.SpokenBriefings);
        Assert.Equal("brief", result.BriefingLength);
        Assert.Equal(5, result.Evaluation?.Helpful);
        Assert.Equal("behind", Assert.Single(result.Situations!).Outlook?.Status);
        Assert.Equal(90, Assert.Single(result.Goals[0].Steps).Minutes);
        using var first = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.False(first.RootElement.TryGetProperty("targetAt", out _));
        Assert.False(first.RootElement.GetProperty("steps")[0].TryGetProperty("minutes", out _));

        var planned = legacy with
        {
            TargetAt = new DateTimeOffset(2027, 4, 15, 14, 30, 0, TimeSpan.FromHours(-4)),
            Steps = [new("Test", false) { Minutes = 960 }]
        };
        await client.SaveGoalAsync(2, planned);
        using var saved = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal("2027-04-15T18:30:00.000Z", saved.RootElement.GetProperty("targetAt").GetString());
        Assert.Equal(960, saved.RootElement.GetProperty("steps")[0].GetProperty("minutes").GetInt32());
        await client.SaveGoalAsync(3, planned with { TargetAt = null, Steps = [planned.Steps[0] with { Minutes = null }] });
        using var cleared = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal(JsonValueKind.Null, cleared.RootElement.GetProperty("targetAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, cleared.RootElement.GetProperty("steps")[0].GetProperty("minutes").ValueKind);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.SaveGoalAsync(4, legacy with { Steps = [new("Test", false) { Minutes = 4801 }] }));
    }

    [Fact]
    public async Task BriefingDecisionsStayInTheOfferedSessionAndDeclinesNeverReturnSpeech()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        await client.UpdateLearningAsync(7, new() { SpokenBriefings = true, BriefingLength = "detailed" });
        using var configured = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.True(configured.RootElement.GetProperty("spokenBriefings").GetBoolean());
        Assert.Equal("detailed", configured.RootElement.GetProperty("briefingLength").GetString());
        await Assert.ThrowsAsync<ArgumentException>(() => client.UpdateLearningAsync(8, new() { BriefingLength = "long" }));

        var offer = await client.RequestBriefingOfferAsync("c", "s");
        Assert.Equal(3, offer.Count);
        using var invitation = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.True(invitation.RootElement.GetProperty("briefing").GetBoolean());
        Assert.Null(await client.AnswerBriefingOfferAsync("c", "s", offer.OfferId!, false));
        Assert.Equal("Updates", await client.AnswerBriefingOfferAsync("c", "s", offer.OfferId!, true));
        using var decision = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal("s", decision.RootElement.GetProperty("sessionId").GetString());
        Assert.Equal("c", decision.RootElement.GetProperty("conversationId").GetString());
        Assert.Equal("accept", decision.RootElement.GetProperty("answer").GetString());
        Assert.Equal(offer.OfferId, decision.RootElement.GetProperty("offerId").GetString());
        Assert.False(decision.RootElement.TryGetProperty("briefing", out _));
        await Assert.ThrowsAsync<ArgumentException>(() => client.AnswerBriefingOfferAsync("c", "s", "invalid", true));
    }

    [Fact]
    public async Task OptionalControlsPreserveAnExplicitFocusResetAndOmitUnsupportedFields()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        var legacy = await client.GetPreferencesAsync();
        Assert.False(legacy.HasFocusUntil);
        await client.SavePreferencesAsync(legacy);
        using var missing = JsonDocument.Parse(handler.Bodies[^1]!);
        foreach (var field in new[] { "shadow", "focusUntil", "respectAvailability", "reflectOnFeedback" })
            Assert.False(missing.RootElement.TryGetProperty(field, out _));

        var current = await client.GetPreferencesAsync();
        Assert.True(current.HasFocusUntil);
        Assert.Null(current.FocusUntil);
        var until = new DateTimeOffset(2027, 3, 5, 18, 10, 0, TimeSpan.FromHours(-5));
        await client.SavePreferencesAsync(current with { Shadow = true, FocusUntil = until, RespectAvailability = true });
        using var enabled = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal("2027-03-05T23:10:00.000Z", enabled.RootElement.GetProperty("focusUntil").GetString());
        Assert.True(enabled.RootElement.GetProperty("shadow").GetBoolean());
        Assert.True(enabled.RootElement.GetProperty("respectAvailability").GetBoolean());
        Assert.False(enabled.RootElement.GetProperty("reflectOnFeedback").GetBoolean());
        await client.SavePreferencesAsync(current with { FocusUntil = null });
        using var cleared = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal(JsonValueKind.Null, cleared.RootElement.GetProperty("focusUntil").ValueKind);
    }

    [Fact]
    public async Task LegacyZoneOmissionPreservesRevisionAndExplicitResets()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        var patch = new InsightPreferences
        {
            Revision = 3,
            TimeZone = "UTC-03",
            PreserveTimeZone = true,
            Paused = true
        };
        await client.SavePreferencesAsync(patch);
        using var first = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.False(first.RootElement.TryGetProperty("timeZone", out _));
        Assert.False(first.RootElement.TryGetProperty("preserveTimeZone", out _));
        Assert.False(first.RootElement.TryGetProperty("focusUntil", out _));
        Assert.Equal(3, first.RootElement.GetProperty("revision").GetInt32());
        Assert.True(first.RootElement.GetProperty("paused").GetBoolean());
        await client.SavePreferencesAsync(patch with { FocusUntil = null });
        using var reset = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.False(reset.RootElement.TryGetProperty("timeZone", out _));
        Assert.Equal(JsonValueKind.Null, reset.RootElement.GetProperty("focusUntil").ValueKind);
    }

    [Fact]
    public async Task ReminderPreviewBindsOnlyCustomTimesAndNeverConfirms()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        var instant = new DateTimeOffset(2027, 3, 5, 18, 10, 0, TimeSpan.FromHours(-5));
        foreach (var timing in new[] { "deadline", "before_15m", "before_1h", "morning", "in_1h", "custom" })
        {
            await client.PreviewReminderAsync("item", 7, timing, timing == "custom" ? instant : null);
            using var body = JsonDocument.Parse(handler.Bodies[^1]!);
            var root = body.RootElement;
            Assert.Equal(7, root.GetProperty("revision").GetInt32());
            Assert.Equal("create_reminder", root.GetProperty("action").GetString());
            Assert.Equal(timing, root.GetProperty("reminderTiming").GetString());
            if (timing == "custom")
                Assert.Equal("2027-03-05T23:10:00.000Z", root.GetProperty("remindAt").GetString());
            else
                Assert.False(root.TryGetProperty("remindAt", out _));
        }

        Assert.Throws<ArgumentException>(() => { _ = client.PreviewReminderAsync("item", 7, "custom"); });
        Assert.Throws<ArgumentException>(() => { _ = client.PreviewReminderAsync("item", 7, "deadline", instant); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = client.PreviewReminderAsync("item", 7, "other"); });
        Assert.All(handler.Paths, path => Assert.Equal("POST /api/v1/me/insights/item/actions/preview", path));
    }

    [Fact]
    public async Task DateQuestionConsentRoundTripsExplicitFalseAndOmitsUnsupportedValues()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        var old = await client.GetPreferencesAsync();
        Assert.Null(old.ClarifyDates);
        await client.SavePreferencesAsync(old);
        using var legacyBody = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.False(legacyBody.RootElement.TryGetProperty("clarifyDates", out _));
        var current = await client.GetPreferencesAsync();
        Assert.False(current.ClarifyDates);
        foreach (var requested in new[] { true, false })
        {
            await client.SavePreferencesAsync(current with { ClarifyDates = requested });
            using var body = JsonDocument.Parse(handler.Bodies[^1]!);
            Assert.Equal(requested, body.RootElement.GetProperty("clarifyDates").GetBoolean());
            Assert.False(body.RootElement.GetProperty("voice").GetBoolean());
            Assert.Equal(5, body.RootElement.GetProperty("revision").GetInt32());
        }
    }

    [Fact]
    public async Task ChannelPausesAreDistinctFromLegacyStatus()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        var old = await client.GetStatusAsync();
        Assert.Null(old.VoiceEnabled);
        Assert.Null(old.NotificationsEnabled);
        Assert.Null(old.ReviewEnabled);
        Assert.Null(old.ModelRequestCeiling);
        Assert.Null(old.TimedReminders);
        Assert.Null(old.NotificationCeiling);
        Assert.Null(old.ServerShadow);
        var status = await client.GetStatusAsync();
        Assert.True(status.TimedReminders);
        Assert.Equal(10, status.NotificationCeiling);
        Assert.False(status.ServerShadow);
        Assert.False(status.VoiceEnabled);
        Assert.True(status.NotificationsEnabled);
        Assert.True(status.ReviewEnabled);
        Assert.Equal(42, status.ModelRequestCeiling);
        await client.SavePreferencesAsync(new InsightPreferences { DailyModelLimit = 0 });
        using var body = JsonDocument.Parse(handler.Bodies[^1]!);
        Assert.Equal(0, body.RootElement.GetProperty("dailyModelLimit").GetInt32());
    }

    [Fact]
    public async Task ReviewUsesAnExplicitScopedCheckpointAndPreviewOnlySendsSuppliedFields()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        var scope = new InsightScope("p&1", "A + B");

        var batch = await client.CatchUpAsync(scope);
        Assert.Null(batch.LastVisitAt);
        Assert.Equal(3, batch.Remaining);
        Assert.Equal("opaque", batch.Checkpoint);
        Assert.Single(handler.Paths);
        Assert.Equal(2, await client.AcknowledgeCatchUpAsync(batch.Checkpoint!, scope));
        await client.CatchUpAsync();
        await client.QuietAsync();
        var report = await client.QuietAsync(new(null, "assistant"), new(DailyLimit: 0, Push: false));
        Assert.Equal(1, report.Eligible);
        Assert.Equal(0, report.Preview?.Eligible);
        Assert.Equal("Daily limit", Assert.Single(report.Preview!.Reasons).Label);
        Assert.Equal([
            "GET /api/v1/me/insights/catch-up?projectId=p%261&assistantId=A%20%2B%20B",
            "POST /api/v1/me/insights/catch-up/acknowledge",
            "GET /api/v1/me/insights/catch-up",
            "POST /api/v1/me/insights/quiet",
            "POST /api/v1/me/insights/quiet"
        ], handler.Paths);

        using var body = JsonDocument.Parse(handler.Bodies[1]!);
        Assert.Equal("p&1", body.RootElement.GetProperty("projectId").GetString());
        Assert.Equal("A + B", body.RootElement.GetProperty("assistantId").GetString());
        Assert.Equal("opaque", body.RootElement.GetProperty("checkpoint").GetString());
        Assert.Equal("{}", handler.Bodies[3]);
        Assert.Equal("""{"assistantId":"assistant","preview":{"dailyLimit":0,"push":false}}""", handler.Bodies[4]);
        Assert.Empty(await client.GetDestinationsAsync());
        Assert.Equal("GET /api/v1/me/insights/sources?destinationsOnly=true", handler.Paths[^1]);
    }

    [Fact]
    public async Task ScopeCursorApprovalAndFeedbackAreSeparateAuthenticatedRequests()
    {
        using var handler = new Transport();
        using var http = new HttpClient(handler);
        var auth = new Access();
        var client = new InsightsClient(http, auth, auth, auth);
        var scope = new InsightScope("p&1", "A + B");
        var start = DateTimeOffset.UnixEpoch;

        var list = await client.ListAsync(scope, history: true, after: "next+1");
        Assert.Empty(list.Items);
        await client.BriefingAsync(scope);
        await client.FeedbackAsync("abc", 2, "snooze", start.AddHours(1));
        var preview = await client.PreviewAsync("abc", 3, "draft");
        Assert.True(preview.RequiresApproval);
        Assert.Equal(4, handler.Paths.Count);
        await client.ConfirmAsync("abc", 3, preview.Id);
        var prefs = new InsightPreferences { Revision = 4, BriefingTime = null };
        await client.SavePreferencesAsync(prefs);
        await client.RequestAnnouncementAsync("chat", "session");
        Assert.Equal(2, await client.ClearHistoryAsync());
        Assert.Throws<ArgumentException>(() => { _ = client.GetAsync(".."); });

        Assert.Equal([
            "GET /api/v1/me/insights?limit=25&projectId=p%261&assistantId=A%20%2B%20B&history=true&after=next%2B1",
            "GET /api/v1/me/insights/briefing?limit=25&projectId=p%261&assistantId=A%20%2B%20B",
            "POST /api/v1/me/insights/abc/feedback",
            "POST /api/v1/me/insights/abc/actions/preview",
            "POST /api/v1/me/insights/abc/actions",
            "PATCH /api/v1/me/insights/preferences",
            "POST /api/v1/me/insights/voice",
            "DELETE /api/v1/me/insights/history"
        ], handler.Paths);
        Assert.Equal("""{"revision":2,"action":"snooze","until":"1970-01-01T01:00:00.000Z"}""", handler.Bodies[2]);
        Assert.Equal("""{"revision":3,"previewId":"preview"}""", handler.Bodies[4]);
        using var settings = JsonDocument.Parse(handler.Bodies[5]!);
        Assert.Equal(JsonValueKind.Null, settings.RootElement.GetProperty("briefingTime").ValueKind);
        Assert.False(settings.RootElement.TryGetProperty("dailyModelLimit", out _));
        Assert.Equal("""{"conversationId":"chat","sessionId":"session"}""", handler.Bodies[6]);
    }

    private sealed class Access : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public string ApiBaseUrl => "https://insights.test/api/v1";

        public string GetAccessToken() => "test";

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class Transport : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        public List<string?> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("Bearer test", request.Headers.Authorization?.ToString());
            Paths.Add($"{request.Method} {request.RequestUri!.PathAndQuery}");
            Bodies.Add(request.Content == null ? null : await request.Content.ReadAsStringAsync(token));
            object response = request.RequestUri.Segments[^1] switch
            {
                "status" when Paths.Count == 1 => new { available = true },
                "voice" => new { offerId = Guid.NewGuid(), count = 3, briefing = "Updates" },
                "preferences" when Paths.Count == 1 => new { revision = 4 },
                "preferences" => new { revision = 5, clarifyDates = false, voice = false, reflectOnFeedback = false,
                    shadow = false, respectAvailability = false, focusUntil = (DateTimeOffset?)null },
                "status" => new { available = true, voiceEnabled = false, notificationsEnabled = true, reviewEnabled = true,
                    modelRequestCeiling = 42, serverShadow = false, notificationCeiling = 10, timedReminders = true, continuityEnabled = true },
                "continuity" => new
                {
                    revision = 7, rememberFeedback = false, smartCatchUp = true, backgroundInvestigations = true,
                    reviewBehavior = true, reflections = new[] { "Recent lesson" },
                    investigationLimit = 5,
                    spokenBriefings = true, briefingLength = "brief",
                    timeZone = "America/New_York",
                    workSchedule = new[] { new { day = 7, start = "22:30", end = "06:45" } },
                    evaluation = new InsightEvaluation(30, 5, 2, 1, 0, 3, 1, 1, 8, "Fewer reports", "Keep rating"),
                    suggestions = new[] { new { id = "proposal", text = "Wait for the summary?", question = true, evidence = "Two timing reports" } },
                    situations = new[]
                    {
                        new
                        {
                            id = Guid.NewGuid(), title = "Publish", summary = "New SDK", updatedAt = DateTimeOffset.UtcNow,
                            links = new[] { new { itemId = Guid.NewGuid(), title = "Test", reason = "Shared topic", relationship = "suggested" } },
                            history = new[] { new { at = DateTimeOffset.UtcNow, detail = "Publisher changed" } },
                            plan = "Check the manifest", investigation = "Checks pending",
                            outlook = new InsightOutlook("behind", "Late", null, null, [], [], [], "Review", [])
                        }
                    },
                    goals = new[] { new { id = "goal", title = "Publish", state = "active", matches = new[] { "item" },
                        steps = new[] { new { label = "pr owner/repo#1", done = true, detail = "Verified", minutes = 90 } } } },
                    signals = new[] { new { id = "signal", kind = "fewer", reason = "Earlier feedback", expiresAt = DateTimeOffset.UtcNow } },
                    groups = new[] { new { title = "Group", summary = "Summary", urgent = true, itemIds = new[] { "item" } } },
                    futureField = 1
                },
                "catch-up" => new { items = Array.Empty<Insight>(), checkpoint = "opaque", remaining = 3 },
                "acknowledge" => new { reviewed = 2 },
                "sources" => new { sources = Array.Empty<InsightSource>() },
                "quiet" => new { eligible = 1, reasons = Array.Empty<InsightQuietReason>(),
                    preview = new { eligible = 0, reasons = new[] { new { code = "limit", label = "Daily limit", count = 1 } } } },
                "feedback" => new { id = "abc", title = "Title", summary = "Summary", why = "Now", state = "snoozed",
                    kind = "commitment", classification = "verified" },
                "response" => new { id = "abc", title = "Title", summary = "Summary", why = "Now", state = "active",
                    kind = "commitment", classification = "verified", priority = "critical",
                    delivery = new InsightDelivery("scheduled", 1, false, true, true,
                        [new("scheduled", DateTimeOffset.UnixEpoch, "Scheduled")]) },
                "preview" => new { id = "preview", requiresApproval = true },
                "history" => new { cleared = 2 },
                _ => new { items = Array.Empty<Insight>() }
            };

            return new(HttpStatusCode.OK) { Content = JsonContent.Create(response) };
        }
    }
}
