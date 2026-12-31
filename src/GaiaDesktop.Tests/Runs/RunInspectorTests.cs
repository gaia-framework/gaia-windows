using System.Net;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Core;
using Gaia.Sdk.Runs;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Runs;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Tests;

public sealed partial class RunInspectorTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

    private static RunInspection Snapshot(string id) => new(id, "completed", Start, new(), new(InputTokens: 0),
        [], [], CompletedAt: Start.AddSeconds(8), FeedbackEnabled: true);

    [Theory]
    [InlineData("failed")]
    [InlineData("cancelled")]
    public void FailedTurnsWithoutAnswersHaveAnEntryPointOnlyWhenTheirUserTurnIsVisible(string status)
    {
        var run = new RunDto { Id = "r", TriggerMessageId = "turn", Status = status };
        var visible = new HashSet<string> { "turn" };

        Assert.False(RunStatusAnchors.NeedsStandaloneRow(run, null));
        Assert.False(RunStatusAnchors.NeedsStandaloneRow(run, new HashSet<string>()));
        Assert.True(RunStatusAnchors.NeedsStandaloneRow(run, visible));
        run.ParentRunId = "parent";
        Assert.False(RunStatusAnchors.NeedsStandaloneRow(run, visible));
    }

    [Fact]
    public void ProjectionKeepsMissingCountsDistinctFromZeroAndMergesOverlappingApprovalIntervals()
    {
        var snapshot = Snapshot("parent") with
        {
            AdmissionTraceId = "not-a-trace-id",
            Timeline =
            [
                new("approval", Start.AddSeconds(2), DecidedAt: Start.AddSeconds(4)),
                new("approval", Start.AddSeconds(1), DecidedAt: Start.AddSeconds(3)),
                new("reservation", Start.AddSeconds(4), ReservedCostMicroUnits: 99),
                new("new_event", Start.AddSeconds(5)),
            ],
        };

        var view = new RunInspectionView(snapshot);

        Assert.Equal("0 in / — out", view.Tokens);
        Assert.Equal("3 s", view.Context.Single(f => f.Label == "Approval wait").Value);
        Assert.Equal("5 s", view.Context.Single(f => f.Label == "Other time").Value);
        Assert.Equal("—", view.Usage.Single(f => f.Label == "Reported cost").Value);
        Assert.Contains("99 micro-units held", view.Events[2].Detail);
        Assert.Equal("New event", view.Events[3].Title);
        Assert.Null(view.Loki);
        Assert.True(view.CanRate);

        var limited = new RunInspectionView(snapshot with { Gaps = ["records_limited"], Status = "running" });

        Assert.False(limited.CanRate);
        Assert.DoesNotContain(limited.Context, item => item.Label == "Approval wait");
        Assert.Contains("partial", limited.Warning);
    }

    [Theory]
    [InlineData(3, null)]
    [InlineData(-1, 0)]
    [InlineData(3, 9)]
    [InlineData(4, 3)]
    public void InvalidApprovalsSuppressTheWholeTimeBreakdown(int start, int? end)
    {
        var view = new RunInspectionView(Snapshot("parent") with
        {
            Timeline =
            [
                new("approval", Start, DecidedAt: Start.AddSeconds(1)),
                new("approval", Start.AddSeconds(start), DecidedAt: end is { } seconds ? Start.AddSeconds(seconds) : null)
            ]
        });

        Assert.Contains(view.Context, fact => fact.Label == "Finished");
        Assert.DoesNotContain(view.Context, fact => fact.Label is "Approval wait" or "Other time");
    }

    [Fact]
    public void CyclesAndOrphansKeepTheFirstRowOfEachRunWithItsOwnCosts()
    {
        var view = new RunInspectionView(Snapshot("root") with
        {
            Tree = new([
                new("orphan", "failed", Start, new(EstimatedCostMicroUnits: 7), ParentRunId: "missing"),
                new("child", "running", Start, new(ReportedCostMicroUnits: 0), ParentRunId: "root"),
                new("root", "running", Start, new(), ParentRunId: "child"),
                new("child", "failed", Start, new(), ParentRunId: "root")
            ], new(), true)
        });

        Assert.Equal(["This run", "Subagent 1", "Subagent …"], view.Tree.Select(row => row.Title));
        Assert.Null(view.Tree[0].RunId);
        Assert.Equal("child", view.Tree[1].RunId);
        Assert.Equal("— in / — out · 0 reported micro-units", view.Tree[1].Detail);
        Assert.Equal("orphan", view.Tree[2].RunId);
        Assert.Equal("— in / — out · 7 estimated micro-units", view.Tree[2].Detail);
    }

    [Fact]
    public void ProjectionPreservesOperationOverlapAndPreventsDoubleCountingChildUsage()
    {
        var view = new RunInspectionView(Snapshot("parent") with
        {
            AdmissionTraceId = new string('a', 32),
            Tree = new([
                new("child", "running", Start, new(InputTokens: 3), ParentRunId: "parent"),
                new("parent", "completed", Start, new(InputTokens: 0)),
                new("grandchild", "running", Start, new(InputTokens: 5), ParentRunId: "child"),
            ], new(InputTokens: 8), true),
            Diagnostics = new([
                new("fallback", Start.AddSeconds(2), "rejected", HttpStatus: 429),
                new("model", Start.AddSeconds(1), "completed", 2000),
            ], true, ["missing_usage"], new Dictionary<string, double> { ["availableTokens"] = 11 }),
        });

        Assert.Equal("0 in / — out", view.Tokens);
        Assert.Equal("8", view.TreeUsage.Single(f => f.Label == "Input tokens").Value);
        Assert.False(view.Tree[0].CanInspect);
        Assert.Equal("child", view.Tree[1].RunId);
        Assert.Contains("1.1", view.Tree[2].Title);
        Assert.Equal(0.125, view.Timing[0].Leading);
        Assert.Equal(0.25, view.Timing[0].Length);
        Assert.Equal(0.25, view.Timing[1].Leading);
        Assert.Equal("HTTP 429", view.Timing[1].Detail);
        Assert.Contains("incomplete", view.Warning);
        Assert.Contains("Missing usage", view.Warning);
        Assert.Contains("gaia_run_id", view.Loki);
        Assert.Contains(view.Context, f => f.Label == "Available tokens" && f.Value == "11");
    }

    [Fact]
    public async Task InspectorKeepsHistoryRejectsLateResultsAndDropsStateOnClose()
    {
        var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var configCount = 0;
        var owner = new Owner();
        var client = owner.Client(request =>
        {
            var id = request.RequestUri!.Segments[^2].TrimEnd('/');
            if (id == "experience")
            {
                configCount++;
                return Task.FromResult("""{"inspectionEnabled":true}""");
            }

            if (id == "slow")
                return delayed.Task;

            return Task.FromResult(JsonSerializer.Serialize(Snapshot(id), GaiaJson.Options));
        });

        using var service = new RunExperienceService(client, owner, owner);
        using var vm = new RunInspectorViewModel(client, service);
        await vm.InitializeAsync();
        await vm.InitializeAsync();
        Assert.Equal(1, configCount);

        var stale = vm.OpenAsync("slow");
        await vm.OpenAsync("current");
        delayed.SetResult(JsonSerializer.Serialize(Snapshot("slow"), GaiaJson.Options));
        await stale;

        Assert.Equal("current", vm.Snapshot?.Source.RunId);
        Assert.False(vm.IsBusy);

        await vm.InspectChildAsync("child");
        Assert.True(vm.CanGoBack);
        await vm.BackCommand.ExecuteAsync(null);
        Assert.Equal("current", vm.Snapshot?.Source.RunId);

        vm.Close();
        Assert.Null(vm.Snapshot);
        Assert.False(vm.IsOpen);
        owner.Switch();
        Assert.False(vm.Valid);
        await vm.OpenAsync("current");
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public async Task RepeatedRatingKeepsSelectedReasonAndEditingClearsConfirmation()
    {
        var owner = new Owner();
        var client = owner.Client(request => Task.FromResult(request.RequestUri!.Segments[^1] switch
        {
            "feedback" => """{"ok":true}""",
            "config" => """{"inspectionEnabled":true}""",
            _ => JsonSerializer.Serialize(Snapshot("run"), GaiaJson.Options),
        }));

        using var service = new RunExperienceService(client, owner, owner);
        using var vm = new RunInspectorViewModel(client, service);
        await vm.InitializeAsync();
        await vm.OpenAsync("run");

        vm.ChooseRating("negative");
        vm.ReasonIndex = 2;
        vm.ChooseRating("negative");
        Assert.Equal(2, vm.ReasonIndex);

        await vm.SaveFeedbackAsync();
        Assert.Equal("Feedback saved.", vm.Notice);
        vm.ReasonIndex = 3;
        Assert.Null(vm.Notice);
        vm.ChooseRating("positive");
        Assert.Equal(0, vm.ReasonIndex);
    }

    [Fact]
    public async Task MissingOptionalCapabilityNeverOpensAnInspectorOrCollectsSamples()
    {
        var owner = new Owner();
        var client = owner.Client(_ => throw new HttpRequestException("unavailable"));
        using var service = new RunExperienceService(client, owner, owner);
        using var vm = new RunInspectorViewModel(client, service);

        await vm.InitializeAsync();
        await vm.OpenAsync("private");
        vm.Timings.Send();
        vm.Timings.Observe(new(new() { Id = "private" }, false));

        Assert.False(vm.Valid);
        Assert.False(vm.IsOpen);
        Assert.Null(vm.Timings.RunId);
    }

    [Fact]
    public async Task CoveringChatDiscardsPendingAndLateApprovalRendersButKeepsSamplingEnabled()
    {
        var batch = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = new Owner();
        var client = owner.SamplingClient(batch);
        using var service = new RunExperienceService(client, owner, owner);
        using var vm = new RunInspectorViewModel(client, service);
        await vm.InitializeAsync();

        var timings = vm.Timings;
        var run = new RunDto { Id = "covered", Status = "running" };
        timings.Send();
        timings.Observe(new(run, false));
        timings.Approval(run.Id, "pending");
        Assert.True(timings.AwaitingRender);

        timings.Reset();
        timings.Observe(new(run, false));
        timings.Approval(run.Id, "late");
        timings.Rendered(run.Id, false, false, "late");
        Assert.False(timings.AwaitingRender);
        Assert.Null(timings.RunId);

        timings.Send();
        timings.Observe(new(new() { Id = "next", Status = "running" }, false));
        Assert.Equal("next", timings.RunId);
    }

    [Fact]
    public async Task VisibleRowsAndActualPlaybackProduceOneBatchWithoutIdentifiers()
    {
        var batch = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = new Owner();
        var client = owner.SamplingClient(batch);

        using var service = new RunExperienceService(client, owner, owner);
        using var vm = new RunInspectorViewModel(client, service);
        await vm.InitializeAsync();

        var timings = vm.Timings;
        var run = new RunDto { Id = "private-run", Status = "running" };
        timings.Send();
        timings.Observe(new(new() { Id = "child", ParentRunId = run.Id }, false));
        Assert.Null(timings.RunId);
        timings.Observe(new(run, false));
        timings.Rendered("other", true, false, null);
        timings.Rendered(run.Id, false, false, null);
        timings.Rendered(run.Id, true, false, null);
        timings.Rendered(run.Id, true, false, null);
        timings.Approval(run.Id, "private-challenge");
        timings.Rendered(run.Id, false, false, "private-challenge");
        timings.Decision(run.Id, "private-challenge");
        timings.Observe(new(run, true));
        timings.Observe(new(run, false));
        timings.Observe(new(run));
        var terminal = new object();
        timings.Complete(run.Id, terminal);
        timings.Rendered(run.Id, true, true, null, new object());
        Assert.True(timings.AwaitingRender);
        timings.Rendered(run.Id, true, true, null, terminal);
        Assert.False(timings.AwaitingRender);

        using var audio = new Player();
        var playback = new PlaybackMeasurement(service);
        playback.FirstChunk(audio);
        playback.Observe(new(0, 500, 0));
        playback.Observe(new(100, 400, 0));
        playback.Observe(new(200, 300, 0));

        var report = await batch.Task.WaitAsync(TimeSpan.FromSeconds(8));

        Assert.DoesNotContain("private", report);
        using var document = JsonDocument.Parse(report);
        Assert.False(document.RootElement.TryGetProperty("coverage", out _));
        var samples = document.RootElement.GetProperty("samples").EnumerateArray().ToArray();
        Assert.All(samples, sample => Assert.InRange(sample.GetProperty("durationMs").GetInt32(), 0, 3_600_000));
        Assert.Equal(["first_activity", "first_text", "approval_visible", "caught_up", "approval_resume", "final_render", "voice_playback"],
            samples.Select(s => s.GetProperty("stage").GetString()));
    }

    [Fact]
    public async Task ApprovalTimingsStopAtRecoveryOrNextPromptAndIgnoreReplayAndFailedSubmissions()
    {
        var batch = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = new Owner();
        var client = owner.SamplingClient(batch);

        using var service = new RunExperienceService(client, owner, owner);
        using var vm = new RunInspectorViewModel(client, service);
        await vm.InitializeAsync();
        var timings = vm.Timings;
        var run = new RunDto { Id = "run", Status = "running" };
        var running = new RunMetadataUpdate(run, false) { IsRecoverySnapshot = true };
        var waiting = running with { Run = new() { Id = run.Id, Status = "running", StatusDetail = "waiting_for_approval" } };

        timings.Send();
        timings.Observe(new(run, false));
        timings.Approval(run.Id, "a");
        timings.Decision(run.Id, "a");
        timings.Observe(new(run, false));
        timings.Observe(waiting);
        foreach (var detail in new[] { "waiting_for_budget", "waiting_for_recovery", "cancelling" })
            timings.Observe(running with { Run = new() { Id = run.Id, Status = "running", StatusDetail = detail } });

        timings.Observe(waiting with { PendingApprovalId = "a" });
        timings.Approval(run.Id, "a");
        timings.DiscardDecision(run.Id, "a");
        timings.Observe(running);
        timings.Rendered(run.Id, false, false, "a");

        // A fresh checkpoint ends the prior timer before any time spent considering the next prompt.
        timings.Decision(run.Id, "a");
        timings.Observe(waiting with { PendingApprovalId = "b" });
        timings.Rendered(run.Id, true, false, null);
        timings.Approval(run.Id, "b");
        timings.Rendered(run.Id, false, false, "b");

        timings.Decision(run.Id, "b");
        timings.Approval(run.Id, "c");
        timings.Rendered(run.Id, false, false, "c");

        timings.Decision(run.Id, "c");
        timings.DiscardDecision(run.Id, "b");
        timings.Observe(running);
        timings.Approval(run.Id, "d");
        timings.Rendered(run.Id, false, false, "d");

        timings.Decision(run.Id, "d");
        timings.Observe(running with { Run = new() { Id = run.Id, Status = "completed" } });

        using var document = JsonDocument.Parse(await batch.Task.WaitAsync(TimeSpan.FromSeconds(8)));
        var stages = document.RootElement.GetProperty("samples").EnumerateArray().Select(sample => sample.GetProperty("stage").GetString());
        Assert.Equal([
            "first_activity", "approval_visible",
            "approval_resume", "first_text", "approval_visible",
            "approval_resume", "approval_visible",
            "approval_resume", "approval_visible",
            "approval_resume",
        ], stages);
    }

    private sealed class Owner : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthorizationNotifications, IGaiaAuthRefreshHandler
    {
        public string ApiBaseUrl => "https://gaia.test";
        public string GetAccessToken() => "token";
        public long AuthorizationGeneration { get; private set; }
        public event Action? AuthorizationChanged;

        public RunsClient Client(Func<HttpRequestMessage, Task<string>> respond)
            => new(new HttpClient(new Handler(respond)), this, this, this);

        public RunsClient SamplingClient(TaskCompletionSource<string> batch) => Client(async request =>
        {
            if (request.Method == HttpMethod.Get)
                return """{"sampleRate":1,"inspectionEnabled":true}""";

            batch.TrySetResult(await request.Content!.ReadAsStringAsync());
            return """{"ok":true}""";
        });

        public void Switch()
        {
            AuthorizationGeneration++;
            AuthorizationChanged?.Invoke();
        }

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<string>> respond) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => new(HttpStatusCode.OK) { Content = new StringContent(await respond(request)) };
    }

    private sealed class Player : IAudioSessionService
    {
        public event Action<byte[]>? AudioChunkCaptured { add { } remove { } }
        public Task StartRecordingAsync() => Task.CompletedTask;
        public void StopRecording() { }
        public void ClearPlayer() { }
        public Task PlayAudioFromBase64(string base64Data) => Task.CompletedTask;
        public Task WaitForPlaybackCompletionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Dispose() { }
    }
}
