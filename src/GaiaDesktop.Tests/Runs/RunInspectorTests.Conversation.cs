using System.Text.Json;
using System.Threading.Channels;
using Gaia.Sdk.Core;
using Gaia.Sdk.Runs;
using GaiaDesktop.Shared.Services.Runs;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Tests;

public sealed partial class RunInspectorTests
{
    private const string Config = """{"inspectionEnabled":true,"conversationInspectionEnabled":true}""";

    private static ConversationInspection Page(string run = "latest", string? before = null)
    {
        var total = new RunInspectionUsage(1, 1, 1, InputTokens: 8, ReportedCostMicroUnits: 25);
        var child = new RunInspectionUsage(InputTokens: 3, ReportedCostMicroUnits: 10);
        var turn = new ConversationInspectionTurn(run, "completed", Start, 2, 1, total,
            HistoryMessages: 1, InputContextTokens: 0);
        return new("chat", [turn], total, child, [new(total)], 2, 1, 1, true, before);
    }

    [Fact]
    public void ConversationTotalsIncludeChildrenExactlyOnceAndPreserveMissingValues()
    {
        var summary = new ConversationInspectionView(Page(), 1);
        Assert.Equal("1 turn on this page", summary.Summary);
        Assert.Equal("Tokens · 8 in / — out", summary.Tokens);
        Assert.Equal("25 reported · — estimated", summary.Costs);
        Assert.Equal("10", summary.ChildUsage.Single(row => row.Label == "Reported cost").Value);
        Assert.Equal("1 model reservation · 1 model switch", summary.Details);
        Assert.Equal("Model unavailable", Assert.Single(summary.Models).Title);
        Assert.Contains("partial", summary.Warning);
        Assert.Contains("no price", summary.Warning);
        var turn = Assert.Single(summary.Turns);
        Assert.Equal("0 context tokens · 1 message in history", turn.Context);
        Assert.Equal("1 reservation · 2 tool requests · 1 child run", turn.Activity);
        Assert.False(new RunInspectionView(Snapshot("old")).HasVersions);
    }

    [Fact]
    public void TurnWithoutAContextMeasurementStillShowsRecordedHistory()
    {
        var page = Page();
        var turn = Assert.Single(page.Turns) with { InputContextTokens = null, HistoryMessages = 2 };
        var summary = new ConversationInspectionView(page with { Turns = [turn] }, 1);

        Assert.Equal("2 messages in history", Assert.Single(summary.Turns).Context);
    }

    [Fact]
    public async Task TurnsPageBackToExactSnapshotAndClearOnClose()
    {
        var owner = new Owner();
        var pages = 0;
        var client = owner.Client(request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.EndsWith("/config", StringComparison.Ordinal))
                return Task.FromResult(Config);

            if (uri.AbsolutePath.Contains("/conversations/", StringComparison.Ordinal))
            {
                pages++;
                var page = uri.Query == "?before=next" ? Page("older") : Page(before: "next");
                return Task.FromResult(JsonSerializer.Serialize(page, GaiaJson.Options));
            }

            var run = Snapshot(uri.Segments[^2].TrimEnd('/')) with { Versions = new(Settings: "revision") };
            return Task.FromResult(JsonSerializer.Serialize(run, GaiaJson.Options));
        });

        using var service = new RunExperienceService(client, owner, owner);
        using var vm = new RunInspectorViewModel(client, service);
        await vm.InitializeAsync();
        await vm.OpenConversationAsync("chat");
        Assert.True(vm.HasOlder);
        Assert.False(vm.HasNewer);
        Assert.True(vm.CanPageOlder);
        Assert.False(vm.CanPageNewer);

        await vm.OlderCommand.ExecuteAsync(null);
        var second = vm.Conversation;
        Assert.Equal("Page 2", second?.Page);
        Assert.True(vm.HasNewer);
        Assert.False(vm.HasOlder);
        await vm.InspectTurnAsync("unknown");
        Assert.True(vm.IsConversation);

        await vm.InspectTurnAsync("older");
        Assert.False(vm.IsConversation);
        Assert.Equal("revision", Assert.Single(vm.Snapshot!.Versions).Value);
        await vm.InspectChildAsync("child");
        await vm.BackCommand.ExecuteAsync(null);
        Assert.Equal("older", vm.Snapshot?.Source.RunId);
        await vm.BackCommand.ExecuteAsync(null);
        Assert.Same(second, vm.Conversation);
        Assert.True(vm.IsConversation);
        Assert.False(vm.CanGoBack);
        Assert.Equal(2, pages);

        await vm.NewerCommand.ExecuteAsync(null);
        Assert.Equal("Page 1", vm.Conversation?.Page);
        Assert.False(vm.HasNewer);
        vm.Close();
        Assert.Null(vm.Conversation);
        Assert.False(vm.HasPaging);
    }

    [Fact]
    public async Task InvalidConversationResponseDoesNotReplacePageOrCrossAccounts()
    {
        var owner = new Owner();
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = JsonSerializer.Serialize(Page(before: "next"), GaiaJson.Options);
        var client = owner.Client(request => request.RequestUri!.Segments[^1] == "config"
            ? Task.FromResult(Config) : PageResult(request.RequestUri));

        Task<string> PageResult(Uri uri)
        {
            if (uri.Query.Length > 0)
                return Task.FromResult(JsonSerializer.Serialize(Page() with { ConversationId = "other" }, GaiaJson.Options));

            return uri.AbsolutePath.Contains("/chat/", StringComparison.Ordinal) ? Task.FromResult(first) : pending.Task;
        }

        using var service = new RunExperienceService(client, owner, owner);
        using var vm = new RunInspectorViewModel(client, service);
        await vm.InitializeAsync();
        await vm.OpenConversationAsync("chat");
        var snapshot = vm.Conversation;
        await vm.OlderCommand.ExecuteAsync(null);
        Assert.Same(snapshot, vm.Conversation);
        Assert.False(vm.HasNewer);
        Assert.NotNull(vm.Error);

        var load = vm.OpenConversationAsync("another");
        owner.Switch();
        pending.SetResult(JsonSerializer.Serialize(Page() with { ConversationId = "another" }, GaiaJson.Options));
        await load;
        Assert.Null(vm.Conversation);
        Assert.False(vm.Valid);
    }

    [Fact]
    public async Task LegacyDiscoveryAdvertisesOnlyRunDetails()
    {
        var owner = new Owner();
        var client = owner.Client(_ => Task.FromResult("""{"inspectionEnabled":true}"""));
        using var service = new RunExperienceService(client, owner, owner);
        using var vm = new RunInspectorViewModel(client, service);
        await vm.InitializeAsync();
        Assert.True(vm.Valid);
        Assert.False(vm.ConversationAvailable);
        await vm.OpenConversationAsync("chat");
        Assert.False(vm.IsOpen);
    }

    private static RunsClient CoverageClient(Owner owner, ChannelWriter<string> reports)
    {
        return owner.Client(async request =>
        {
            if (request.Method == HttpMethod.Get)
                return """{"sampleRate":1,"coverageEnabled":true}""";

            reports.TryWrite(await request.Content!.ReadAsStringAsync());
            return """{"ok":true}""";
        });
    }

    [Fact]
    public async Task DiscardedSendCannotAttachToALaterRunAndDelayedSamplesRemainOptedIn()
    {
        var reports = Channel.CreateUnbounded<string>();
        var owner = new Owner();
        var client = CoverageClient(owner, reports.Writer);
        using var service = new RunExperienceService(client, owner, owner);
        using var vm = new RunInspectorViewModel(client, service);
        await vm.InitializeAsync();
        var timings = vm.Timings;

        timings.Send();
        timings.DiscardUnboundSend();
        timings.Observe(new(new() { Id = "unrelated" }, false));
        Assert.Null(timings.RunId);

        timings.Send();
        timings.Observe(new(new() { Id = "active" }, false));
        timings.DiscardUnboundSend();
        Assert.Equal("active", timings.RunId);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var initial = JsonDocument.Parse(await reports.Reader.ReadAsync(timeout.Token));
        Assert.Empty(initial.RootElement.GetProperty("samples").EnumerateArray());
        var counts = initial.RootElement.GetProperty("coverage").Deserialize<RunExperienceCoverage[]>(GaiaJson.Options)!;
        Assert.Equal(6, counts.Length);
        foreach (var stage in new[] { "first_activity", "first_text", "final_render" })
        {
            Assert.Contains(new RunExperienceCoverage(stage, "started", 2), counts);
            Assert.Contains(new RunExperienceCoverage(stage, "discarded", 1), counts);
        }

        var terminal = new object();
        timings.Complete("active", terminal);
        timings.Rendered("active", true, true, null, terminal);
        using var delayed = JsonDocument.Parse(await reports.Reader.ReadAsync(timeout.Token));
        Assert.Empty(delayed.RootElement.GetProperty("coverage").EnumerateArray());
        Assert.Equal(3, delayed.RootElement.GetProperty("samples").GetArrayLength());
    }

    [Fact]
    public async Task CoverageDiscardsPendingStagesOnceAndTracksDroppedCompletedSamples()
    {
        var reports = Channel.CreateUnbounded<string>();
        var owner = new Owner();
        var client = CoverageClient(owner, reports.Writer);
        using var service = new RunExperienceService(client, owner, owner);
        using var vm = new RunInspectorViewModel(client, service);
        await vm.InitializeAsync();
        var timings = vm.Timings;

        for (var i = 0; i < 25; i++)
        {
            timings.Send();
            timings.Observe(new(new() { Id = "private" }, false));
            timings.Rendered("private", false, false, null);
            timings.Reset();
        }

        using var audio = new Player();
        var playback = new PlaybackMeasurement(service);
        playback.FirstChunk(audio);
        playback.Stop();
        playback.Stop();
        timings.Reset();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var report = await reports.Reader.ReadAsync(timeout.Token);
        Assert.DoesNotContain("private", report);
        using var body = JsonDocument.Parse(report);
        var counts = body.RootElement.GetProperty("coverage").Deserialize<RunExperienceCoverage[]>(GaiaJson.Options)!;
        Assert.Equal(24, body.RootElement.GetProperty("samples").GetArrayLength());
        Assert.Contains(new RunExperienceCoverage("first_activity", "started", 25), counts);
        Assert.Contains(new RunExperienceCoverage("first_activity", "dropped", 1), counts);
        Assert.Contains(new RunExperienceCoverage("first_text", "discarded", 25), counts);
        Assert.Contains(new RunExperienceCoverage("final_render", "discarded", 25), counts);
        Assert.Contains(new RunExperienceCoverage("voice_playback", "discarded", 1), counts);
        Assert.DoesNotContain(counts, entry => entry.Stage == "first_activity" && entry.Outcome == "discarded");
    }
}
