using System.Net;
using System.Net.Http.Json;
using Gaia.Sdk.Contracts.Models.Notifications;
using Gaia.Sdk.Core;
using Gaia.Sdk.Insights;
using GaiaDesktop.Services.Voice;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.ViewModels.Insights;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests.Insights;

public sealed partial class InsightsTests
{
    [Fact]
    public void MissingDateQuestionsRespectBothGrantsAndNeverEnableAlerts()
    {
        var original = new InsightPreferences
        {
            Enabled = true, ClarifyDates = false, Revision = 8, Sources = ["memory"],
            Categories = ["dependency"], DailyModelLimit = 4, BriefingTime = "10:45"
        };
        var settings = new InsightSettings(original,
            [new("memory", "Saved memory", "memory", ""), new("learned", "Learned memory", "learned", "")],
            true, notificationsAvailable: false, voiceAvailable: false, modelRequestCeiling: 10);
        var learned = settings.Sources.Single(option => option.Id == "learned");
        var commitments = settings.Categories.Single(option => option.Id == "commitment");
        Assert.True(settings.HasDateQuestions);
        Assert.True(settings.NeedsLearnedMemory);
        Assert.False(settings.CanChangeDateQuestions);
        learned.Selected = true;
        Assert.False(settings.NeedsLearnedMemory);
        Assert.False(settings.CanChangeDateQuestions);
        commitments.Selected = true;
        Assert.True(settings.CanChangeDateQuestions);
        Assert.False(settings.ClarifyDates);
        settings.ClarifyDates = true;
        settings.Paused = true;
        var saved = settings.ToRequest();
        Assert.True(saved.ClarifyDates);
        Assert.False(saved.Push || saved.Toast || saved.Voice || saved.Model);
        Assert.Equal(8, saved.Revision);
        Assert.Equal(4, saved.DailyModelLimit);
        Assert.Equal("10:45", saved.BriefingTime);
        Assert.Equal(["memory", "learned"], saved.Sources);
        Assert.Equal(["commitment", "dependency"], saved.Categories);
        learned.Selected = false;
        Assert.False(settings.ClarifyDates);
        learned.Selected = true;
        Assert.False(settings.ClarifyDates);
        settings.ClarifyDates = true;
        commitments.Selected = false;
        Assert.False(settings.ToRequest().ClarifyDates);
        Assert.False(settings.CanChangeDateQuestions);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void ExistingDateChoiceSurvivesUnrelatedChangesAndIsRevokedOnDisable(bool? choice)
    {
        var original = new InsightPreferences
        {
            Enabled = true, Sources = ["learned"], Categories = ["commitment"], ClarifyDates = choice, Voice = true
        };
        var draft = new InsightSettings(original, [new("learned", "Learned memory", "learned", "")], false);
        Assert.Equal(choice.HasValue, draft.HasDateQuestions);
        Assert.Equal(choice.HasValue, draft.CanChangeDateQuestions);
        draft.DailyLimit = 0;
        draft.Voice = false;
        Assert.Equal(choice, draft.ToRequest().ClarifyDates);
        draft.Enabled = false;
        Assert.Equal(choice.HasValue ? false : (bool?)null, draft.ToRequest().ClarifyDates);
    }

    [Theory]
    [InlineData(null, null, false, 0, null)]
    [InlineData(null, 9, false, 0, null)]
    [InlineData(30, null, true, 30, null)]
    [InlineData(30, 10, true, 10, 10)]
    [InlineData(30, 60, true, 30, 30)]
    [InlineData(0, 15, true, 0, 0)]
    [InlineData(1000, 0, true, 0, 0)]
    public void OptionalModelBudgetHonorsServerCeilingAndLeavesOldServersAlone(int? ceiling, int? limit,
        bool visible, int displayed, int? sent)
    {
        var saved = new InsightPreferences { DailyModelLimit = limit };
        var settings = new InsightSettings(saved, [], true, modelRequestCeiling: ceiling);
        Assert.Equal(visible, settings.HasModelLimit);
        Assert.Equal(displayed, settings.DailyModelLimit);
        Assert.Equal(sent, settings.ToRequest().DailyModelLimit);
        if (visible)
        {
            settings.DailyModelLimit = 0;
            Assert.Equal(0, settings.ToRequest().DailyModelLimit);
            settings.DailyModelLimit = 0.5;
            Assert.Throws<ArgumentException>(() => settings.ToRequest());
            settings.DailyModelLimit = 1001;
            Assert.Throws<ArgumentException>(() => settings.ToRequest());
        }
    }

    [Fact]
    public async Task ModelBudgetRejectsAChangedServerCeilingAndLoadsTheNewLimit()
    {
        using var api = new Fixture { ModelRequestCeiling = 24 };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Settings, new(), default);
        Assert.Equal(24, vm.Settings!.DailyModelLimit);
        vm.Settings.DailyModelLimit = 15;
        api.ModelRequestCeiling = 10;
        await vm.SaveAsync(default);
        Assert.Null(api.LastSaved);
        Assert.Equal(10, vm.Settings!.DailyModelLimit);
        vm.Settings.DailyModelLimit = 0;
        await vm.SaveAsync(default);
        Assert.Equal(0, api.LastSaved?.DailyModelLimit);
    }

    [Fact]
    public void PausingKeepsPermissionsAndRemovingRecallClearsSemanticOptIn()
    {
        var saved = new InsightPreferences
        {
            Enabled = true, Sources = ["recall", "project:p"], Investigate = true, Semantic = true
        };
        var draft = new InsightSettings(saved, [
            new("recall", "Recall", "recall", ""), new("project:p", "Alpine", "project", "")
        ], true) { Paused = true };
        Assert.False(draft.TurningOff);
        Assert.Contains("stay in place", draft.PermissionNote, StringComparison.Ordinal);
        Assert.Equal(saved.Sources, draft.ToRequest().Sources);
        Assert.True(draft.ToRequest().Semantic);
        Assert.False(draft.ToRequest().Model);
        Assert.Single(draft.SourceOptions).Selected = false;
        Assert.False(draft.CanChangeSemantic);
        Assert.False(draft.ToRequest().Semantic);
        draft.SourceOptions[0].Selected = true;
        Assert.True(draft.CanChangeSemantic);
        Assert.False(draft.Semantic);
        draft.Semantic = true;
        draft.Investigate = false;
        Assert.False(draft.Semantic);
        Assert.Single(draft.Destinations).Selected = false;
        Assert.Equal(["recall"], draft.ToRequest().Sources);
        draft.Enabled = false;
        Assert.True(draft.TurningOff);
        Assert.Contains("remove", draft.PermissionNote, StringComparison.Ordinal);
        Assert.Null(new InsightSettings(saved with { Semantic = null }, [], true).ToRequest().Semantic);
    }

    [Fact]
    public async Task DisablingNotificationsKeepsVoiceOffersUntilTheServerRequiresInboxOnly()
    {
        using var api = new Fixture { PushEnabled = true, NotificationsEnabled = false, VoiceEnabled = true };
        var vm = api.ViewModel();

        await vm.LoadAsync(InsightTab.Inbox, new(), default);
        Assert.Equal("Delivery preferences · voice offers", vm.DeliverySummary);

        api.NotificationCeiling = 0;
        await vm.LoadAsync(InsightTab.Inbox, new(), default);
        Assert.Equal("Your server allows inbox updates only.", vm.DeliverySummary);
    }

    [Fact]
    public async Task DeliverySummaryUsesTheCurrentScopeAndClearsOnSignOut()
    {
        using var api = new Fixture { ReviewEnabled = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default);
        Assert.Contains("voice offers", vm.DeliverySummary, StringComparison.Ordinal);
        await vm.LoadAsync(InsightTab.Inbox, new("project"), default);
        Assert.Contains("don’t trigger", vm.DeliverySummary, StringComparison.Ordinal);
        await vm.LoadAsync(InsightTab.Inbox, new(null, "who"), default);
        Assert.Contains("don’t trigger", vm.DeliverySummary, StringComparison.Ordinal);
        api.SignOut();
        await vm.LoadAsync(InsightTab.Inbox, new(), default);
        Assert.Empty(vm.DeliverySummary);
    }

    [Theory]
    [InlineData("items", InsightChange.Items)]
    [InlineData("review", InsightChange.Review)]
    [InlineData("preferences", InsightChange.Preferences)]
    [InlineData("withdrawal", InsightChange.Withdrawal)]
    [InlineData("notification.created", null)]
    public void SessionHintsOnlySelectAKnownRefreshReason(string reason, InsightChange? expected)
    {
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(new { reason, item = "ignored" });
        Assert.Equal(expected, GaiaDesktop.Services.Session.UserSessionService.InsightInvalidation(payload));
    }

    [Fact]
    public async Task OlderDeploymentsSkipBothReviewEndpoints()
    {
        using var api = new Fixture();
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.CatchUp, new(), default);
        await vm.LoadAsync(InsightTab.Quiet, new(), default);
        Assert.Equal(InsightTab.Inbox, vm.Tab);
        Assert.False(vm.CanReview);
        Assert.False(vm.CanAcknowledge);
        Assert.Null(vm.Quiet);
        Assert.Equal(0, api.Reviews);
    }

    [Fact]
    public async Task ReviewGroupsUrgentFirstAndRequiresExplicitAcknowledgment()
    {
        using var api = new Fixture { ReviewEnabled = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.CatchUp, new(), default, "item");
        Assert.Equal(["Urgent · 1", "For review · 1", "Suggestions · 1"], vm.Rows.Select(row => row.GroupHeading));
        Assert.Contains("2 more", vm.ReviewSummary, StringComparison.Ordinal);
        Assert.Single(vm.Selected!.Citations);
        Assert.Contains("Evidence Changed", Assert.Single(vm.Selected.Revisions), StringComparison.Ordinal);
        Assert.True(vm.CanAcknowledge);
        Assert.Equal(0, api.Writes);

        await vm.AcknowledgeAsync(default);
        Assert.Equal(1, api.Writes);
        Assert.False(vm.CanAcknowledge);
        Assert.Null(vm.Selected);
        Assert.Empty(vm.Rows);
        await vm.AcknowledgeAsync(default);
        await vm.LoadAsync(InsightTab.Inbox, new(), default);
        Assert.True(Assert.Single(vm.Rows).Unread);
        Assert.Equal(1, api.Writes);
    }

    [Fact]
    public async Task PartialReviewCountsOnlyVisibleUpdatesAndCannotAcknowledgeTheBatch()
    {
        using var api = new Fixture { ReviewEnabled = true, PartialReview = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.CatchUp, new(), default);
        Assert.Equal("Urgent · 1", Assert.Single(vm.Rows).GroupHeading);
        Assert.Equal("1 new or changed update · First review · 2 more after this batch", vm.ReviewSummary);
        Assert.False(vm.CanAcknowledge);
        await vm.AcknowledgeAsync(default);
        Assert.Equal(0, api.Writes);
    }

    [Fact]
    public async Task StaleCheckpointReloadsWithoutReplayingOrCrossingScopes()
    {
        using var api = new Fixture { ReviewEnabled = true, StaleCheckpoint = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.CatchUp, new(), default);
        await vm.AcknowledgeAsync(default);
        Assert.Equal(1, api.Writes);
        Assert.Equal(2, api.Reviews);
        Assert.Contains("Changed", vm.Message, StringComparison.Ordinal);
        Assert.True(vm.CanAcknowledge);
        await vm.LoadAsync(InsightTab.CatchUp, new("different"), default);
        Assert.Empty(vm.Rows);
        Assert.False(vm.CanAcknowledge);
        await vm.AcknowledgeAsync(default);
        Assert.Equal(1, api.Writes);
    }

    [Fact]
    public async Task WithdrawalDiscardsTheEntireCheckpointAndRejectsLateContent()
    {
        using var api = new Fixture { ReviewEnabled = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.CatchUp, new(), default, "item");
        api.WhileReviewing = vm.ClearPrivateContent;
        await vm.LoadAsync(InsightTab.CatchUp, new(), default);
        Assert.Empty(vm.Rows);
        Assert.Empty(vm.ReviewSummary);
        Assert.Null(vm.Selected);
        Assert.False(vm.CanAcknowledge);
        Assert.Equal(0, api.Writes);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task QuietIsReadOnlyEvenWhenOffOrPaused(bool enabled, bool paused)
    {
        using var api = new Fixture { ReviewEnabled = true, Enabled = enabled, Paused = paused };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Quiet, new(), default);
        var workspace = Assert.IsType<InsightQuietWorkspace>(vm.Quiet);
        Assert.Equal(["Quiet hours", "Channel · 3 updates"], workspace.Current.Explanations);
        Assert.Null(workspace.Preview);
        Assert.Null(vm.Settings);

        workspace.DailyLimit = 1.5;
        await vm.CompareQuietAsync(default);
        Assert.Equal(1, api.Reviews);
        workspace.DailyLimit = 0;
        workspace.Toast = true;
        await vm.CompareQuietAsync(default);
        Assert.Equal(0, workspace.Preview?.Eligible);
        Assert.Equal(1, api.Simulations);
        await vm.LoadAsync(InsightTab.Quiet, new(), default);
        Assert.Equal(1, api.Simulations);
        Assert.Same(workspace, vm.Quiet);
        workspace.Voice = false;
        Assert.False(workspace.HasPreview);

        await vm.SaveAsync(default);
        Assert.Null(api.LastSaved);
        Assert.Equal(0, api.Writes);
        await vm.LoadAsync(InsightTab.Quiet, new(null, "who"), default);
        Assert.NotSame(workspace, vm.Quiet);
        Assert.False(vm.Quiet!.Toast);
        vm.Invalidate();
        Assert.Null(vm.Quiet);
    }

    [Fact]
    public void PausedChannelsAllowRevocationAndPreventNewConsent()
    {
        var preferences = new InsightPreferences { Enabled = true, Voice = true, Toast = true };
        var settings = new InsightSettings(preferences, [], false, notificationsAvailable: false, voiceAvailable: false);
        Assert.Contains("paused", settings.DeliveryNote, StringComparison.Ordinal);
        Assert.True(settings.CanChangeVoice);
        Assert.True(settings.CanChangeToast);
        Assert.False(settings.CanChangePush);
        settings.Voice = false;
        settings.Toast = false;
        settings.Push = true;
        var request = settings.ToRequest();
        Assert.False(request.Push || request.Toast || request.Voice);
        var legacy = new InsightSettings(request, [], false);
        Assert.True(legacy.CanChangeVoice && legacy.CanChangeToast && legacy.CanChangePush);
        Assert.Empty(legacy.DeliveryNote);
    }

    [Fact]
    public async Task MasterPauseRetainsRevocationAndBlocksReactivation()
    {
        using var api = new Fixture { Available = false, ClarifyDates = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Settings, new(), default);
        Assert.True(vm.CanRevokeAll);
        Assert.Null(vm.Settings);
        await vm.RevokeAllAsync(default);
        var saved = Assert.IsType<InsightPreferences>(api.LastSaved);
        Assert.False(saved.Enabled || saved.Toast || saved.Push || saved.Voice || saved.Investigate);
        Assert.False(saved.ClarifyDates);
        Assert.Empty(saved.Sources);
    }

    [Fact]
    public async Task OperatorPauseBetweenOpenAndSaveRejectsNewChannelConsent()
    {
        using var api = new Fixture();
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Settings, new(), default);
        var settings = Assert.IsType<InsightSettings>(vm.Settings);
        Assert.True(settings.CanChangePush);
        settings.Push = true;
        api.NotificationsEnabled = false;
        await vm.SaveAsync(default);
        Assert.Null(api.LastSaved);
        Assert.False(vm.Settings!.CanChangePush);
        Assert.Contains("availability changed", vm.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWithdrawnCitationClosesTheDetailBeforeNavigation()
    {
        using var api = new Fixture();
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item");
        var citation = Assert.Single(vm.Selected!.Citations);
        Assert.True(citation.CanOpenMessage);
        Assert.False(await vm.RecheckCitationAsync(citation, default));
        Assert.Null(vm.Selected);
        Assert.Empty(vm.Rows);
        Assert.False(vm.ShowActions);
    }

    [Fact]
    public async Task NotificationRequiresAnActivePersonalUnreadItem()
    {
        using var api = new Fixture();
        var item = await api.Client().GetAsync("item");
        var now = api.Clock.GetUtcNow();
        Assert.True(InsightPush.IsCurrent(item, now));
        Assert.False(InsightPush.IsCurrent(item with { ProjectId = "p" }, now));
        Assert.False(InsightPush.IsCurrent(item with { AssistantId = "a" }, now));
        Assert.False(InsightPush.IsCurrent(item with { Read = true }, now));
        Assert.False(InsightPush.IsCurrent(item with { State = "snoozed" }, now));
        Assert.False(InsightPush.IsCurrent(item, item.ExpiresAt));
        Assert.True(InsightPush.CanOpen(item with { Read = true }, "item", now));
        Assert.False(InsightPush.CanOpen(item, "other", now));
        Assert.False(InsightPush.CanOpen(item with { State = "dismissed" }, "item", now));
        Assert.False(InsightPush.CanOpen(item with { ProjectId = "p" }, "item", now));
        Assert.False(InsightPush.CanOpen(item with { AssistantId = "a" }, "item", now));
        Assert.False(InsightPush.CanOpen(item, "item", item.ExpiresAt));
    }

    [Fact]
    public void ActivationBindsOwnerNoticeAndActionBeforeLoadingADeepLink()
    {
        var target = new AppNotificationTarget("insight", "id-3") { NotificationId = "notice-1" };
        var notice = new NotificationItem
        {
            Id = "notice-1", UserId = "owner", Type = "insight.available",
            Action = new() { Type = "open_insight", TargetId = "id-3" }
        };
        Assert.Equal(target, AppNotificationTarget.Parse(target.ToArguments()));
        Assert.Equal(target, AppNotificationTarget.Parse("kind=insight;targetId=id-3;notificationId=notice-1"));
        Assert.True(InsightPush.MatchesActivation(target, "owner", [notice]));
        Assert.False(InsightPush.MatchesActivation(target, "other", [notice]));
        Assert.False(InsightPush.MatchesActivation(target with { NotificationId = null }, "owner", [notice]));
        Assert.False(InsightPush.MatchesActivation(target with { TargetId = "unrelated" }, "owner", [notice]));
        Assert.False(InsightPush.MatchesActivation(target, "owner", []));
        notice.Archived = true;
        Assert.False(InsightPush.MatchesActivation(target, "owner", [notice]));
        notice.Archived = false;
        notice.Action.TargetId = null;
        Assert.True(InsightPush.MatchesActivation(AppNotificationTarget.InsightsInbox with { NotificationId = notice.Id },
            "owner", [notice]));
        Assert.Equal(AppNotificationTarget.NotificationsFeed,
            AppNotificationTarget.Parse("""{"notificationType":"insight.available","url":"/watchers?watcher=untrusted"}"""));
    }

    [Fact]
    public void RawWindowsPushRequiresCurrentOwnerFeedOptInAndFreshUnreadRecord()
    {
        var data = """{"notificationId":"notice-1","notificationType":"insight.available","url":"/insights/id-3"}""";
        Assert.Equal(new AppNotificationTarget("insight", "id-3") { NotificationId = "notice-1" }, AppNotificationTarget.Parse(data));
        Assert.Equal("notice-1", InsightPush.NotificationId(System.Text.Encoding.UTF8.GetBytes("{\"data\":" + data + "}")));
        Assert.Null(InsightPush.NotificationId("{"u8.ToArray()));
        Assert.Null(InsightPush.NotificationId("""{"data":{"notificationType":"other"}}"""u8.ToArray()));

        var now = DateTimeOffset.UnixEpoch;
        var prefs = new NotificationPreferences { UserId = "owner" };
        var item = new NotificationItem
        {
            UserId = "owner", Type = "insight.available", CreatedAt = now,
            Action = new() { Type = "open_insight", TargetId = "id-3" }
        };
        Assert.False(InsightPush.Eligible(prefs, item, now));
        prefs.Categories["insights"] = new() { Push = true };
        Assert.True(InsightPush.Eligible(prefs, item, now));
        Assert.False(InsightPush.Eligible(prefs, item, now, push: false));
        prefs.Categories["insights"].Toast = true;
        Assert.True(InsightPush.Eligible(prefs, item, now, push: false));
        Assert.False(InsightPush.Eligible(prefs, item, now.AddMinutes(15)));
        item.Read = true;
        Assert.False(InsightPush.Eligible(prefs, item, now));
        item.Read = false;
        item.UserId = "other";
        Assert.False(InsightPush.Eligible(prefs, item, now));
    }

    [Fact]
    public async Task EarlierCommitmentsRequireActiveExplicitSelectionFromSamePreviewAndScope()
    {
        using var api = new Fixture();
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default);
        Assert.True(vm.CanImport);
        await vm.ReviewEarlierAsync(_ => Task.FromResult<IReadOnlyList<string>>([]), default);
        await vm.ReviewEarlierAsync(_ => Task.FromResult<IReadOnlyList<string>>(["other"]), default);
        Assert.Equal(0, api.Writes);
        await vm.ReviewEarlierAsync(_ => Task.FromResult<IReadOnlyList<string>>(["earlier"]), default);
        Assert.Equal(1, api.Writes);
        Assert.Contains("One earlier", vm.Message, StringComparison.Ordinal);
        await vm.ReviewEarlierAsync(_ =>
        {
            api.Clock.Advance(TimeSpan.FromHours(1));
            return Task.FromResult<IReadOnlyList<string>>(["earlier"]);
        }, default);
        Assert.Equal(1, api.Writes);
    }

    [Fact]
    public void ChannelAndActivationNeverFallBackToAConversation()
    {
        var prefs = new NotificationPreferences();
        Assert.DoesNotContain("insights", NotificationPreferenceCategories.SupportedBy(prefs));
        prefs.Categories["insights"] = new();
        Assert.Contains("insights", NotificationPreferenceCategories.SupportedBy(prefs));

        Assert.Equal(AppNotificationTarget.InsightsInbox, AppNotificationTarget.Parse("""{"url":"/insights"}"""));
        var target = AppNotificationTarget.Parse("""{"url":"/insights/id-3"}""");
        Assert.Equal(new AppNotificationTarget("insight", "id-3"), target);
        Assert.Equal(target, AppNotificationTarget.Parse("kind=insight;targetId=id-3"));
        Assert.Equal(AppNotificationTarget.NotificationsFeed, AppNotificationTarget.Parse("""{"url":"/insights/../other"}"""));

        var card = new NotificationCardViewModel(new NotificationItem
        {
            Type = "insight.available",
            SourceId = "private-source",
            Action = new NotificationAction { Type = "open_insight", TargetId = "../bad" }
        });
        Assert.True(card.CanOpen);
        Assert.Null(card.TargetConversationId);
        Assert.Null(card.InsightId);
    }

    [Fact]
    public void SettingsPreserveUnknownGrantsAndRespectOvernightQuietHoursAndDst()
    {
        var preferences = new InsightPreferences
        {
            Revision = 7, Sources = ["memory", "offline"], Categories = ["meeting", "future"],
            TimeZone = "America/New_York", QuietStart = "22:00", QuietEnd = "08:00", BriefingTime = "09:15"
        };
        var settings = new InsightSettings(preferences, [
            new("memory", "Memory", "memory", "Memories"), new("identity", "Identity", "identity", "Journal")
        ], false);

        Assert.True(InsightSettings.IsQuiet(preferences, new(2026, 3, 8, 11, 59, 0, TimeSpan.Zero)));
        Assert.False(InsightSettings.IsQuiet(preferences, new(2026, 3, 8, 12, 0, 0, TimeSpan.Zero)));
        settings.ScheduleBriefing = false;
        var request = settings.ToRequest();
        Assert.Equal(["memory", "offline"], request.Sources);
        Assert.Equal(["meeting", "future"], request.Categories);
        Assert.Null(request.BriefingTime);
        Assert.Equal(7, request.Revision);
        Assert.False(request.Enabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public async Task NeverMixesProjectOrAssistantCardsAndStopsAfterAuthChange(bool? reviewEnabled)
    {
        using var api = new Fixture { ReviewEnabled = reviewEnabled };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item");
        if (reviewEnabled == true)
        {
            Assert.Equal([null, "project"], vm.Projects.Select(project => project.Id));
            Assert.Equal([null, "who"], vm.Assistants.Select(assistant => assistant.Id));
        }

        Assert.Equal("item", Assert.Single(vm.Rows).Data.Id);
        Assert.Equal("item", vm.Selected?.Data.Id);
        await vm.LoadAsync(InsightTab.Inbox, new("project"), default, "item");
        Assert.Equal("project-only", Assert.Single(vm.Rows).Data.Id);
        Assert.Null(vm.Selected);
        await vm.LoadAsync(InsightTab.Briefing, new(null, "who"), default);
        Assert.Equal("assistant-only", Assert.Single(vm.Rows).Data.Id);
        api.SignOut();
        await vm.LoadAsync(InsightTab.Inbox, new(), default);
        Assert.Empty(vm.Rows);
        Assert.False(vm.CanInteract);
    }

    [Fact]
    public async Task AlertRechecksPersonalItemAfterWithdrawal()
    {
        using var api = new Fixture { DetailState = "resolved" };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item", fromAlert: true);

        Assert.Null(vm.Selected);
        Assert.Empty(vm.Rows);
        Assert.Contains("no longer available", vm.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaleSnoozeReloadsWithoutReplayingMutation()
    {
        using var api = new Fixture();
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item");
        await vm.FeedbackAsync("snooze", default, TimeSpan.FromHours(1));
        Assert.Equal(0, api.Writes);
        Assert.Contains("shorter", vm.Message, StringComparison.Ordinal);
        await vm.FeedbackAsync("snooze", default, TimeSpan.FromMinutes(30));
        Assert.Equal(1, api.Writes);
        Assert.Contains("Changed", vm.Message, StringComparison.Ordinal);
        Assert.Equal(2, vm.Selected?.Data.Revision);
    }

    [Fact]
    public async Task OnlyCurrentExplicitConfirmationDispatches()
    {
        using var api = new Fixture();
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default, "item");
        await vm.ReviewAsync("draft", _ => Task.FromResult(false), default);
        await vm.ReviewAsync("draft", _ =>
        {
            api.Clock.Advance(TimeSpan.FromMinutes(2));
            return Task.FromResult(true);
        }, default);
        Assert.Equal(0, api.Writes);
        Assert.Null(vm.Receipt);
        await vm.ReviewAsync("draft", _ => Task.FromResult(true), default);
        Assert.Equal(1, api.Writes);
        Assert.Equal("drafted", vm.Receipt?.Status);
    }

    [Fact]
    public async Task LiveRevocationInterruptsAnActiveVoiceOffer()
    {
        using var api = new Fixture { Policy = new() { CriticalQuiet = true }, QuietEnd = "08:00" };
        var player = new Player();
        var updates = new Updates();
        using var offer = new InsightVoiceOffer(api.Client(), api, player, updates: updates);
        using var audio = new Audio();
        offer.Begin("chat", "session", audio, default);
        await player.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
        updates.InvalidateInsights(InsightChange.Review);
        Assert.False(player.Stopped.Task.IsCompleted);
        updates.InvalidateInsights(InsightChange.Withdrawal);
        await player.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
    }

    private sealed class Updates : IInsightUpdates
    {
        public event Action<InsightChange>? InsightsChanged;

        public void InvalidateInsights(InsightChange change) => InsightsChanged?.Invoke(change);
    }

    [Fact]
    public async Task ManagedVoiceRequiresAnActiveCallAndCancelsOnCallerActivity()
    {
        using var api = new Fixture();
        var player = new Player();
        using var offer = new InsightVoiceOffer(api.Client(), api, player);
        using var coordinator = new VoiceCallCoordinator(offer);
        using var audio = new Audio();
        coordinator.StartInsightOffer("chat", "inactive", audio, default);
        Assert.False(audio.Listening);
        var owner = new object();
        await coordinator.AcquireAsync(owner, () => Task.CompletedTask, default);
        coordinator.StartInsightOffer("chat", "cancelled", audio, default);
        audio.Talk();
        coordinator.StartInsightOffer("chat", "managed", audio, default);
        await player.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(1, api.Leases);
        audio.Talk();
        await player.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(2));
        coordinator.Release(owner);
    }

    private sealed class Player : IInsightOfferPlayer
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task SpeakAsync(CancellationToken token)
        {
            Started.SetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            finally
            {
                Stopped.SetResult();
            }
        }
    }

    private sealed class Audio : IAudioSessionService
    {
        public event Action<byte[]>? AudioChunkCaptured;

        public bool Listening => AudioChunkCaptured != null;

        public void Talk() => AudioChunkCaptured?.Invoke([0, 80]);

        public Task StartRecordingAsync() => Task.CompletedTask;

        public void StopRecording() { }

        public void ClearPlayer() { }

        public Task PlayAudioFromBase64(string base64Data) => Task.CompletedTask;

        public Task WaitForPlaybackCompletionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Dispose() { }
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan duration) => now += duration;
    }

    private sealed partial class Fixture : HttpMessageHandler, IGaiaEndpointProvider, IGaiaTokenProvider,
        IGaiaAuthorizationNotifications, IGaiaAuthRefreshHandler
    {
        private readonly HttpClient http;

        public Fixture() => http = new(this, false);

        public Clock Clock { get; } = new();

        private int revision = 1;

        public int Writes { get; private set; }

        public int Leases { get; private set; }

        public List<string> VoiceDecisions { get; } = [];

        public HttpStatusCode? BriefingCapabilityFailure { get; init; }

        public int BriefingCapabilityRequests { get; private set; }

        public bool Available { get; set; } = true;

        public bool Enabled { get; init; } = true;

        public int PreferencesRevision { get; set; }

        public bool Paused { get; init; }

        public bool? ReviewEnabled { get; init; }

        public bool PartialReview { get; init; }

        public bool StaleCheckpoint { get; init; }

        public Action? WhileReviewing { get; set; }

        public int Reviews { get; private set; }

        public int Simulations { get; private set; }

        public bool? NotificationsEnabled { get; set; }

        public bool PushEnabled { get; init; }

        public int? ModelRequestCeiling { get; set; }

        public int? NotificationCeiling { get; set; }

        public bool? VoiceEnabled { get; init; }

        public bool? TimedReminders { get; init; }

        public string QuietEnd { get; init; } = "22:00";

        public string SavedTimeZone { get; set; } = "UTC";

        public bool? Shadow { get; set; }

        public Action? BeforePreferences { get; set; }

        public bool ServerShadow { get; init; }

        public string? PreviewRequest { get; private set; }

        public bool? ClarifyDates { get; init; }

        public InsightPreferences? LastSaved { get; private set; }

        public string? PreferencesPatch { get; private set; }

        public string ApiBaseUrl { get; set; } = "https://insights.test/api/v1";

        public string Summary { get; set; } = "Preparation";

        public InsightScope ItemScope { get; set; } = new();

        public string DetailState { get; init; } = "active";

        public InsightReliability? Policy { get; init; }

        public bool? AutomaticRemindersEnabled { get; init; }

        public InsightDelivery? Delivery { get; init; }

        public void Revise() => revision++;

        public long AuthorizationGeneration { get; private set; }

        public event Action? AuthorizationChanged;

        public string GetAccessToken() => "test";

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public InsightsClient Client() => new(http, this, this, this);

        public InsightsViewModel ViewModel() => new(Client(), this, this, clock: Clock,
            assistants: ReviewEnabled == true ? new Gaia.Sdk.Assistants.AssistantsClient(http, this, this, this) : null);

        public void SignOut()
        {
            AuthorizationGeneration++;
            AuthorizationChanged?.Invoke();
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var now = Clock.GetUtcNow();
            var item = new Insight
            {
                Id = "item", Revision = revision, Title = "Meeting", Summary = Summary,
                ProjectId = ItemScope.ProjectId, AssistantId = ItemScope.AssistantId,
                Delivery = Delivery, Priority = Delivery != null ? "critical" : null,
                Why = "Tomorrow", State = "active", Kind = "meeting", Classification = "verified",
                Investigation = ContinuityEnabled == true ? "Related evidence" : null,
                Actions = ["draft", "create_reminder"], ExpiresAt = now.AddHours(1), ConfirmedDueAt = now.AddHours(1)
            };
            var path = request.RequestUri!.Segments[^1];
            if (path is "next" or "scenario")
                return await PlanAsync(path, request, cancellationToken);

            if (path == "continuity")
                return await ContinuityAsync(request, cancellationToken);
            if (Situations?.Any(situation => situation.Links.Any(link => link.ItemId == path)) == true)
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(item with { Id = path, State = SituationItemState }) };
            if (path is "actions" or "feedback" or "import" or "acknowledge" or "response")
                Writes++;

            if (path is "quiet" or "catch-up")
            {
                Reviews++;
                WhileReviewing?.Invoke();
            }

            var comparing = path == "quiet" && (await request.Content!.ReadAsStringAsync(cancellationToken))
                .Contains("\"preview\"", StringComparison.Ordinal);
            if (comparing)
                Simulations++;

            if (path == "feedback")
                revision++;

            if (path == "voice")
            {
                var body = await request.Content!.ReadFromJsonAsync<System.Text.Json.JsonElement>(cancellationToken);
                if (body.TryGetProperty("briefing", out var capable) && capable.GetBoolean())
                {
                    BriefingCapabilityRequests++;
                    if (BriefingCapabilityFailure.HasValue)
                        return new(BriefingCapabilityFailure.Value) { Content = JsonContent.Create(new { error = "Unsupported" }) };
                }

                Leases++;
                if (SpokenBriefings == true)
                {
                    if (body.TryGetProperty("answer", out var answer))
                    {
                        VoiceDecisions.Add(answer.GetString()!);
                        return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { briefing = "Schedule changed" }) };
                    }

                    return new(HttpStatusCode.OK) { Content = JsonContent.Create(
                        new { announcement = InsightVoiceOffer.Prompt, offerId = Guid.NewGuid(), count = 2 }) };
                }
            }

            if (path == "preferences" && request.Method == HttpMethod.Get)
                BeforePreferences?.Invoke();

            if (path == "preferences" && request.Method == HttpMethod.Patch)
            {
                PreferencesPatch = await request.Content!.ReadAsStringAsync(cancellationToken);
                LastSaved = await request.Content.ReadFromJsonAsync<InsightPreferences>(cancellationToken);
            }

            if (path == "preview")
                PreviewRequest = await request.Content!.ReadAsStringAsync(cancellationToken);

            object data = path switch
            {
                "who" => new { id = "who", name = "Assistant", model = "model" },
                "status" => new InsightStatus(Available, ServerShadow || Shadow == true, true, null, true, true, now)
                {
                    ServerShadow = ServerShadow,
                    ContinuityEnabled = ContinuityEnabled,
                    ReliabilityEnabled = Policy != null,
                    AutomaticRemindersEnabled = AutomaticRemindersEnabled,
                    TimedReminders = TimedReminders,
                    NotificationCeiling = NotificationCeiling,
                    NotificationsEnabled = NotificationsEnabled,
                    VoiceEnabled = VoiceEnabled,
                    ModelRequestCeiling = ModelRequestCeiling,
                    ReviewEnabled = ReviewEnabled
                },
                "sources" => new { sources = new InsightSource[]
                {
                    new("project:project", "Project", "project", ""),
                    new("assistant:who", "Assistant", "assistant", ""),
                    new("project:ungranted", "Unapproved", "project", "")
                } },
                "preferences" => new InsightPreferences { Enabled = Enabled, Paused = Paused, Voice = true, Push = PushEnabled,
                    Revision = PreferencesRevision,
                    Reliability = Policy,
                    Shadow = Shadow,
                    ClarifyDates = ClarifyDates,
                    Categories = Policy == null ? [] : ["commitment"],
                    Sources = Policy == null
                        ? ["memory", "project:project", "assistant:who"]
                        : ["memory", "project:project", "assistant:who", "learned", "activity"],
                    TimeZone = SavedTimeZone, QuietEnd = QuietEnd },
                "catch-up" when Writes > 0 && !StaleCheckpoint => new InsightCatchUp([], now, now, null, 0),
                "catch-up" when PartialReview => new InsightCatchUp([
                    item with { Urgent = true, Classification = "suggestion" }, item,
                    item with { Id = "expired", ExpiresAt = now },
                    item with { Id = "other", AssistantId = "who" }], null, now, "partial", 2),
                "catch-up" => new InsightCatchUp([
                    item with { Id = "suggestion", Classification = "suggestion" }, item,
                    item with { Id = "urgent", Urgent = true }], null, now, $"checkpoint-{Reviews}", 2),
                "acknowledge" => new { reviewed = 3 },
                "quiet" => new InsightQuietReport(now,
                    [new("quiet", "Quiet hours", 0), new("channel", "Channel", 3)], 1,
                    comparing ? new([new("limit", "Daily limit", 0)], 0) : null),
                "insights" or "briefing" => new InsightPage([item,
                    item with { Id = "project-only", ProjectId = "project" },
                    item with { Id = "assistant-only", AssistantId = "who" }], null),
                "item" or "response" => item with
                {
                    State = DetailState,
                    Evidence = [new("Message", "Hello", now, "memory", "chat", "entry")],
                    Revisions = [new(revision, now, "evidence_changed")]
                },
                "evidence" => new { evidence = Array.Empty<InsightEvidence>() },
                "preview" when request.RequestUri.AbsolutePath.EndsWith("/history/preview", StringComparison.Ordinal) =>
                    new InsightHistoryPreview("owner-preview", now.AddMinutes(1),
                        [new("earlier", "Commitment", "Submit report", "memory", now.AddDays(-2))]),
                "import" => new { imported = 1 },
                "preview" => new InsightPreview("preview", "Draft", "Just a draft", now.AddMinutes(1), true),
                "actions" => new InsightReceipt("drafted", "Ready"),
                "voice" => new { announcement = "Offer" },
                _ => new { error = "stale" }
            };
            var conflict = path == "feedback" || path == "acknowledge" && StaleCheckpoint;
            return new HttpResponseMessage(conflict ? HttpStatusCode.Conflict : HttpStatusCode.OK)
            {
                Content = JsonContent.Create(data)
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                http.Dispose();

            base.Dispose(disposing);
        }
    }
}
