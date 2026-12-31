using System.Net;
using Gaia.Sdk.Insights;
using GaiaDesktop.Services.Voice;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Insights;

namespace GaiaDesktop.Tests.Insights;

public sealed partial class InsightsTests
{
    [Fact]
    public async Task SearchPreviewAndDeviceZoneUseIanaNamesWithoutGuessing()
    {
        var editor = new InsightTimeZoneEditor("UTC", () => DateTimeOffset.UnixEpoch,
            TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"));
        Assert.Contains("America/New_York", editor.DeviceNote);
        Assert.Contains("America/New_York", await InsightTimeZoneEditor.SearchAsync("new y"));
        Assert.Contains("America/Toronto", await InsightTimeZoneEditor.SearchAsync("toron"));
        editor.UseDeviceCommand.Execute(null);
        Assert.Equal("America/New_York", editor.ChangedZone);
        Assert.Contains("UTC-05:00", editor.Preview);
        Assert.Empty(editor.DeviceNote);
        editor.Text = "UTC";
        Assert.Null(editor.ChangedZone);
        var unknown = TimeZoneInfo.CreateCustomTimeZone("Unmapped Windows Zone", TimeSpan.FromHours(5), "Custom", "Custom");
        var manual = new InsightTimeZoneEditor("UTC", local: unknown);
        Assert.False(manual.UseDeviceCommand.CanExecute(null));
        Assert.Contains("couldn’t match", manual.DeviceNote);
        manual.UseDeviceCommand.Execute(null);
        Assert.Equal("UTC", manual.Text);
    }

    [Theory]
    [InlineData("EST")]
    [InlineData("UTC-03")]
    [InlineData("+05:30")]
    [InlineData("Unsupported Standard Time")]
    [InlineData("Missing/City")]
    public void UnusableZonesBlockBothEditorsAndCanBeRepaired(string zone)
    {
        var settings = new InsightSettings(new() { TimeZone = zone }, [], false);
        Assert.True(settings.ToRequest().PreserveTimeZone);
        settings.TimeZone = "+04:30";
        Assert.Throws<ArgumentException>(() => settings.ToRequest());
        InsightWorkday[] hours = [new(1, "08:00", "18:00")];
        var data = new InsightContinuity(1, false, false, false, false, [], [], [], []) { TimeZone = zone, WorkSchedule = hours };
        var panel = new InsightContinuityPanel(data, new(), "Personal");
        Assert.True(panel.HasWorkHours);
        Assert.Null(panel.PlanningZone);
        Assert.Contains("Unsupported", panel.ZoneLabel);
        var editor = new InsightWorkHoursEditor(hours, panel.PlanningZone, panel.EditableZone);
        editor.Days[0].Start = TimeSpan.FromHours(7);
        Assert.Null(editor.Build());
        editor.ZoneEditor!.Text = "UTC";
        Assert.True(editor.CanSave);
        Assert.Equal("UTC", editor.ZoneEditor.ChangedZone);
    }

    [Theory]
    [InlineData("GMT")]
    [InlineData("Etc/GMT+5")]
    [InlineData("Etc/UTC")]
    [InlineData("US/Eastern")]
    public void ExplicitZonesSupportedByTheServerStayNamed(string id)
    {
        Assert.Equal(id, InsightTimeZoneEditor.Resolve(id)?.Id);
    }

    [Fact]
    public async Task LegacyZoneDoesNotBlockConsentWithdrawal()
    {
        using var api = new Fixture { SavedTimeZone = "UTC-03" };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Settings, new(), default);
        vm.Settings!.TimeZone = "Invalid/Zone";
        await vm.SaveAsync(default);
        Assert.Null(api.PreferencesPatch);
        vm.Settings.TimeZone = api.SavedTimeZone;
        vm.Settings.Sources.First(source => source.Id == "project:project").Selected = false;
        await vm.SaveAsync(default);
        Assert.DoesNotContain("project:project", api.LastSaved!.Sources);
        Assert.DoesNotContain("timeZone", api.PreferencesPatch);
        Assert.DoesNotContain(api.SavedTimeZone, api.PreferencesPatch);

        vm.Settings!.Paused = true;
        await vm.SaveAsync(default);
        Assert.True(api.LastSaved.Paused);
        Assert.DoesNotContain("timeZone", api.PreferencesPatch);

        vm.Settings!.Enabled = false;
        await vm.SaveAsync(default);
        Assert.False(api.LastSaved.Enabled);
        Assert.DoesNotContain("timeZone", api.PreferencesPatch);

        vm.Settings!.TimeZone = "America/New_York";
        await vm.SaveAsync(default);
        Assert.Equal("America/New_York", api.LastSaved.TimeZone);
        Assert.Contains("timeZone", api.PreferencesPatch);
    }

    [Fact]
    public async Task RevokeAllWhileServiceDisabledNeverResendsLegacyZone()
    {
        using var api = new Fixture { Available = false, SavedTimeZone = "Unsupported Standard Time" };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Settings, new(), default);
        await vm.RevokeAllAsync(default);
        Assert.Empty(api.LastSaved!.Sources);
        Assert.False(api.LastSaved.Enabled);
        Assert.DoesNotContain("timeZone", api.PreferencesPatch);
        Assert.DoesNotContain(api.SavedTimeZone, api.PreferencesPatch);
    }

    [Fact]
    public async Task UnusableAccountZoneIsVisibleAndSuppressesAlerts()
    {
        using var api = new Fixture { SavedTimeZone = "UTC-03", ContinuityEnabled = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Inbox, new(), default);
        Assert.Contains("Unsupported time zone", vm.Health);
        Assert.True(InsightSettings.IsQuiet(new InsightPreferences { TimeZone = api.SavedTimeZone }, DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public async Task ZoneUpdatesRequireServerSupportAndReloadTheSavedView()
    {
        using var api = new Fixture { ContinuityEnabled = true, WorkSchedule = [new(1, "10:00", "18:00")] };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        await vm.SaveWorkHoursAsync(vm.Continuity!, api.WorkSchedule, default, "America/New_York");
        Assert.Empty(api.ContinuityWrites);
        api.ContinuityZone = "UTC";
        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        var panel = vm.Continuity!;
        var editor = new InsightWorkHoursEditor(panel.WorkSchedule!, panel.PlanningZone, panel.EditableZone);
        Assert.False(editor.CanSave);
        editor.ZoneEditor!.Text = "Europe/Paris";
        Assert.True(editor.CanSave);
        await vm.SaveWorkHoursAsync(panel, api.WorkSchedule, default, "-06:00");
        Assert.Empty(api.ContinuityWrites);
        var reads = api.ContinuityReads;
        api.DuringWrite = () => api.ContinuityZone = "Europe/Paris";
        await vm.SaveWorkHoursAsync(panel, editor.Build()!, default, editor.ZoneEditor.ChangedZone);
        var write = Assert.Single(api.ContinuityWrites);
        Assert.Equal("Europe/Paris", write.GetProperty("timeZone").GetString());
        Assert.Equal("Europe/Paris", vm.Continuity!.PlanningZone!.Id);
        Assert.Equal(reads + 1, api.ContinuityReads);
    }

    [Fact]
    public void HoursRequireAValidZoneAndSupportedSchedule()
    {
        var data = new InsightContinuity(1, false, false, false, false, [], [], [], []);
        var saved = new InsightPreferences { TimeZone = "America/New_York" };
        Assert.False(new InsightContinuityPanel(data, saved, "Personal").HasWorkHours);
        data = data with { WorkSchedule = [new(7, "22:00", "06:15")] };
        Assert.False(new InsightContinuityPanel(data, saved with { TimeZone = "Unknown" }, "Personal").HasWorkHours);
        var panel = new InsightContinuityPanel(data, saved, "Personal");
        Assert.Contains("22:00–06:15 next day", panel.WorkHours);
        var editor = new InsightWorkHoursEditor(panel.WorkSchedule!, panel.PlanningZone!);
        Assert.False(editor.CanSave);
        editor.Days[6].Enabled = false;
        Assert.Null(editor.Build());
        editor.Days[6].Enabled = true;
        editor.Days[0].Enabled = true;
        editor.Days[0].Start = TimeSpan.FromHours(6);
        Assert.Contains("overlaps", editor.Error);
        Assert.False(editor.CanSave);
        editor.Days[0].Start = TimeSpan.FromMinutes(375);
        Assert.True(editor.CanSave);
        Assert.Equal("06:15", editor.Build()![0].Start);
        editor.RestoreDefaults();
        var week = editor.Build()!;
        Assert.Equal(5, week.Length);
        Assert.All(week, day => Assert.Equal(("09:00", "17:00"), (day.Start, day.End)));
    }

    [Fact]
    public void CopyWorkingHoursUsesFirstSelectedDayAndValidatesWithoutSaving()
    {
        InsightWorkday[] original = [new(2, "22:00", "05:30"), new(3, "08:00", "17:00")];
        var editor = new InsightWorkHoursEditor(original, TimeZoneInfo.Utc);
        var monday = editor.Days[0];
        var tuesday = editor.Days[1];
        var wednesday = editor.Days[2];
        Assert.Contains(tuesday.Name, editor.CopyLabel);
        wednesday.Start = TimeSpan.FromHours(4);
        Assert.Contains("overlaps", editor.Error);
        Assert.True(editor.CopyHoursCommand.CanExecute(null));
        editor.CopyHoursCommand.Execute(null);
        Assert.Null(editor.Error);
        Assert.True(editor.CanSave);
        Assert.False(editor.CopyHoursCommand.CanExecute(null));
        Assert.False(monday.Enabled);
        Assert.Equal("09:00", monday.StartText);
        Assert.Equal(new InsightWorkday(3, "22:00", "05:30"), editor.Build()![1]);
        Assert.Equal("08:00", original[1].Start);
        tuesday.Enabled = false;
        Assert.Contains(wednesday.Name, editor.CopyLabel);
        Assert.False(editor.CopyHoursCommand.CanExecute(null));
        wednesday.Enabled = false;
        Assert.False(editor.CopyHoursCommand.CanExecute(null));
        Assert.False(editor.CanSave);
    }

    [Fact]
    public async Task WorkingHoursRejectStaleInvalidAndUnchangedSaves()
    {
        using var api = new Fixture { ContinuityEnabled = true, WorkSchedule = [new(1, "10:00", "18:00")] };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        var panel = vm.Continuity!;
        Assert.True(panel.HasWorkHours);
        await vm.SaveWorkHoursAsync(panel, api.WorkSchedule, default);
        await vm.SaveWorkHoursAsync(panel, [], default);
        Assert.Empty(api.ContinuityWrites);
        await vm.SaveWorkHoursAsync(panel, [new(1, "10:00", "19:00")], default);
        await vm.SaveWorkHoursAsync(panel, [new(1, "10:00", "20:00")], default);
        var write = Assert.Single(api.ContinuityWrites);
        Assert.Equal(7, write.GetProperty("revision").GetInt32());
        Assert.Equal("19:00", write.GetProperty("workSchedule")[0].GetProperty("end").GetString());
        Assert.False(write.TryGetProperty("timeZone", out _));
    }

    [Fact]
    public void EditingWithoutAPlanningZoneOmitsTheExistingDeadline()
    {
        var goal = new InsightGoal("goal", "Ship", "active", [new("Test", false, "")], [])
        {
            TargetAt = DateTimeOffset.UnixEpoch.AddDays(1)
        };
        var editor = new InsightGoalEditor(goal) { Title = "Revised" };

        var update = Assert.IsType<InsightGoalUpdate>(editor.Build());

        Assert.Equal("Revised", update.Title);
        Assert.False(update.HasTargetAt);
    }

    [Fact]
    public void GoalUsesInsightsTimeZoneAndProtectsEstimatesOnCheckoff()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var deadline = new DateTimeOffset(2027, 1, 18, 18, 0, 43, TimeSpan.Zero);
        var goal = new InsightGoal("goal", "Ship", "active",
            [new("Test", false, "") { Minutes = 960 }], []) { TargetAt = deadline };
        var editor = new InsightGoalEditor(goal, zone);
        Assert.Equal(TimeSpan.FromHours(13), editor.TargetTime);
        Assert.Equal(deadline, editor.Build()!.TargetAt);
        var check = new InsightStepRow(goal, goal.Steps[0], 0, false).Toggle();
        Assert.Equal(deadline, check.TargetAt);
        Assert.True(check.Steps[0].Done);
        Assert.Equal(960, check.Steps[0].Minutes);

        Assert.Contains("America/New_York", editor.TargetTimeLabel);
        editor.TargetDate = new DateTimeOffset(2027, 3, 14, 0, 0, 0, TimeSpan.Zero);
        editor.TargetTime = TimeSpan.FromHours(2.5);
        Assert.Null(editor.Build());
        editor.TargetDate = new DateTimeOffset(2027, 11, 7, 0, 0, 0, TimeSpan.Zero);
        editor.TargetTime = TimeSpan.FromHours(1.5);
        Assert.Null(editor.Build());
        editor.TargetTime = TimeSpan.FromHours(17);
        Assert.Equal(22, editor.Build()!.TargetAt!.Value.Hour);
        editor.TargetDate = null;
        editor.Steps[0].Estimate = "0";
        Assert.Null(editor.Build());
        editor.Steps[0].Estimate = "4800.5";
        Assert.Null(editor.Build());
        editor.Steps[0].Estimate = "";
        var removed = editor.Build()!;
        Assert.True(removed.HasTargetAt);
        Assert.Null(removed.TargetAt);
        Assert.True(removed.Steps[0].HasMinutes);
        Assert.Null(removed.Steps[0].Minutes);
    }

    [Fact]
    public void OutlookOpensOnlyAuthorizedEstablishedSourcesAndLabelsUncertainData()
    {
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid().ToString()).ToArray();
        string[] relationships = ["verified", "confirmed", "suggested", "excluded"];
        var links = relationships.Select((relationship, index) =>
            new InsightSituationLink(ids[index], "Update", "", relationship)).ToArray();
        var data = new InsightSituation("goal", "Ship", "Summary", DateTimeOffset.UnixEpoch, links, [])
        {
            Outlook = new("unknown", "No deadline", null, null,
                [new("Testing", 90, null, null)], ["PR is open"], ["Time is short"], "Review", ids)
        };
        var card = new InsightSituationCard(data).Outlook!;
        Assert.Equal("Uncertain", card.Status);
        Assert.Equal(ids.Take(2), card.Sources.Select(item => item.Id));
        Assert.Equal("PR is open", Assert.Single(card.Data.Facts));
        Assert.Equal("Time is short", Assert.Single(card.Data.Risks));
        Assert.Contains("90 min", Assert.Single(card.Schedule).Window);
        Assert.Empty(card.Start);
        var forecast = card.Data with { StartBy = DateTimeOffset.UnixEpoch };
        Assert.NotEmpty(new InsightOutlookCard(forecast, [], TimeZoneInfo.Utc).Start);
        var summarized = forecast with { Summary = "Estimated latest start · Jan 1, 12:00 AM UTC." };
        Assert.Empty(new InsightOutlookCard(summarized, [], TimeZoneInfo.Utc).Start);
    }

    [Fact]
    public void WorkWindowDisambiguatesRepeatedTimesAcrossFallBack()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var first = new DateTimeOffset(2027, 11, 7, 5, 30, 0, TimeSpan.Zero);
        var window = new InsightMilestoneWindow(new("Check the service", 60, first, first.AddHours(1)), zone);
        Assert.Contains("UTC-04:00", window.Window);
        Assert.Contains("UTC-05:00", window.Window);
        var normal = first.AddDays(1);
        window = new(new("Check the service", 60, normal, normal.AddHours(1)), zone);
        Assert.DoesNotContain("UTC", window.Window);
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 0)]
    public async Task ServerPausedVoiceAllowsOptOutOnly(bool voice, int ceiling)
    {
        using var api = new Fixture
        {
            ContinuityEnabled = true,
            SpokenBriefings = true,
            VoiceEnabled = voice,
            NotificationCeiling = ceiling
        };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        var panel = vm.Continuity!;
        var options = panel.Briefings!;
        Assert.False(options.CanEnable);
        Assert.True(options.CanEdit);
        Assert.Contains("disabled on this server", options.Help);
        options.Choice = 2;
        await vm.SaveSpokenBriefingsAsync(panel, default);
        Assert.Empty(api.ContinuityWrites);
        options.Choice = 0;
        await vm.SaveSpokenBriefingsAsync(panel, default);
        Assert.False(Assert.Single(api.ContinuityWrites).GetProperty("spokenBriefings").GetBoolean());
    }

    [Fact]
    public void EvaluationAndSpokenControlsRespectConsentAndServerCapability()
    {
        var saved = new InsightPreferences { Reliability = new() { LearnOutcomes = true } };
        var legacy = new InsightContinuity(1, false, true, true, false, [], [], [], []);
        Assert.False(new InsightContinuityPanel(legacy, saved, "Personal").HasBriefings);
        var data = legacy with
        {
            SpokenBriefings = false, BriefingLength = "brief",
            Evaluation = new(30, 0, 0, 0, 3, 1, 1, 3, 0, "Sparse", "Review")
        };
        var panel = new InsightContinuityPanel(data, saved, "Personal");
        Assert.False(panel.HasEvaluation);
        panel.Briefings!.Choice = 2;
        Assert.False(panel.Briefings.CanSave);
        panel = new(data, saved with { Personalize = true, Voice = true }, "Personal");
        Assert.Contains("No ratings", panel.Evaluation!.Current);
        Assert.Contains("1 of 3", panel.Evaluation.Previous);
        Assert.Contains("Missed 3", panel.Evaluation.Reports);
        panel.Briefings!.Choice = 2;
        Assert.True(panel.Briefings.CanSave);
        Assert.Equal("detailed", panel.Briefings.Update.BriefingLength);
    }

    [Fact]
    public async Task BriefingUpdatesApplyOnlyToTheCurrentAccountRevision()
    {
        using var api = new Fixture { ContinuityEnabled = true, SpokenBriefings = false };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        var panel = vm.Continuity!;
        panel.Briefings!.Choice = 1;
        await vm.SaveSpokenBriefingsAsync(panel, default);
        await vm.SaveSpokenBriefingsAsync(panel, default);
        var update = Assert.Single(api.ContinuityWrites);
        Assert.True(update.GetProperty("spokenBriefings").GetBoolean());
        Assert.Equal("brief", update.GetProperty("briefingLength").GetString());
        Assert.Equal(7, update.GetProperty("revision").GetInt32());
    }

    [Theory]
    [InlineData("tap")]
    [InlineData("voice")]
    [InlineData("decline")]
    [InlineData("withdraw")]
    public async Task SpokenDetailsNeedACompletedPromptAndExplicitConsentInTheActiveCall(string action)
    {
        using var api = new Fixture { ContinuityEnabled = true, SpokenBriefings = true };
        var player = new BriefingPlayer();
        using var offer = new InsightVoiceOffer(api.Client(), api, player);
        using var audio = new Audio();
        var opened = new TaskCompletionSource<InsightBriefingRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        offer.Begin("chat", "session", audio, default, invitation =>
        {
            if (invitation == null)
                closed.TrySetResult();
            else
                opened.TrySetResult(invitation);
        });
        var pending = await opened.Task.WaitAsync(TimeSpan.FromSeconds(9));
        Assert.Equal(2, pending.Count);
        Assert.Equal(InsightVoiceOffer.Prompt, Assert.Single(player.Text));
        Assert.Empty(api.VoiceDecisions);
        switch (action)
        {
            case "voice":
                audio.Talk();
                Assert.True(pending.Observe("user", "u", 1, "Yes", true));
                Assert.True(pending.Observe("user", "u", 2, "Yes, go ahead.", false));
                Assert.True(pending.Observe("assistant", "a", 1, "Okay", true));
                Assert.True(pending.AssistantAudio());
                break;
            case "withdraw":
                api.SpokenBriefings = false;
                pending.Answer(true);
                break;
            default:
                Assert.True(pending.Answer(action == "tap"));
                Assert.False(pending.Answer(true));
                break;
        }

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        for (var index = 0; index < 50 && audio.Listening; index++)
            await Task.Delay(20);

        Assert.False(audio.Listening);
        Assert.Equal(0, api.ContinuityReads);
        Assert.Equal(1, api.BriefingCapabilityRequests);
        if (action == "withdraw")
            Assert.Empty(api.VoiceDecisions);
        else
            Assert.Equal(action == "decline" ? "decline" : "accept", Assert.Single(api.VoiceDecisions));

        if (action is "voice" or "tap")
            Assert.Equal("Schedule changed", player.Text[1]);
        else
            Assert.Single(player.Text);
    }

    [Fact]
    public async Task LegacyOfferFallbackRequiresAValidationFailureAndNeverPrefetchesContent()
    {
        using var api = new Fixture { ContinuityEnabled = true, BriefingCapabilityFailure = HttpStatusCode.BadRequest };
        using var failed = new Fixture { ContinuityEnabled = true, BriefingCapabilityFailure = HttpStatusCode.Forbidden };
        var player = new Player();
        using var offer = new InsightVoiceOffer(api.Client(), api, player);
        using var forbidden = new InsightVoiceOffer(failed.Client(), failed, player);
        using var audio = new Audio();
        using var other = new Audio();
        var invitations = 0;
        offer.Begin("chat", "session", audio, default, _ => Interlocked.Increment(ref invitations));
        forbidden.Begin("chat", "other", other, default, _ => Interlocked.Increment(ref invitations));
        await player.Started.Task.WaitAsync(TimeSpan.FromSeconds(8));
        for (var i = 0; i < 100 && other.Listening; i++)
            await Task.Delay(20);

        Assert.Equal(0, api.ContinuityReads);
        Assert.Equal(0, failed.ContinuityReads);
        Assert.Equal(0, invitations);
        Assert.Equal(1, api.BriefingCapabilityRequests);
        Assert.Equal(1, failed.BriefingCapabilityRequests);
        Assert.Equal(1, api.Leases);
        Assert.Equal(0, failed.Leases);
    }

    [Fact]
    public void BriefingsRejectEchoesUnrelatedAnswersAmbiguityAndLateRevisions()
    {
        var request = new InsightBriefingRequest(2, TimeProvider.System);
        Assert.False(request.Observe("user", "u", 1, "Read my briefing", true));
        request = new InsightBriefingRequest(2, TimeProvider.System);
        Assert.True(request.MicrophoneActivity());
        Assert.False(request.Observe("user", "stale", 2, "Read my briefing", false));
        request = new InsightBriefingRequest(2, TimeProvider.System);
        Assert.True(request.MicrophoneActivity());
        Assert.True(request.Observe("user", "u", 1, "Yes", true));
        Assert.True(request.Observe("assistant", "a", 1, "OK", true));
        Assert.False(request.Observe("user", "u", 2, "Yes, go ahead and stop", false));
        Assert.False(request.AssistantAudio());
        request = new InsightBriefingRequest(2, TimeProvider.System);
        Assert.True(request.MicrophoneActivity());
        Assert.True(request.Observe("user", "u", 1, "Read", true));
        Assert.True(request.Observe("user", "u", 3, "Read my briefing", false));
        Assert.True(request.Observe("assistant", "a", 1, "OK", true));
        Assert.False(request.Observe("user", "u", 4, "Read my briefing later", false));
        Assert.False(request.MicrophoneActivity());
    }

    [Theory]
    [InlineData("v", 2, "Read my briefing.", false)]
    [InlineData("u", 1, "Read my briefing.", false)]
    [InlineData("u", 2, "Read my briefing.", true)]
    [InlineData("u", 2, "No.", false)]
    [InlineData("u", 2, "Yes, go ahead.", false)]
    public void InterleavedInvalidRevisionsPermanentlyCancel(string id, int revision, string text, bool added)
    {
        var request = new InsightBriefingRequest(1, TimeProvider.System);
        Assert.True(request.MicrophoneActivity());
        Assert.True(request.Observe("user", "u", 1, "Read my", true));
        Assert.True(request.AssistantAudio());
        Assert.True(request.Observe("assistant", "a", 1, "OK", true));
        Assert.False(request.Observe("user", id, revision, text, added));
        Assert.False(request.Answer(true));
    }

    [Fact]
    public void InterleavedAdditionalMicInputCancels()
    {
        var request = new InsightBriefingRequest(1, TimeProvider.System);
        Assert.True(request.MicrophoneActivity());
        Assert.True(request.Observe("user", "u", 1, "Read my", true));
        Assert.True(request.AssistantAudio());
        Assert.False(request.MicrophoneActivity());
        Assert.False(request.Observe("user", "u", 2, "Read my briefing.", false));
    }

    private sealed class BriefingPlayer : IInsightOfferPlayer
    {
        public List<string> Text { get; } = [];

        public Task SpeakAsync(CancellationToken token) => throw new InvalidOperationException();

        public Task SpeakTextAsync(string text, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Text.Add(text);
            return Task.CompletedTask;
        }
    }
}
