using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Contracts.Models.Notifications;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.ViewModels.Activity;

namespace GaiaDesktop.Tests.Activity;

public sealed class ActivityTests
{
    [Theory]
    [InlineData("", true)]
    [InlineData("2028-02-29T10:00:00Z", true)]
    [InlineData("2028-02-29T10:00:00.123456789+05:30", true)]
    [InlineData("2028-02-29T10:00:00-04:00", true)]
    [InlineData("2027-02-29T10:00:00Z", false)]
    [InlineData("2028-02-30T10:00:00Z", false)]
    [InlineData("2028-02-29T10:00Z", false)]
    [InlineData("2028-02-29T10:00:00", false)]
    [InlineData("2028-02-29T10:00:00+0530", false)]
    [InlineData("2028-02-29T10:00:00+24:59", false)]
    [InlineData("2028-02-29T24:00:00Z", false)]
    [InlineData("2028-02-29T10:00:00.Z", false)]
    [InlineData("2028-02-29T10:00:00.aZ", false)]
    public void RoutineTimesRequireRealCalendarDaysSecondsAndAnExplicitOffset(string input, bool valid)
    {
        var error = RoutineRow.InputError(new("p1", "Wait until", "date"), input);
        Assert.Equal(valid, error.Length == 0);
    }

    [Fact]
    public void LongOrMultilineRoutineTargetsCannotBeSilentlyShortened()
    {
        var field = new ActivityRoutineParameter("p1", "Repository", "repository");
        Assert.Empty(RoutineRow.InputError(field, new string('a', 160)));
        Assert.Contains("160", RoutineRow.InputError(field, new string('a', 161)));
        Assert.Contains("one line", RoutineRow.InputError(field, "owner/repo\r\nother/repo"));
    }

    [Theory]
    [InlineData("build demo/app 0123456789abcdef0123456789abcdef01234567 SDK check", true)]
    [InlineData("build demo/app @1 SDK check", false)]
    [InlineData("build demo/app main SDK check", false)]
    [InlineData("build demo/app 0123456789ABCDEF0123456789abcdef01234567 SDK check", false)]
    [InlineData("build demo/app 0123456789abcdef0123456789abcdef01234567 SDK  check", false)]
    [InlineData("build demo/app 0123456789abcdef0123456789abcdef01234567 SDK check ", false)]
    [InlineData("build demo/app 0123456789abcdef0123456789abcdef01234567 SDK\u2028check", false)]
    [InlineData("build demo/app 0123456789abcdef0123456789abcdef01234567 SDK\tcheck", false)]
    [InlineData("build demo/app 0123456789abcdef0123456789abcdef01234567 SDK\u00A0check", false)]
    [InlineData("build demo/app 0123456789abcdef0123456789abcdef01234567", false)]
    [InlineData("build app 0123456789abcdef0123456789abcdef01234567 SDK check", false)]
    [InlineData("release demo/app v1", false)]
    [InlineData("build demo/app 0123456789abcdef0123456789abcdef01234567 SDK check\nworkflow other", false)]
    [InlineData("dispatch demo/app 1 v1.0 0123456789abcdef0123456789abcdef01234567", false)]
    public async Task AdviceCanOnlySuggestAnExactReadOnlyBuildAgainstTheReviewedDraft(string check, bool valid)
    {
        using var server = new TestServer();
        var vm = server.Create();
        await vm.RefreshAsync(default);
        await vm.LoadBriefingAsync(vm.Destinations[0], default);
        var old = vm.Briefing!;
        var advice = new ActivityAdvice("advice", "Check", "Review", [], check);
        Assert.Null(vm.SuggestedCheck(old, advice, "Review"));
        server.Snapshot = server.Snapshot with { ContextualAdvice = true, Learning = true };
        await vm.LoadBriefingAsync(vm.Destinations[0], default);
        Assert.Null(vm.SuggestedCheck(old, advice, "Review"));
        var reviewed = vm.Briefing!;
        var original = reviewed.Editor!.Steps;
        const string line = "sync demo/app 0123456789abcdef0123456789abcdef01234567 main";
        const string commit = "0123456789abcdef0123456789abcdef01234567";
        string[] targets =
        [
            line,
            $"build demo/app {commit} API compatibility",
            $"published demo/app v1.0.0 {commit}",
            $"provenance demo/app sdk@1.0.0 latest {commit}",
            $"merged demo/app#2 {new string('a', 40)} main {commit}",
            $"dependency demo/app {commit} packages/core sdk@1.0.0"
        ];
        foreach (var target in targets)
            Assert.Equal(valid ? check : null, vm.SuggestedCheck(reviewed, advice, target));

        Assert.Equal(valid ? check : null, vm.SuggestedCheck(reviewed, advice, "after none: " + line));
        Assert.Null(vm.SuggestedCheck(reviewed, advice, "Review"));
        Assert.Null(vm.SuggestedCheck(reviewed, advice, line.Replace("demo/app", "demo/other")));
        Assert.Null(vm.SuggestedCheck(reviewed, advice, line.Replace("demo/app", "demo/app#wrong")));
        Assert.Null(vm.SuggestedCheck(reviewed, advice, $"merged demo/app {new string('a', 40)} main {commit}"));
        Assert.Null(vm.SuggestedCheck(reviewed, advice, $"merged demo/app#bad {new string('a', 40)} main {commit}"));
        Assert.Null(vm.SuggestedCheck(reviewed, advice, "after review: " + line));
        Assert.Null(vm.SuggestedCheck(reviewed, advice, "after 1: " + line));
        Assert.Equal(valid ? check : null, vm.SuggestedCheck(reviewed, advice, "Review\nafter 1: " + line));
        var older = line.Replace("0123", "abcd");
        Assert.Null(vm.SuggestedCheck(reviewed, advice, older));
        Assert.Null(vm.SuggestedCheck(reviewed, advice, line + "\n" + older));
        Assert.Null(vm.SuggestedCheck(reviewed, advice, line + "\nafter 1: " + check));
        Assert.Null(vm.SuggestedCheck(reviewed, advice, check));
        Assert.Equal(original, reviewed.Editor.Steps);
        Assert.Equal(0, server.BriefingWrites);
        Assert.Equal(0, server.Commands);
    }

    [Fact]
    public async Task HistoryAdvancesOpaqueCursorAndStopsOnRepeatedPage()
    {
        using var server = new TestServer { Paged = true };
        var vm = server.Create();
        await vm.ChangeSectionAsync(ActivitySection.History, default);
        Assert.True(vm.HasMore);
        Assert.Single(vm.Rows);
        await vm.LoadMoreAsync(default);
        Assert.False(vm.HasMore);
        Assert.Collection(vm.Rows,
            row => Assert.Equal("assignment", row.Item.Id),
            row => Assert.Equal("second", row.Item.Id));
    }

    [Fact]
    public async Task OverlappingPagesUseTheNewestRevisionBeforeApplyingDestinationFilters()
    {
        using var server = new TestServer { Paged = true };
        var vm = server.Create();
        await vm.ChangeSectionAsync(ActivitySection.History, default);
        vm.ChooseDestination(new("Personal"));
        Assert.Single(vm.Rows);

        server.Plan = server.Plan with { Revision = 8, ProjectId = "project" };
        await vm.LoadMoreAsync(default);
        Assert.Empty(vm.Rows);
        vm.ChooseDestination(new("Project", "project"));
        Assert.Equal(8, vm.Rows.Single(row => row.Item.Id == "assignment").Item.Revision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(null)]
    public async Task EditingAPausedAssignmentPreservesItsChangeLimit(int? limit)
    {
        using var server = new TestServer();
        server.Plan = server.Plan with { Status = "paused", Actions = ["resume"], ChangeLimit = limit };
        var vm = server.Create();
        await vm.RefreshAsync(default, "assignment");

        var draft = vm.Revision(vm.Selected!.Assignment!);
        Assert.NotNull(draft);
        Assert.Equal(limit, draft.ChangeLimit);
        Assert.True(draft.DestinationLocked);
        Assert.Equal(new AssignmentRevision("assignment", server.Plan.Revision), draft.Replaces);
    }

    [Fact]
    public void LinkedReleaseUsesMatchingRepositoryAndTagOnly()
    {
        var policy = new DelegationCapabilities(true, "execute", true, 16) { ReleaseActions = ["publish"] };
        var readOnly = ReleaseStep.Available(policy, false);
        Assert.DoesNotContain(readOnly, step => step.Kind == "publish");
        Assert.Contains(readOnly, step => step.Kind == "provenance");
        var step = ReleaseStep.Available(policy, true).Single(item => item.Kind == "publish");
        var previous = new[]
        {
            $"merge demo/app#4 {new string('a', 40)} main {new string('b', 40)}",
            "tag demo/app v1.2.3 @1",
            "draft-release demo/app v1.2.3 @1"
        };
        var values = new Dictionary<ReleaseField, string>
        {
            [ReleaseField.Repository] = "demo/app", [ReleaseField.Tag] = "v1.2.3",
            [ReleaseField.Commit] = "@1", [ReleaseField.Draft] = "@3"
        };
        Assert.Equal("publish demo/app @3 v1.2.3 @1", step.Build(values, previous, out _));
        values[ReleaseField.Commit] = "@4";
        Assert.Null(step.Build(values, previous, out _));
        values[ReleaseField.Commit] = "@1";
        values[ReleaseField.Repository] = "demo/other";
        Assert.Null(step.Build(values, previous, out _));
        values[ReleaseField.Repository] = "demo/app";
        values[ReleaseField.Tag] = "v1.2.4";
        Assert.Null(step.Build(values, previous, out _));
        values[ReleaseField.Tag] = "v1.2.3\nmerge demo/other";
        Assert.Null(step.Build(values, previous, out _));
    }

    [Fact]
    public async Task AppointmentOptionsArePersonalOnlyAndCannotInjectActionLinesIntoPlans()
    {
        using var server = new TestServer();
        var vm = server.Create();
        await vm.RefreshAsync(default);
        var starts = vm.Now.AddHours(3);
        var label = $"appointment {new string('a', 43)} 1 {starts:O}";
        server.Calendar = new([
            new(label, "Team rehearsal", starts),
            new(label, "Changed", starts.AddHours(2)),
            new(label + "\nworkflow test", "Malformed", starts)
        ], false);
        Assert.Empty((await vm.AppointmentsAsync(new("Project", "project"), default)).Options);
        Assert.Empty((await vm.AppointmentsAsync(new("Assistant", null, "assistant"), default)).Options);
        Assert.Equal(0, server.CalendarReads);
        var result = await vm.AppointmentsAsync(new("Personal"), default);
        var choice = Assert.Single(result.Options);
        Assert.Equal(label, choice.Label);
        Assert.Contains("Team rehearsal", choice.Display);
        Assert.Contains("unavailable", result.Note);
        Assert.Equal(1, server.CalendarReads);
        Assert.Null(vm.Draft);
        var moved = new ActivityDraft("Review the meeting", choice.Label, "track", new("Project", "p"), 1);
        Assert.Contains("Personal", moved.Validate(server.Policy));
    }

    [Fact]
    public async Task AcknowledgmentIsOfferedOnlyWhenReturnedByTheServer()
    {
        using var server = new TestServer();
        server.Plan = server.Plan with { Status = "completed", Actions = ["stop", "wrong_context"] };
        var vm = server.Create();
        await vm.RefreshAsync(default, "assignment");
        Assert.Equal("Stop follow-up checks", Assert.Single(vm.Decisions).Label);
        await vm.DecideAsync(vm.Selected!.Assignment!, "acknowledge", default);
        Assert.Equal(0, server.Commands);
        server.Plan = server.Plan with { Actions = ["acknowledge"] };
        await vm.RefreshAsync(default);
        Assert.Equal("Acknowledge reminder", Assert.Single(vm.Decisions).Label);
        await vm.DecideAsync(vm.Selected!.Assignment!, "acknowledge", default);
        Assert.Equal(1, server.Commands);
    }

    [Fact]
    public async Task PrivatePatchMustMatchTheCurrentlyAuthorizedRevision()
    {
        using var server = new TestServer();
        var patch = new DelegationStep("patch repo", "patch", "verified", "Private preview", null) { Patch = "+ example" };
        server.Plan = server.Plan with { Steps = [patch], Status = "completed", Actions = ["audit", "wrong_result", "unknown"] };
        var vm = server.Create();
        await vm.RefreshAsync(default, "assignment");
        Assert.Equal("audit", Assert.Single(vm.Decisions).Command);
        Assert.Equal("wrong_result", Assert.Single(vm.Selected!.Feedback).Command);
        var evidence = Assert.Single(vm.Selected.Evidence);
        Assert.Equal(patch.Patch, await vm.ReadPatchAsync(evidence, default));
        server.Plan = server.Plan with { Revision = server.Plan.Revision + 1 };
        Assert.Null(await vm.ReadPatchAsync(evidence, default));
        Assert.Contains("changed", vm.Message);
        Assert.False(new ActivityEvidence(patch with { Status = "blocked" }, 1).HasPatch);
        Assert.True(new ActivityEvidence(patch with { Patch = new string('a', 131072) }, 1).HasPatch);
        Assert.False(new ActivityEvidence(patch with { Patch = new string('é', 65537) }, 1).HasPatch);
    }

    [Fact]
    public async Task ReviewedPatchStartsAnEditableDraftInItsOriginalScope()
    {
        using var server = new TestServer();
        const string id = "726271bd-161f-4024-b65c-4b08ae800000";
        var step = new DelegationStep("after none: patch org/client SHA sdk@1.2.3", "patch", "verified", "diff", null)
        {
            Patch = "+sdk"
        };
        server.Plan = server.Plan with
        {
            SourceId = id, Id = id, Permission = "prepare", Result = "Private diff", Steps = [step],
            ProjectId = "project", Status = "completed", Actions = []
        };
        var vm = server.Create();
        await vm.RefreshAsync(default, id);
        Assert.Null(vm.PatchDraft(Assert.Single(vm.Selected!.Evidence)));
        server.Policy = server.Policy with { ReleaseActions = ["apply-patch"] };
        await vm.RefreshAsync(default, id);
        var draft = vm.PatchDraft(Assert.Single(vm.Selected!.Evidence));
        Assert.NotNull(draft);
        Assert.Equal($"apply-patch org/client {id} 1 gaia/deps-726271bd-1", draft.Steps);
        var source = ActivityDraft.DraftTarget(draft.Steps);
        Assert.Equal("draft-pr org/client gaia/deps-726271bd-1", source);
        Assert.True(ActivityDraft.ValidBase(source!, "develop"));
        Assert.False(ActivityDraft.ValidBase(source!, "gaia/deps-726271bd-1"));
        Assert.False(ActivityDraft.ValidBase(source!, "main\nother"));
        Assert.Null(ActivityDraft.DraftTarget(draft.Steps + "\nsecond line"));
        Assert.True(draft.DestinationLocked);
        Assert.Equal("project", draft.Destination.ProjectId);
        Assert.Equal("review", draft.Permission);
        Assert.Equal(0, server.Commands);
    }

    [Fact]
    public async Task ReleaseRequiresAllVerbsAndReadablePatchBeforeAuthorization()
    {
        using var server = new TestServer();
        var merge = new DelegationStep("merge org/repo#42", "merge", "pending", "Merge release", null);
        var patch = new DelegationStep("apply-patch org/repo", "apply-patch", "pending", "Apply SDK", null) { Patch = "+ sdk" };
        server.Plan = server.Plan with
        {
            Status = "proposed", Permission = "release", Steps = [merge, patch], Actions = ["authorize", "start"]
        };
        server.Policy = server.Policy with { ReleaseActions = ["merge", "apply-patch"] };
        var vm = server.Create();
        await vm.RefreshAsync(default, "assignment");
        Assert.Empty(vm.Decisions);
        Assert.DoesNotContain("release", ActivityDraft.Permissions(vm.Capabilities));
        Assert.True(vm.Allows(server.Plan with { Status = "review" }, "approve"));

        server.Policy = server.Policy with { Releases = true };
        await vm.RefreshAsync(default, "assignment");
        Assert.Equal("Review release plan", Assert.Single(vm.Decisions).Label);
        Assert.Equal(patch.Patch, await vm.ReadPatchAsync(vm.Selected!.Evidence.Last(), default));
        Assert.False(vm.Allows(server.Plan with { Steps = [patch with { Patch = null }] }, "authorize"));
        foreach (var kind in new[] { "manual", "appointment", "remind", "workflow", "unknown", "publish" })
            Assert.False(vm.Allows(server.Plan with { Steps = [merge, patch with { Kind = kind }] }, "authorize"));

        Assert.Contains("release", ActivityDraft.Permissions(vm.Capabilities));
        server.Policy = server.Policy with { Frozen = true };
        await vm.RefreshAsync(default, "assignment");
        Assert.Empty(vm.Decisions);
    }

    [Fact]
    public async Task OwnerLimitCanOnlyNarrowTheServerPolicyAndCannotOverwriteANewerRevision()
    {
        using var server = new TestServer();
        server.Policy = server.Policy with
        {
            DailyChangeLimit = 4, DailyChangesUsed = 2, ContextAvailable = true, ContextAllowed = true
        };
        var vm = server.Create();
        await vm.RefreshAsync(default);
        var reviewed = vm.Capabilities!;
        Assert.True(vm.CanSetPolicy);
        await vm.SetPolicyAsync(reviewed, 5, true, default);
        Assert.Equal(0, server.Policy.PolicyRevision);
        await vm.SetPolicyAsync(reviewed, 0, false, default);
        Assert.Equal(0, vm.Capabilities!.OwnerDailyLimit);
        Assert.False(vm.CanClaim);
        await vm.SetPolicyAsync(reviewed, null, true, default);
        Assert.Equal(1, server.Policy.PolicyRevision);
        server.Policy = server.Policy with { PolicyRevision = 2 };
        await vm.SetPolicyAsync(vm.Capabilities!, null, true, default);
        Assert.Contains("another device", vm.Message);
        Assert.Equal(2, vm.Capabilities!.PolicyRevision);
        Assert.False(vm.CanClaim);
        await vm.SetPolicyAsync(vm.Capabilities!, null, true, default);
        Assert.Null(vm.Capabilities!.OwnerDailyLimit);
        Assert.True(vm.CanClaim);
    }

    [Theory]
    [InlineData("published", "Check published release")]
    [InlineData("sync", "Check branch sync")]
    [InlineData("build", "Check build")]
    public void ReleaseChecksShowTheExactTargetAndAReadableHeading(string kind, string title)
    {
        var label = $"{kind} demo/app {new string('c', 40)} develop";
        var check = new ActivityEvidence(new(label, kind, "pending", "Check the pinned target.", null), 2);
        Assert.Equal($"2. {title}", check.Title);
        Assert.Equal(label, check.Target);
        Assert.Null(check.Operation);
        var manual = new ActivityEvidence(check.Step with { Kind = "manual" }, 2);
        Assert.Equal($"2. {label}", manual.Title);
        Assert.Empty(manual.Target);
    }

    [Fact]
    public async Task PinnedArtifactIsReadOnlyAndCannotAuthorizeAnUnreviewedWorkflow()
    {
        using var server = new TestServer();
        var vm = server.Create();
        await vm.RefreshAsync(default, "assignment");
        var label = $"artifact name@1.2.3 sha512-{Convert.ToBase64String(new byte[64])}";
        var check = new DelegationStep(label, "artifact", "pending", "Check exact bytes", null);
        var workflow = server.Plan.Steps[0];
        var track = server.Plan with { Permission = "track", Status = "proposed", Steps = [check] };
        Assert.True(vm.Allows(track, "start"));
        foreach (var kind in new[] { "ready", "merged", "sync", "published", "build", "dependency", "patch" })
            Assert.True(vm.Allows(track with { Steps = [check with { Kind = kind }] }, "start"));
        Assert.False(vm.Allows(track with { Steps = [check, workflow] }, "start"));
        Assert.False(vm.Allows(track with { Steps = [check with { Kind = "unknown" }] }, "start"));
        Assert.False(vm.Allows(server.Plan with { Steps = [check, workflow] }, "approve"));
        var verified = check with { Status = "verified" };
        Assert.True(vm.Allows(server.Plan with { Steps = [verified, workflow] }, "approve"));
        Assert.False(vm.Allows(server.Plan with { Steps = [verified, workflow with { Version = null }] }, "approve"));
        Assert.False(vm.Allows(server.Plan with { AssistantId = "another" }, "approve"));
    }

    [Fact]
    public void PersonalStepRestrictionsPrecedeStepLimitsAndRejectReplacements()
    {
        var policy = new DelegationCapabilities(true, "execute", true, 1, Reminders: true, SelectedReminders: true);
        var draft = new ActivityDraft("Review", "appointment check\nremind tomorrow", "selected", new("Project", "p"), 1);
        Assert.StartsWith("Choose Personal or remove the appointment", draft.Validate(policy), StringComparison.Ordinal);

        var personal = draft with { Destination = new("Personal") };
        Assert.StartsWith("Use up to 1 steps", personal.Validate(policy), StringComparison.Ordinal);
        var replacement = personal with { Replaces = new("existing", 1) };
        Assert.StartsWith("Choose Personal and create a new assignment", replacement.Validate(policy), StringComparison.Ordinal);

        foreach (var step in new[] { "remind", "workflow", "draft-pr" })
        {
            var multiple = personal with { Steps = $"{step} first\nremind tomorrow" };
            Assert.StartsWith("End with one reminder", multiple.Validate(policy), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task SelectedReminderRequiresAnExplicitCommandAndOnePersonalAction()
    {
        using var server = new TestServer();
        var vm = server.Create();
        const string label = "remind 2027-01-15T15:00:00Z Review notes";
        var step = new DelegationStep(label, "remind", "pending", "Private reminder", null);
        var local = new ActivityEvidence(step, 2).Title;
        Assert.Contains("local time", local, StringComparison.Ordinal);
        Assert.Contains("Review notes", local, StringComparison.Ordinal);
        var draft = new ActivityDraft("Review", label, "selected", new("Personal"), 1);
        Assert.NotEmpty(draft.Validate(server.Policy));
        server.Policy = server.Policy with { Reminders = true, SelectedReminders = true };
        Assert.Empty(draft.Validate(server.Policy));
        Assert.NotEmpty((draft with { Steps = $"workflow abc\n{label}" }).Validate(server.Policy));
        Assert.NotEmpty((draft with { Destination = new("Project", "p") }).Validate(server.Policy));
        server.Plan = server.Plan with
        {
            Status = "proposed", Actions = ["authorize", "start"], Permission = "selected",
            Steps = [step]
        };
        await vm.RefreshAsync(default, "assignment");
        Assert.Equal("authorize", Assert.Single(vm.Decisions).Command);
        Assert.False(vm.Allows(server.Plan with { AssistantId = "assistant" }, "authorize"));
        await vm.DecideAsync(vm.Selected!.Assignment!, "start", default);
        Assert.Equal(0, server.Commands);
        await vm.DecideAsync(vm.Selected!.Assignment!, "authorize", default);
        Assert.Equal(1, server.Commands);
        await vm.SetFrozenAsync(vm.Capabilities!, default);
        Assert.Empty(vm.Decisions);
        await vm.SetFrozenAsync(vm.Capabilities!, default);
        Assert.True(vm.Allows(server.Plan with { Status = "review" }, "approve"));
    }

    [Fact]
    public async Task FreezeUsesCurrentPolicyRevisionAndCannotAuthorizeAnyNewAction()
    {
        using var server = new TestServer();
        var vm = server.Create();
        await vm.RefreshAsync(default, "assignment");
        var before = vm.Capabilities!;
        Assert.True(vm.CanFreeze);
        Assert.Equal("approve", Assert.Single(vm.Decisions).Command);
        await vm.SetFrozenAsync(before, default);
        Assert.True(vm.Capabilities!.Frozen);
        Assert.Empty(vm.Decisions);
        await vm.DecideAsync(vm.Selected!.Assignment!, "approve", default);
        Assert.Equal(0, server.Commands);

        await vm.SetFrozenAsync(before, default);
        Assert.True(server.Policy.Frozen);
        await vm.SetFrozenAsync(vm.Capabilities, default);
        Assert.False(server.Policy.Frozen);
        Assert.Equal(2, server.Policy.PolicyRevision);
        Assert.Equal("approve", Assert.Single(vm.Decisions).Command);
    }

    [Theory]
    [InlineData("remind")]
    [InlineData("draft-pr")]
    [InlineData("artifact")]
    [InlineData("future-effect")]
    public async Task WorkflowPermissionAloneDoesNotApproveOtherKinds(string kind)
    {
        using var server = new TestServer();
        server.Plan = server.Plan with { Steps = [new("Step", kind, "pending", "Details", null)] };
        var vm = server.Create();
        await vm.RefreshAsync(default, "assignment");
        Assert.Empty(vm.Decisions);
        await vm.DecideAsync(vm.Selected!.Assignment!, "approve", default);
        Assert.Equal(0, server.Commands);
    }

    [Fact]
    public async Task OwnerDecisionIsFetchedAgainAfterConflictAndNeverAppliedTwice()
    {
        using var server = new TestServer();
        var vm = server.Create();
        await vm.RefreshAsync(default, "assignment");
        var before = vm.Selected!.Assignment!;
        Assert.Equal("approve", Assert.Single(vm.Selected.Decisions).Command);

        server.Plan = before with { Revision = 8, Status = "running", Actions = ["check"] };
        server.FailDecision = HttpStatusCode.Conflict;
        await vm.DecideAsync(before, "approve", default);
        Assert.Equal(8, vm.Selected!.Assignment!.Revision);
        Assert.Contains("changed", vm.Message);
        Assert.Equal(1, server.Commands);
        await vm.DecideAsync(before, "approve", default);
        await vm.DecideAsync(vm.Selected.Assignment, "approve", default);
        await vm.DecideAsync(vm.Selected.Assignment, "new-action", default);
        Assert.Equal(1, server.Commands);
    }

    [Fact]
    public async Task LostResponseBlocksActionsUntilRefreshAndReusesRequestIdentity()
    {
        using var server = new TestServer();
        var vm = server.Create();
        await vm.RefreshAsync(default, "assignment");
        var before = vm.Selected!.Assignment!;
        server.FailDecision = HttpStatusCode.ServiceUnavailable;
        await vm.DecideAsync(before, "approve", default);
        Assert.False(vm.Online);
        Assert.False(vm.CanAct);
        Assert.Contains("outcome", vm.Message);
        var first = server.RequestId;

        await vm.DecideAsync(before, "approve", default);
        Assert.Equal(1, server.Commands);
        server.FailDecision = null;
        await vm.RefreshAsync(default);
        Assert.Equal(1, server.Commands);
        await vm.DecideAsync(vm.Selected!.Assignment!, "approve", default);
        Assert.Equal(first, server.RequestId);
        Assert.Equal(2, server.Commands);
    }

    [Fact]
    public async Task PartialResultsKeepRowsDistinctAndExcludeOtherDestinations()
    {
        using var server = new TestServer();
        var vm = server.Create();
        await vm.RefreshAsync(default);
        Assert.Equal(2, vm.Rows.Count);
        Assert.Equal("Needs you", vm.Rows[0].Heading);
        Assert.Equal("Waiting", vm.Rows[1].Heading);
        Assert.Contains("workflow", vm.Health);

        vm.ChooseDestination(new("Project", "project"));
        Assert.Equal("second", Assert.Single(vm.Rows).Item.Id);
        vm.ChooseDestination(new("Personal"));
        Assert.Equal("assignment", Assert.Single(vm.Rows).Item.Id);

        server.FailFeed = true;
        await vm.RefreshAsync(default);
        Assert.False(vm.CanAct);
        Assert.False(vm.CanDelegate);
        Assert.Single(vm.Rows);
        Assert.NotEmpty(vm.Checked);
        Assert.Empty(vm.Empty);
    }

    [Fact]
    public async Task AccountChangeDuringReadClearsStateAndRejectsOldDecisions()
    {
        using var server = new TestServer();
        var vm = server.Create();
        await vm.RefreshAsync(default, "assignment");
        var before = vm.Selected!.Assignment!;
        server.SwitchOnRead = true;
        await vm.RefreshAsync(default);
        Assert.False(vm.Current);
        Assert.False(vm.CanAct);
        Assert.Empty(vm.Rows);
        Assert.Null(vm.Selected);
        await vm.DecideAsync(before, "approve", default);
        Assert.Equal(0, server.Commands);
    }

    [Fact]
    public async Task DraftHonorsServicePermissionsAndUsesServerTimeRatherThanDeviceTime()
    {
        using var server = new TestServer();
        var vm = server.Create();
        await vm.RefreshAsync(default);
        var draft = new ActivityDraft("Personal test", "Check notes\nClose release", "review", new("Personal"), 1);
        server.Policy = new(true, "prepare", true, 16);
        await vm.RefreshAsync(default);
        await vm.ProposeAsync(draft, default);
        Assert.Null(vm.Proposal);
        Assert.Contains("permission", vm.Message);
        Assert.Empty(ActivityDraft.Permissions(new(true, "future", true, 10)));
        await vm.ProposeAsync(draft with { Permission = "track" }, default);
        Assert.NotNull(vm.Proposal);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddDays(1), server.ExpiresAt);
        server.Time.Now = server.Time.Now.AddHours(3);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddHours(3), vm.Now);
    }

    [Fact]
    public void ActivityLinkRequiresAnExactCurrentOwnerEntryAndCannotBeTreatedAsChat()
    {
        const string assignment = "b2544d40-1066-4dbe-90ed-ba8bd4e0c9e2";
        var item = new NotificationItem
        {
            Id = "notice", Type = "activity.updated", UserId = "current",
            Action = new NotificationAction { Type = "open_activity", TargetId = assignment }
        };
        var link = AppNotificationTarget.Parse(JsonSerializer.Serialize(new
        {
            url = $"/activity/{assignment}", notificationId = item.Id, notificationType = item.Type
        }));
        Assert.Equal("activity", link.Kind);
        Assert.True(link.MatchesActivity("current", [item]));
        Assert.False(link.MatchesActivity("other", [item]));
        item.Archived = true;
        Assert.False(link.MatchesActivity("current", [item]));
        Assert.Equal("notifications", AppNotificationTarget.Parse("{\"url\":\"/activity/../unauthorized\"}").Kind);
    }

    [Fact]
    public async Task BriefingProbeIsOptionalAndReadingDoesNotMarkReviewed()
    {
        using var server = new TestServer { MissingBriefing = true };
        var vm = server.Create();
        await vm.RefreshAsync(default);
        await vm.LoadBriefingAsync(vm.Destinations[0], default, probe: true);
        Assert.True(vm.Online);
        Assert.False(vm.SupportsBriefing);
        Assert.NotEmpty(vm.Rows);
        Assert.Null(vm.Briefing);

        server.MissingBriefing = false;
        await vm.LoadBriefingAsync(vm.Destinations[0], default);
        Assert.True(vm.SupportsBriefing);
        Assert.True(vm.Briefing!.CanMark);
        Assert.Equal(0, server.BriefingWrites);
        Assert.DoesNotContain("?", server.BriefingPath);
    }

    [Fact]
    public async Task ChangedAuthorityOnTheSamePlanCannotReuseTheReviewedEditor()
    {
        using var server = new TestServer();
        var vm = server.Create();
        await vm.RefreshAsync(default);
        await vm.LoadBriefingAsync(vm.Destinations[0], default);
        var prior = vm.Briefing!;
        prior.Editor!.Steps = "Keep this in the original draft";
        var plan = server.Snapshot.Plan!;
        server.Snapshot = server.Snapshot with { Plan = plan with { ChangeLimit = (plan.ChangeLimit ?? 0) + 1 } };
        await vm.LoadBriefingAsync(prior.Destination, default);
        Assert.NotSame(prior.Editor, vm.Briefing!.Editor);
        Assert.NotEqual(prior.Editor.Steps, vm.Briefing.Editor!.Steps);
        Assert.False(await vm.ProposeBriefingPlanAsync(prior, default));
        Assert.Equal(0, server.BriefingWrites);
    }

    [Fact]
    public async Task ConflictRefreshesOnlyTheReviewedDestinationAndPreservesUnsentEdits()
    {
        using var server = new TestServer { BriefingConflict = true };
        var vm = server.Create();
        await vm.RefreshAsync(default);
        var scope = new ActivityDestination("Project/Assistant", Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await vm.LoadBriefingAsync(scope, default);
        var first = vm.Briefing!;
        first.Editor!.Steps = "Keep me";
        server.Snapshot = server.Snapshot with { Revision = 4, Partial = ["insight"] };
        Assert.False(await vm.ChangeBriefingAsync(first, ActivityChange.MarkReviewed(first.State), default));
        Assert.Contains("changed", vm.Message);
        Assert.False(vm.Briefing!.CanMark);
        Assert.Contains("Briefing incomplete", vm.Briefing.Partial);
        Assert.Contains("Connected sources in Insights settings", vm.Briefing.Partial);
        Assert.Contains("Learned memory", vm.Briefing.Partial);
        Assert.Contains("sources checked", vm.Briefing.Summary);
        Assert.Equal(4, vm.Briefing.State.Revision);
        Assert.Equal("Keep me", vm.Briefing.Editor!.Steps);
        Assert.Equal($"?projectId={scope.ProjectId}&assistantId={scope.AssistantId}", server.BriefingPath);
        Assert.False(await vm.ChangeBriefingAsync(first, ActivityChange.Settings("all", true), default));
        Assert.Equal(1, server.BriefingWrites);

        await vm.LoadBriefingAsync(vm.Destinations[0], default);
        Assert.NotEqual("Keep me", vm.Briefing.Editor!.Steps);
        vm.Briefing.Editor.Steps = "Personal notes";
        await vm.LoadBriefingAsync(scope, default);
        Assert.Equal("Keep me", vm.Briefing!.Editor!.Steps);
        Assert.Equal(scope, vm.DraftDestination(true));
        Assert.Equal(vm.Destinations[0], vm.DraftDestination(false));
        await vm.LoadBriefingAsync(vm.Destinations[0], default);
        Assert.Equal("Personal notes", vm.Briefing!.Editor!.Steps);
        server.Snapshot = server.Snapshot with
        {
            Plan = server.Snapshot.Plan! with { Id = Guid.NewGuid().ToString(), Steps = ["Replacement"] }
        };
        await vm.LoadBriefingAsync(scope, default);
        Assert.Equal("Replacement", vm.Briefing!.Editor!.Steps);
        server.SwitchOnRead = true;
        await vm.LoadBriefingAsync(vm.Destinations[0], default);
        Assert.Null(vm.Briefing);
        Assert.False(vm.Current);
    }

    [Fact]
    public async Task AnIncompleteOptionalResponseKeepsTheLegacyActivityFeedAvailable()
    {
        using var server = new TestServer();
        var vm = server.Create();
        await vm.RefreshAsync(default);
        server.Snapshot = server.Snapshot with { Partial = null! };
        await vm.LoadBriefingAsync(vm.Destinations[0], default, probe: true);
        Assert.True(vm.Online);
        Assert.NotEmpty(vm.Rows);
        Assert.False(vm.SupportsBriefing);
        Assert.Null(vm.Briefing);
    }

    [Fact]
    public async Task EditedDraftRequiresAnExplicitSeparateStartAndNeverReplaysDispatchedSteps()
    {
        using var server = new TestServer();
        var id = Guid.NewGuid().ToString();
        server.Plan = server.Plan with
        {
            Id = id, SourceId = id, Status = "proposed", Actions = ["start"], Permission = "track",
            Steps = [new("Read notes", "manual", "pending", "", null)]
        };
        var vm = server.Create();
        await vm.RefreshAsync(default);
        await vm.LoadBriefingAsync(vm.Destinations[0], default);
        var view = vm.Briefing!;
        view.Editor!.Steps = "Read notes\nafter 2: Check results";
        Assert.False(await vm.ProposeBriefingPlanAsync(view, default));
        Assert.Contains("earlier", vm.Message);
        Assert.Equal(0, server.BriefingWrites);

        view.Editor.Steps = "Read notes";
        server.Snapshot = server.Snapshot with { Revision = 4, Plan = null, ProposalId = id };
        Assert.True(await vm.ProposeBriefingPlanAsync(view, default));
        Assert.Equal(1, server.BriefingWrites);
        Assert.Equal(0, server.Commands);
        Assert.Equal("proposed", vm.Selected!.Assignment!.Status);
        Assert.Contains(vm.Decisions, d => d.Command == "start");
        Assert.False(vm.CanSaveRoutine);
        Assert.False(vm.CanReplan);
        server.Plan = server.Plan with
        {
            Status = "failed",
            Steps = [new("workflow", "workflow", "failed", "", null, AuthorizedAt: DateTimeOffset.UtcNow)]
        };
        await vm.RefreshAsync(default);
        Assert.False(vm.CanReplan);
        server.Plan = server.Plan with
        {
            Status = "completed", NeedsYou = true,
            Steps = [new("workflow", "workflow", "verified", "", server.Time.Now, AuthorizedAt: server.Time.Now)]
        };
        await vm.RefreshAsync(default);
        Assert.False(vm.CanSaveRoutine);
        server.Plan = server.Plan with { NeedsYou = false };
        await vm.RefreshAsync(default);
        Assert.True(vm.CanSaveRoutine);
        Assert.True(vm.CanReplan);
    }

    [Fact]
    public async Task SavingARoutineRechecksTheSourceAndExplainsAnIneligibleOrAlreadySavedResult()
    {
        using var server = new TestServer { BriefingConflict = true };
        var id = Guid.NewGuid().ToString();
        server.Plan = server.Plan with
        {
            Id = id, SourceId = id, Status = "completed", NeedsYou = false,
            Steps = [new("Read notes", "manual", "confirmed", "", server.Time.Now)]
        };
        var vm = server.Create();
        await vm.RefreshAsync(default);
        await vm.LoadBriefingAsync(vm.Destinations[0], default);
        Assert.True(await vm.OpenLinkedAssignmentAsync(vm.Briefing!, id, default));
        var selected = vm.Selected!.Assignment!;
        Assert.False(await vm.SaveRoutineAsync(vm.Briefing!, selected with { Revision = 1 }, "Read notes", default));
        Assert.Equal(0, server.BriefingWrites);
        Assert.False(await vm.SaveRoutineAsync(vm.Briefing!, selected, "Read notes", default));
        Assert.Equal(1, server.BriefingWrites);
        Assert.Contains("Saved routines", vm.Message);
        Assert.Contains("feedback or audit warnings", vm.Message);
    }

    [Fact]
    public void DraftShowsLocalReceiptTimeWithoutChangingEvidenceOrUnknownFormats()
    {
        const string receipt = "Review · confirmed · 2026-12-16T21:45:23.045Z";
        const string explanation = "Reviewed · manually";
        var plan = new ActivityPlan("id", "Release", ["Check"], [], [receipt, explanation], [], "track");
        var editor = new ActivityPlanEditor(plan);
        var time = new DateTimeOffset(2026, 12, 16, 21, 45, 23, TimeSpan.Zero);

        Assert.Equal($"Review · confirmed · {time.LocalDateTime:g}", editor.Evidence[0]);
        Assert.Equal(explanation, editor.Evidence[1]);
        Assert.Equal(receipt, plan.Preserved[0]);
        Assert.Equal("Not used yet", new RoutineRow(new("id", "Release", ["Check"], 0), true).Uses);
    }

    [Fact]
    public void VersionedRoutinesRespectOptOutAndSeparateVerifiedAndConfirmedResults()
    {
        using var server = new TestServer();
        var routine = new ActivityRoutine("id", "Release", ["Review the checks"], 1)
        {
            Enabled = false,
            Version = 2,
            History = [new(1, "Original")]
        };
        var state = server.Snapshot with
        {
            Planning = new(true, true, false, 1, 2),
            Reliability = new(2, 7, 0, 0, 1, 1),
            Routines = [routine],
            Recommendations = [new("id", 2, "Target changed", "Review")]
        };

        var briefing = new ActivityBriefing(new("Personal"), state, true);
        Assert.True(briefing.CanConfigure);
        Assert.True(briefing.HasRecommendations);
        Assert.Contains("2 verified", briefing.Reliability);
        Assert.Contains("7 owner-confirmed", briefing.Reliability);
        var row = Assert.Single(briefing.Routines);
        Assert.True(row.CanEdit && row.CanRestore);
        Assert.False(row.CanPlan);

        var legacy = new ActivityBriefing(new("Personal"), server.Snapshot, true);
        Assert.False(legacy.CanConfigure || legacy.HasRecommendations);
        Assert.Empty(legacy.Reliability);
    }

    [Fact]
    public void LongRoutinesKeepAllStepsAvailableWithoutPushingActionsOffScreen()
    {
        var original = new ActivityRoutine("id", "Release", ["Check release"], 1);
        var shortRow = new RoutineRow(original, true);
        Assert.False(shortRow.LongPreview);
        Assert.Equal("1. Check release", shortRow.ShortPreview);
        var steps = Enumerable.Range(1, 12).Select(i => $"Confirm milestone {i}").ToArray();
        var row = new RoutineRow(original with { Steps = steps }, true);
        Assert.True(row.LongPreview);
        Assert.Empty(row.ShortPreview);
        Assert.Equal("Routine steps (12)", row.StepsTitle);
        Assert.EndsWith("12. Confirm milestone 12", row.Steps);
    }

    [Fact]
    public void AVersionOnlyShowsItsOwnSavedValuesAndRecentAssignmentsUseTheRecordedVersion()
    {
        var original = new ActivityRoutineVersion(1, "Original")
        {
            Enabled = false,
            Parameters = [new("p1", "Package", "package", "app@1.0.0"), new("p2", "Tag", "tag", " ")]
        };
        var execution = new ActivityRoutineExecution("id", 1, "Earlier", "completed", DateTimeOffset.UnixEpoch);
        var routine = new ActivityRoutine("id", "Release", ["Check release"], 2)
        {
            Version = 3,
            Parameters = [new("p1", "Package", "package", "app@2.0.0")],
            Executions = [execution, execution with { AssignmentId = "later", Version = 2, UpdatedAt = execution.UpdatedAt.AddDays(1) }]
        };

        var row = new RoutineRow(routine, true);
        Assert.Equal("later", row.Recent[0].Execution.AssignmentId);
        Assert.Contains("Version 2", row.Recent[0].OpenName);
        Assert.Contains("Version 1", row.Recent[^1].OpenName);
        var history = new RoutineRevisionRow(original);
        Assert.Equal("app@1.0.0", Assert.Single(history.Defaults).Value);
        Assert.Contains("Off", history.Caption);
        Assert.Contains("unavailable", new RoutineRevisionRow(new(1, "Legacy")).DefaultsLabel);
        Assert.False(new RoutineRow(routine with { Executions = null }, true).HasRecent);
    }

    [Fact]
    public void AReviewCoversEveryUpdateAndDependencyChecksLeaveOrdinaryTextAlone()
    {
        using var server = new TestServer();
        var view = new ActivityBriefing(new("Personal"), server.Snapshot with { Total = 12 }, true);
        Assert.Contains("all 12 updates", view.ReviewNote);
        var draft = view.Editor!;
        draft.Steps = "after lunch call Sam\nafter 1: pr team/app#1";
        Assert.Empty(draft.Validate(16));
        draft.Steps = "Check notes\nafter 1,1: pr team/app#1";
        Assert.Contains("only once", draft.Validate(16));
        draft.Steps = "Check notes\nCheck notes";
        Assert.Contains("distinct", draft.Validate(16));
    }

    [Fact]
    public void DeliveryExplainsTheCurrentDestinationWithoutChangingTheStoredPreference()
    {
        using var server = new TestServer();
        var saved = server.Snapshot with { Alerts = "all", Learning = true };
        var personal = AssignmentSettings.From(saved, new());
        Assert.True(personal.CanAlert);
        Assert.Contains("Spoken briefings", personal.DeliveryHelp);
        Assert.Equal("all", personal.DisplayMode);

        var project = AssignmentSettings.From(saved, new(Guid.NewGuid().ToString()));
        Assert.True(project.CanAlert);
        Assert.Contains("source", project.DeliveryHelp);
        Assert.Contains("Project alerts", project.DeliveryHelp);

        foreach (var parent in new[] { null, project.Scope.ProjectId })
        {
            var assistant = AssignmentSettings.From(saved, new(parent, Guid.NewGuid().ToString()));
            Assert.False(assistant.CanAlert);
            Assert.Equal("inbox", assistant.DisplayMode);
            Assert.Equal("all", assistant.Alerts);
            Assert.Contains("Inbox only", assistant.Summary);
            Assert.Contains("Learning on", assistant.Summary);
            Assert.Contains("unavailable", assistant.DeliveryHelp);
        }
    }

    [Fact]
    public async Task MarkReviewedUsesTheOriginalServerInstantAcrossMidnight()
    {
        using var server = new TestServer();
        server.Time.Now = server.Snapshot.AsOf;
        var vm = server.Create();
        await vm.RefreshAsync(default);
        await vm.LoadBriefingAsync(vm.Destinations[0], default);
        var view = vm.Briefing!;
        server.Time.Now = server.Time.Now.AddDays(45);
        Assert.Equal(view.State.AsOf.AddDays(45), server.Time.GetUtcNow());
        Assert.True(await vm.ChangeBriefingAsync(view, ActivityChange.MarkReviewed(view.State), default));
        Assert.Equal(view.State.AsOf, server.Seen);
        Assert.Equal(1, server.BriefingWrites);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch.AddYears(50);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class TestServer : HttpMessageHandler, IGaiaTokenProvider, IGaiaAuthorizationNotifications,
        IGaiaEndpointProvider, IGaiaAuthRefreshHandler
    {
        private readonly HttpClient http;

        public TestServer() => http = new(this, false);

        public string ApiBaseUrl => "https://owner.invalid/api/v1";

        public long AuthorizationGeneration { get; private set; }

        public event Action? AuthorizationChanged;

        public string? GetAccessToken() => "test";

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public bool SwitchOnRead { get; set; }

        public bool FailFeed { get; set; }

        public bool Paged { get; init; }

        public DelegationAppointments Calendar { get; set; } = new([], false);

        public int CalendarReads { get; private set; }

        public Clock Time { get; } = new();

        public HttpStatusCode? FailDecision { get; set; }

        public Guid RequestId { get; private set; }

        public DelegationCapabilities Policy { get; set; } = new(true, "execute", true, 16, PolicyRevision: 0, Workflows: true);

        public DateTimeOffset ExpiresAt { get; private set; }

        public int Commands { get; private set; }

        public bool MissingBriefing { get; set; }

        public bool BriefingConflict { get; init; }

        public int BriefingWrites { get; private set; }

        public DateTimeOffset? Seen { get; private set; }

        public string BriefingPath { get; private set; } = "";

        public ActivityContinuity Snapshot { get; set; } = new(3, new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero),
            [], 0, [], "inbox", false, [], [], [], [], Plan: new(Guid.NewGuid().ToString(), "Release",
                ["Check notes"], [], [], [], "track"));

        public Assignment Plan { get; set; } = new()
        {
            Source = "delegation", SourceId = "assignment", Id = "assignment", Title = "Release",
            Objective = "Release", Status = "review", Actions = ["approve", "unrecognized"], Permission = "review",
            NeedsYou = true, Revision = 7, ExpiresAt = DateTimeOffset.UnixEpoch.AddDays(1),
            Steps = [new("workflow 1", "workflow", "pending", "Version 1", null, 1)]
        };

        public ActivityViewModel Create() => new(new ActivityClient(http, this, this, this), this, this, clock: Time);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var segment = request.RequestUri!.Segments[^1];
            if (segment == Plan.SourceId)
                return Json(Plan);

            switch (segment)
            {
                case "continuity":
                    if (MissingBriefing)
                        return new(HttpStatusCode.NotFound);

                    if (SwitchOnRead)
                        AuthorizationGeneration++;

                    BriefingPath = request.RequestUri.Query;
                    if (request.Method == HttpMethod.Post)
                    {
                        BriefingWrites++;
                        if (BriefingConflict)
                            return new(HttpStatusCode.Conflict);

                        var fields = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                        if (fields.TryGetProperty("asOf", out var checkpoint))
                            Seen = checkpoint.GetDateTimeOffset();
                    }

                    return Json(Snapshot);
                case "capabilities":
                    return Json(Policy);
                case "appointments":
                    CalendarReads++;
                    return Json(Calendar);
                case "policy":
                    var patch = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
                    if (Policy.PolicyRevision != patch.GetProperty("revision").GetInt32())
                        return new(HttpStatusCode.Conflict);
                    if (patch.TryGetProperty("ownerDailyLimit", out var limit))
                        Policy = Policy with { OwnerDailyLimit = limit.Deserialize<int?>() };

                    if (patch.TryGetProperty("contextAllowed", out var allowed))
                        Policy = Policy with { ContextAllowed = allowed.GetBoolean(), Context = allowed.GetBoolean() };

                    Policy = Policy with { Frozen = patch.GetProperty("frozen").GetBoolean(), PolicyRevision = Policy.PolicyRevision + 1 };
                    return Json(Policy);
                case "activity":
                    if (SwitchOnRead)
                    {
                        AuthorizationGeneration++;
                        AuthorizationChanged?.Invoke();
                    }

                    var other = Plan with { Id = "second", ProjectId = "project", Status = "waiting", NeedsYou = false };
                    if (Paged)
                    {
                        var more = request.RequestUri.Query.Contains("cursor=next%2Bpage", StringComparison.Ordinal);
                        return Json(new ActivityFeed(more ? [Plan, other] : [Plan], "next+page", DateTimeOffset.UnixEpoch, 0, 0, []));
                    }

                    return FailFeed ? new(HttpStatusCode.ServiceUnavailable) :
                        Json(new ActivityFeed([other, Plan, other], null, DateTimeOffset.UnixEpoch, 1, 2, ["workflow"]));
                case "commands":
                    Commands++;
                    RequestId = (await request.Content!.ReadFromJsonAsync<JsonElement>(token)).GetProperty("requestId").GetGuid();
                    return FailDecision is { } status ? new(status) : Json(Plan);
                case "assignment":
                case "726271bd-161f-4024-b65c-4b08ae800000":
                    return Json(Plan);
                case "proposals":
                    ExpiresAt = (await request.Content!.ReadFromJsonAsync<JsonElement>(token)).GetProperty("expiresAt").GetDateTimeOffset();
                    return Json(Plan with { Permission = "track", Status = "proposed", Actions = ["start"] });
                default:
                    throw new InvalidOperationException(segment);
            }
        }

        private static HttpResponseMessage Json(object value) => new() { Content = JsonContent.Create(value) };

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                http.Dispose();

            base.Dispose(disposing);
        }
    }
}
