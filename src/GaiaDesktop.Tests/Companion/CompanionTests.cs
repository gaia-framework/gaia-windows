using System.Text.Json;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Users;
using Gaia.Sdk.Core;
using GaiaDesktop.Services.Voice;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Companion;
using GaiaDesktop.Shared.ViewModels.Voice;
using GaiaDesktop.WinUI.Services.Voice;
using GaiaDesktop.WinUI.Views.Companion;

namespace GaiaDesktop.Tests;

public sealed class VoiceCompanionOwnershipTests
{
    private static readonly string[] Hosts = ["Full", "Dock", "Auxiliary"];

    private static string Owner(VoiceCompanionWindowState window, bool shellEntry) =>
        Assert.Single(Hosts, role => VoiceCompanionWindowState.OwnsCall(role, window.IsVisible, shellEntry));

    [Theory]
    [InlineData(false, "Full")]
    [InlineData(true, "Dock")]
    public void OnlyVisiblePopOutOwnsAvatarAndDuplicateWindowEventsDoNotRestartIt(bool shellEntry, string host)
    {
        var window = new VoiceCompanionWindowState();
        var owners = new List<string> { Owner(window, shellEntry) };
        window.VisibilityChanged += () => owners.Add(Owner(window, shellEntry));

        window.Update(true, false, false);
        window.Update(true, false, false);
        window.Update(true, true, false); // Minimized but still reported as visible.
        window.Update(false, true, false);
        window.Update(true, false, false);
        window.Update(true, false, true); // Covered by maximized main.
        window.Update(true, false, false);
        window.Update(false, false, false); // Closed or hidden.

        Assert.Equal([host, "Auxiliary", host, "Auxiliary", host, "Auxiliary", host], owners);
    }

    [Fact]
    public void NavigationDuringMinimizeAndRestoreTransfersStandaloneCallOnly()
    {
        var window = new VoiceCompanionWindowState();
        window.Update(true, false, false);
        Assert.Equal("Auxiliary", Owner(window, false));
        Assert.Equal("Auxiliary", Owner(window, true));
        window.Update(true, true, false);
        Assert.Equal("Dock", Owner(window, true));
        Assert.Equal("Full", Owner(window, false));
        window.Update(true, false, false);
        Assert.Equal("Auxiliary", Owner(window, false));
        Assert.True(VoiceCompanionWindowState.OwnsCall("Voice", window.IsVisible, false));
    }
}

public sealed class DeferredCompanionActionTests
{
    [Fact]
    public void RestoreCoalescesChangesAndNeverActivatesDuringTheLayoutCallback()
    {
        var queue = new Queue<Action>();
        var refresh = new DeferredCompanionAction(action => { queue.Enqueue(action); return true; });
        var open = new DeferredCompanionAction(action => { queue.Enqueue(action); return true; });
        var opens = 0;
        for (var i = 0; i < 5; i++)
            Assert.True(refresh.Request(() => open.Request(() => opens++)));

        Assert.Single(queue);
        Assert.Equal(0, opens);
        queue.Dequeue()();
        Assert.True(open.Request(() => opens++));
        Assert.Single(queue);
        Assert.Equal(0, opens);
        queue.Dequeue()();
        Assert.Equal(1, opens);
        Assert.Empty(queue);
    }

    [Fact]
    public void HideOrUnloadCancelsPendingOpenAndReplacementUsesOnlyTheNewestRequest()
    {
        var queue = new Queue<Action>();
        var pending = new DeferredCompanionAction(action => { queue.Enqueue(action); return true; });
        Assert.True(pending.Request(() => Assert.Fail("Opened a hidden scene.")));
        pending.Cancel();
        queue.Dequeue()();
        Assert.True(pending.Request(() => Assert.Fail("Opened an old scene.")));
        pending.Cancel();
        var opened = false;
        Assert.True(pending.Request(() => opened = true));
        Assert.Single(queue);
        queue.Dequeue()();
        Assert.True(opened);
    }

    [Fact]
    public void RejectedDispatcherPostReportsFailureWithoutActivatingInline()
    {
        var pending = new DeferredCompanionAction(_ => false);
        Assert.False(pending.Request(() => Assert.Fail("Dispatcher was unavailable.")));
        Assert.False(pending.Request(() => Assert.Fail("Dispatcher was unavailable.")));
    }
}

internal sealed class CompanionProbe : ICompanionDirectionService
{
    public List<(bool Voice, string Id, JsonElement Body, CancellationToken Token)> Requests { get; } = [];
    public Task<CompanionDirection> Response { get; set; } = Task.FromResult(new CompanionDirection(
        "nod", "Attentive", "engaged", "balanced", "natural",
        [new("leanIn", "Focused", "focused", "balanced", "light", "lead")]));

    public Task<CompanionDirection> DecideAsync(bool voice, string id, object request, CancellationToken cancellationToken)
    {
        Requests.Add((voice, id, JsonSerializer.SerializeToElement(request, GaiaJson.Options), cancellationToken));
        return Response;
    }
}

public sealed partial class LiveCallViewModelTests
{
    internal static async Task StartCompanionCall(LiveCallViewModel model)
    {
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
    }

    [Fact]
    public async Task CompanionIgnoresContinuousSilenceAndDuplicateAudioButReactsToAudibleFrames()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        await StartCompanionCall(model);
        var probe = new CompanionProbe();
        using var director = new CompanionDirector(probe);
        var preferences = new CompanionPreferences();
        director.Begin(model);

        async Task Play(int sequence, byte amplitude)
        {
            var pcm = new byte[1920];
            for (var i = 0; i < pcm.Length; i += 2) pcm[i] = amplitude;
            await model.ApplyAsync(Event(new
            {
                type = "voice.audio.delta", audioSequence = sequence, audio = Convert.ToBase64String(pcm)
            }));
            director.Voice(model, preferences, Environment.TickCount64, true);
        }

        await Play(1, 0);
        await Play(2, 20);
        await Play(2, 240);
        Assert.Equal("attend", director.Phase);
        await Play(3, 240);
        Assert.Equal("speaking", director.Phase);
        await model.ApplyAsync(Event(new { type = "voice.playback.clear" }));
        await Play(4, 0);
        Assert.Equal("attend", director.Phase);
        director.Suspend();
        await Play(5, 240);
        Assert.Equal("attend", director.Phase);
        Assert.Empty(probe.Requests);
    }

    [Fact]
    public async Task AssistantStreamingDoesNotExtendThePartialCaptionGracePeriod()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        await StartCompanionCall(model);
        var probe = new CompanionProbe();
        using var director = new CompanionDirector(probe);
        var options = new CompanionPreferences();
        director.Begin(model);
        var user = new VoiceCaptionViewModel("caller", "user");
        user.Apply(1, "question", true);
        model.Captions.Add(user);
        var reply = new VoiceCaptionViewModel("reply", "assistant");
        reply.Apply(1, "first", true);
        model.Captions.Add(reply);
        director.Voice(model, options, 10000, true);
        reply.Apply(2, "second", true);
        director.Voice(model, options, 10249, true);
        Assert.Empty(probe.Requests);
        director.Voice(model, options, 10250, true);
        Assert.Single(probe.Requests);
        user.Apply(2, "corrected");
        director.Voice(model, options, 11200, true);
        Assert.Single(probe.Requests);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task LateFinalWinsDuringReplyAndQuietPlayoutDoesNotInterrupt(int segments)
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        await StartCompanionCall(model);
        var probe = new CompanionProbe();
        using var director = new CompanionDirector(probe);
        var options = new CompanionPreferences();
        director.Begin(model);
        var user = new VoiceCaptionViewModel("caller", "user");
        user.Apply(1, "unfinished", true);
        model.Captions.Add(user);
        director.Voice(model, options, 10000, false);
        for (var i = 0; i < segments; i++)
        {
            var reply = new VoiceCaptionViewModel($"reply-{i}", "assistant");
            reply.Apply(1, "answer");
            model.Captions.Add(reply);
        }
        director.Voice(model, options, 10600, true);
        director.Voice(model, options, 10800, true);
        Assert.Empty(probe.Requests);
        user.Apply(2, "complete");
        director.Voice(model, options, 10820, true);
        var lines = Assert.Single(probe.Requests).Body.GetProperty("lines");
        Assert.Equal("complete", Assert.Single(lines.EnumerateArray()).GetProperty("text").GetString());
        director.Voice(model, options, 13000, true);
        Assert.Equal("idle", director.Phase);
        Assert.NotNull(director.Direction);
        var late = new VoiceCaptionViewModel("late", "user");
        late.Apply(1, "expired");
        model.Captions.Add(late);
        director.Voice(model, options, 15000, false);
        director.Voice(model, options, 17600, true);
        Assert.Single(probe.Requests);
    }

    [Fact]
    public async Task MovingVoiceToAFreshRendererDoesNotRepeatThePreviousCue()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        await StartCompanionCall(model);
        var probe = new CompanionProbe();
        using var director = new CompanionDirector(probe);
        var options = new CompanionPreferences();
        director.Begin(model);
        var user = new VoiceCaptionViewModel("one", "user");
        user.Apply(1, "It worked");
        model.Captions.Add(user);
        director.Voice(model, options, 10000, true);
        director.Voice(model, options, 10350, true);
        Assert.NotNull(director.Direction);
        director.Voice(model, options, 15000, false);
        director.Voice(model, options, 16000, true);
        Assert.Null(director.Direction);
        Assert.Single(probe.Requests);

        var next = new VoiceCaptionViewModel("two", "user");
        next.Apply(1, "What next?");
        model.Captions.Add(next);
        director.Voice(model, options, 18000, true);
        director.Voice(model, options, 18350, true);
        Assert.NotNull(director.Direction);
        Assert.Equal(2, probe.Requests.Count);
    }

    [Fact]
    public async Task NewSpeakerTurnReleasesTheLastGestureEvenDuringAQuietPause()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        await StartCompanionCall(model);
        var probe = new CompanionProbe();
        using var director = new CompanionDirector(probe);
        var options = new CompanionPreferences();
        director.Begin(model);
        var first = new VoiceCaptionViewModel("one", "user");
        first.Apply(1, "I fixed it");
        model.Captions.Add(first);
        director.Voice(model, options, 10000, true);
        director.Voice(model, options, 10350, true);
        Assert.NotNull(director.Direction);
        Assert.Equal("attend", director.Phase);
        var before = director.Interrupt;

        var second = new VoiceCaptionViewModel("two", "user");
        second.Apply(1, "Wait", true);
        model.Captions.Add(second);
        director.Voice(model, options, 10500, true);
        Assert.Null(director.Direction);
        Assert.Equal(before + 1, director.Interrupt);
        second.Apply(2, "Wait a moment", true);
        director.Voice(model, options, 10800, true);
        Assert.Equal(before + 1, director.Interrupt);
        Assert.Single(probe.Requests);
        Assert.True(model.Ready);
    }

    [Fact]
    public async Task CompanionUsesSettledCaptionsOnlyOnceAfterOptInAndYieldsOnPlaybackClear()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        await StartCompanionCall(model);
        var old = new VoiceCaptionViewModel("old", "user");
        old.Apply(1, "private history");
        model.Captions.Add(old);
        var probe = new CompanionProbe();
        var options = new CompanionPreferences(Personalize: true);
        using var director = new CompanionDirector(probe);
        director.Begin(model);
        var user = new VoiceCaptionViewModel("user", "user");
        model.Captions.Add(user);
        user.Apply(1, "partial", true);
        director.Voice(model, options, 10000, true);
        director.Voice(model, options, 11500, true);
        Assert.Empty(probe.Requests);

        user.Apply(2, new string('a', 700) + "finished");
        director.Voice(model, options, 12000, false);
        director.Voice(model, options, 12200, true);
        director.Voice(model, options, 16000, true);
        var decision = Assert.Single(probe.Requests);
        Assert.True(decision.Voice);
        Assert.Equal("s", decision.Id);
        Assert.True(decision.Body.GetProperty("personalize").GetBoolean());
        var line = Assert.Single(decision.Body.GetProperty("lines").EnumerateArray());
        Assert.Equal("user", line.GetProperty("speaker").GetString());
        Assert.Equal(480, line.GetProperty("text").GetString()!.Length);
        Assert.EndsWith("finished", line.GetProperty("text").GetString());
        Assert.Equal("lead", Assert.Single(director.Direction!.Sequence!).Phase);

        var assistant = new VoiceCaptionViewModel("reply", "assistant");
        assistant.Apply(1, "Great");
        model.Captions.Add(assistant);
        director.Voice(model, options, 16200, true);
        Assert.Equal("speaking", director.Phase);
        var interrupt = director.Interrupt;
        var clears = audio.Clears;
        await model.ApplyAsync(Event(new { type = "voice.playback.clear" }));
        director.Voice(model, options, 16400, true);
        Assert.Equal(clears + 1, audio.Clears);
        Assert.Equal(interrupt + 1, director.Interrupt);
        Assert.Equal("attend", director.Phase);
        Assert.Null(director.Direction);
        Assert.True(model.Ready);
    }
}

public sealed partial class ToolStatusTests
{
    private static async Task<CompanionViewModel> EnableBackgroundAsync(Fixture fixture, int background = 1)
    {
        var model = new CompanionViewModel(fixture.Settings, new AccountAccessPageViewModelTests.AuthServiceFake(new() { Id = "first" }),
            new Endpoint(), new CompanionProbe(), fixture.Events, fixture.Dispatcher);
        await model.InitializeAsync();
        model.Background = background;
        model.Text = 2;
        model.Attach(fixture.Page);
        return model;
    }

    [Fact]
    public void CompanionDockHasAnIndependentAutoRowAndWrappingControls()
    {
        var pages = Path.GetDirectoryName(GetChatPageXamlPath())!;
        var shell = XDocument.Load(Path.Combine(pages, "ShellPage.xaml"));
        var dock = Assert.Single(shell.Descendants(), element => (string?)element.Attribute("Role") == "Dock");
        var frame = Assert.Single(dock.Parent!.Elements(), element => element.Name.LocalName == "Frame");
        var rows = dock.Parent.Elements().Single(element => element.Name.LocalName == "Grid.RowDefinitions").Elements().ToList();
        Assert.Equal("0", (string?)frame.Attribute("Grid.Row"));
        Assert.Equal("*", (string?)rows[0].Attribute("Height"));
        Assert.Equal("1", (string?)dock.Attribute("Grid.Row"));
        Assert.Equal("Auto", (string?)rows[1].Attribute("Height"));
        Assert.Null(dock.Attribute("Margin"));

        var stage = XDocument.Load(Path.Combine(pages, "..", "Companion", "CompanionStage.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var actions = Assert.Single(stage.Descendants(), element => (string?)element.Attribute(x + "Name") == "Actions");
        Assert.Equal("WrapPanel", actions.Name.LocalName);
        Assert.Contains(actions.Elements(), element => (string?)element.Attribute(x + "Name") == "NextUpdate");
    }

    [Fact]
    public async Task FailedApprovalPollKeepsTheSameDetachedChatUntilStatusRecovery()
    {
        var polls = 0;
        var fixture = new Fixture(_ => Task.FromResult(++polls == 1 ? Unavailable() : Response(Recovery("running", pending: true))));
        var model = await EnableBackgroundAsync(fixture);
        var approval = fixture.PublishApproval();
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        approval.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(approval.NeedsRecovery) && approval.NeedsRecovery)
                failed.TrySetResult();
        };
        try
        {
            Assert.True(model.Detach(fixture.Page));
            Assert.Same(fixture.Page, model.BackgroundItem(0));
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(6));
            Assert.False(approval.CanSubmitDecision);
            Assert.True(fixture.Page.IsCompanionWaiting);
            Assert.Equal("Check approval status", fixture.Page.CompanionHoldTitle);
            Assert.Same(fixture.Page, model.BackgroundItem(2000));
            Assert.Same(fixture.Page, model.BackgroundItem(3600000));
            Assert.Same(fixture.Page, model.Restore("chat"));
            model.Attach(fixture.Page);
            await approval.RecoverCommand.ExecuteAsync(null);
            Assert.Same(approval, fixture.Page.CompanionApproval);
            Assert.True(approval.CanSubmitDecision);
            Assert.Null(fixture.Page.CompanionHoldTitle);
            Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
        }
        finally
        {
            fixture.Page.Dispose();
        }
    }

    [Theory]
    [InlineData("waiting_for_budget", "Run paused for budget", 1)]
    [InlineData("waiting_for_recovery", "Run paused for recovery", 2)]
    public async Task HeldPauseSuspendsDecisionsAndReopensOnlyTheSameRun(string detail, string title, int background)
    {
        var resumed = false;
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.AbsolutePath.EndsWith("result", StringComparison.Ordinal)
            ? """{"runId":"run","status":"completed"}"""
            : JsonSerializer.Serialize(new RunRecoveryResponseDto { RunId = "run", ConversationId = "chat",
                Status = resumed ? "completed" : "running", StatusDetail = resumed ? null : detail, LatestSequence = 4 }))));
        var model = await EnableBackgroundAsync(fixture, background);
        var page = fixture.Page;
        await fixture.Service.ContinueRunStreamAsync("run", "chat");
        Assert.Equal(title, page.CompanionHoldTitle);
        Assert.Null(model.TextDirector(page.CompanionStatus!));
        Assert.True(model.Detach(page));
        Assert.Same(page, model.BackgroundItem(0));
        Assert.Same(page, model.BackgroundItem(3600000));
        Assert.Single(fixture.Requests);
        Assert.Same(page, model.Restore("chat"));
        model.Attach(page);
        Assert.Equal(2, fixture.Requests.Count);
        Assert.Equal(title, page.CompanionHoldTitle);
        Assert.True(page.StopGeneratingResponseCommand.CanExecute(null));
        Assert.True(model.Detach(page));
        resumed = true;
        Assert.Same(page, model.Restore("chat"));
        model.Attach(page);
        Assert.False(page.HasRunPauseNotice);
        Assert.False(page.HasCompanionWork);
        Assert.True(page.CompanionStatus?.IsCompleted);
        Assert.All(fixture.Requests, request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Contains("/runs/run/", request.Uri);
        });
        page.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReopeningAPausedRunFollowsExternalResumeButAStopOverridesALateSnapshot(bool stop)
    {
        const string paused = """{"runId":"run","conversationId":"chat","status":"running","statusDetail":"waiting_for_recovery","latestSequence":1}""";
        var late = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var fixture = new Fixture(request =>
        {
            if (request.Method == HttpMethod.Post) return Task.FromResult(Response("{}"));
            if (request.RequestUri!.AbsolutePath.EndsWith("events", StringComparison.Ordinal))
            {
                requested.TrySetResult();
                return events.Task;
            }
            return ++reads switch
            {
                1 => Task.FromResult(Response(paused)),
                2 => late.Task,
                _ => Task.FromResult(Response(Recovery("cancelled")))
            };
        });
        var model = await EnableBackgroundAsync(fixture);
        using var page = fixture.Page;
        await fixture.Service.ContinueRunStreamAsync("run", "chat");
        Assert.True(model.Detach(page));
        Assert.Same(page, model.Restore("chat"));
        model.Attach(page);
        Assert.True(page.HasRunPauseNotice);
        Assert.Equal(2, reads);
        if (stop) await ((IAsyncRelayCommand)page.StopGeneratingResponseCommand).ExecuteAsync(null);
        page.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(page.CurrentIcon) && !page.HasRunPauseNotice && !page.IsTyping)
                settled.TrySetResult();
        };
        late.SetResult(Response(Recovery("running")));
        if (!stop)
        {
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(page.HasRunPauseNotice);
            Assert.True(page.IsTyping);
            Assert.Null(page.CompanionHoldTitle);
            Assert.Single(fixture.Requests, request => request.Uri.Contains("/events", StringComparison.Ordinal));
        }
        events.SetResult(Response("id: 3\nevent: run.cancelled\ndata: {}\n\n"));
        await settled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(page.HasRunPauseNotice);
        Assert.False(page.IsTyping);
        Assert.False(page.HasCompanionWork);
        Assert.Equal(stop ? 1 : 0, fixture.Requests.Count(request => request.Method == HttpMethod.Post));
        if (stop) Assert.DoesNotContain(fixture.Requests, request => request.Uri.Contains("/events", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BackgroundUpdatesCyclePastApprovalsAndOnlyVisibleOutcomesExpire()
    {
        var first = new Fixture();
        var second = new Fixture();
        var third = new Fixture();
        var model = await EnableBackgroundAsync(first);
        first.PublishApproval();
        Assert.True(model.Detach(first.Page));
        model.Attach(second.Page);
        second.PublishApproval();
        Assert.True(model.Detach(second.Page));
        model.Attach(third.Page);
        third.Page.IsTyping = true;
        Assert.True(model.Detach(third.Page));
        third.Page.IsTyping = false;

        Assert.Same(first.Page, model.BackgroundItem(0));
        Assert.Equal(3, model.BackgroundCount);
        model.NextBackground(first.Page);
        Assert.Same(second.Page, model.BackgroundItem(5000));
        Assert.Equal(2, model.BackgroundPosition);
        model.DismissBackground(second.Page);
        Assert.Same(first.Page, model.BackgroundItem(10000));
        Assert.Equal(2, model.BackgroundCount);
        model.DismissBackground(first.Page);
        Assert.Same(third.Page, model.BackgroundItem(15000));
        Assert.Null(model.BackgroundItem(16000, canPresent: false));
        Assert.Same(third.Page, model.BackgroundItem(120000));
        Assert.Same(third.Page, model.BackgroundItem(124499));
        Assert.Null(model.BackgroundItem(124500));
        Assert.False(third.Page.IsActiveViewModel);
        Assert.True(first.Page.IsActiveViewModel);
        Assert.True(second.Page.IsActiveViewModel);
        first.PublishApproval("new-approval", 9);
        Assert.Same(first.Page, model.BackgroundItem(125000));
        model.Logout();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompanionReleasesOnlyTheDeletedConversationWhileItIsInTheDock(bool voice)
    {
        var fixture = new Fixture();
        var model = await EnableBackgroundAsync(fixture);
        var chat = fixture.Page;
        if (voice)
        {
            model.Auto = true;
            await LiveCallViewModelTests.StartCompanionCall(chat.LiveCall);
            model.ObserveCall(chat.LiveCall);
        }
        else
        {
            fixture.PublishApproval();
        }

        Assert.True(model.Detach(chat));
        fixture.Events.PublishConversationDeleted(new("other"));
        Assert.Same(chat, model.BackgroundItem(0));
        Assert.True(voice ? chat.LiveCall.Ready : chat.IsCompanionWaiting);

        // Device deletion and the server session event deliver the same notification.
        fixture.Events.PublishConversationDeleted(new("chat"));
        fixture.Events.PublishConversationDeleted(new("chat"));
        model.CheckEnded();
        Assert.False(chat.IsActiveViewModel);
        Assert.False(chat.LiveCall.Ready);
        Assert.False(model.ShowVoice);
        Assert.Null(model.BackgroundItem(1000));
        Assert.Null(model.Restore("chat"));
        Assert.False(model.HasDetached);
    }

    [Fact]
    public async Task VoiceOwnsTheDockUntilHangupAndThenRevealsAQueuedResult()
    {
        var task = new Fixture();
        var call = new Fixture();
        var model = await EnableBackgroundAsync(task);
        task.Page.IsTyping = true;
        Assert.True(model.Detach(task.Page));
        model.Auto = true;
        model.Attach(call.Page);
        await LiveCallViewModelTests.StartCompanionCall(call.Page.LiveCall);
        model.ObserveCall(call.Page.LiveCall);
        Assert.True(model.Detach(call.Page));
        task.Page.IsTyping = false;
        Assert.Same(call.Page, model.BackgroundItem(0));
        Assert.Same(call.Page, model.BackgroundItem(30000));
        call.Page.LiveCall.StopAudio();
        model.CheckEnded();
        Assert.Same(task.Page, model.BackgroundItem(31000));
        Assert.Same(task.Page, model.BackgroundItem(35000));
        Assert.Null(model.BackgroundItem(35500));
        Assert.False(model.HasDetached);
    }

    private sealed class CompanionBearer : IGaiaTokenProvider
    {
        public string GetAccessToken() => "local-test-token";
    }

    [Theory]
    [InlineData(true, "/voice/sessions/abc%2F123/companion-direction")]
    [InlineData(false, "/runs/abc%2F123/companion/decisions")]
    public async Task CompanionUsesAuthenticatedNativeJsonAndEscapedOwnerRoute(bool voice, string route)
    {
        using var http = new HttpClient(new Handler(async request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(route, request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer local-test-token", request.Headers.Authorization?.ToString());
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync()).RootElement;
            Assert.Equal("calm", body.GetProperty("style").GetString());
            Assert.Equal("approval", body.GetProperty("activity").GetString());
            Assert.Equal(voice, body.TryGetProperty("lines", out _));
            return Response("""{"gesture":"listen","face":"Soft","mood":"warm","style":"calm","delivery":"light","text":"never send to scene"}""");
        }));

        var service = new CompanionDirectionService(http, new Endpoint(), new CompanionBearer(), null!);
        var result = await service.DecideAsync(voice, "abc/123", new
        {
            style = "calm", activity = "approval", lines = voice ? Array.Empty<CompanionLine>() : null
        }, CancellationToken.None);
        Assert.True(result.Valid);
        Assert.DoesNotContain("never send", JsonSerializer.Serialize(result, GaiaJson.Options));
    }

    [Fact]
    public void CompanionExpressiveRunUsesOnlyServerOwnedDialogueAndBoundedActivity()
    {
        var service = new CompanionProbe();
        using var director = new CompanionDirector(service);
        var options = new CompanionPreferences(Text: 2, Personalize: true, Style: 2);
        director.Text("r", false, null, true, options, 5000);
        Assert.Empty(service.Requests);
        director.Text("r", false, null, true, options, 5700);
        director.Text("r", false, null, true, options, 6200);
        var dialogue = Assert.Single(service.Requests);
        Assert.False(dialogue.Voice);
        Assert.Equal("r", dialogue.Id);
        Assert.True(dialogue.Body.GetProperty("dialogue").GetBoolean());
        Assert.True(dialogue.Body.GetProperty("personalize").GetBoolean());
        Assert.False(dialogue.Body.TryGetProperty("activity", out _));
        Assert.False(dialogue.Body.TryGetProperty("lines", out _));

        director.Text("r", true, null, true, options, 8500);
        director.Text("r", true, null, true, options, 9200);
        director.Text("r", true, null, true, options, 15000);
        Assert.Equal(2, service.Requests.Count);
        var activity = service.Requests[1].Body;
        Assert.Equal("approval", activity.GetProperty("activity").GetString());
        Assert.False(activity.TryGetProperty("personalize", out _));
        Assert.False(activity.TryGetProperty("dialogue", out _));
        Assert.False(activity.GetProperty("previous").TryGetProperty("sequence", out _));
        Assert.Equal("nod", activity.GetProperty("previous").GetProperty("gesture").GetString());
        var search = CompanionDirector.ToolActivity("executing", "web_search");
        Assert.Equal("researching", search);
        director.Text("r", false, search, true, options, 15100);
        director.Text("r", false, search, true, options, 16700);
        director.Text("r", false, "tool", true, options, 17000);
        director.Text("r", false, "tool", true, options, 19500);
        Assert.Equal("researching", service.Requests[2].Body.GetProperty("activity").GetString());
        director.Text("recovery", false, null, false, options, 20000);
        director.Text("recovery", false, null, false, options, 24000);
        Assert.Equal(3, service.Requests.Count);
    }

    [Fact]
    public async Task CompanionAccountIsolationAndBackgroundRestoreRetainOnlyOptedInWork()
    {
        var fixture = new Fixture();
        var user = new CurrentUserDto { Id = "first" };
        var model = new CompanionViewModel(fixture.Settings, new AccountAccessPageViewModelTests.AuthServiceFake(user),
            new Endpoint(), new CompanionProbe(), fixture.Events, fixture.Dispatcher);
        await model.InitializeAsync();
        var chat = fixture.Page;
        model.Attach(chat);
        chat.IsTyping = true;
        Assert.False(model.ShowText);
        Assert.False(model.Detach(chat));
        model.Attach(chat);
        model.Background = 2;
        model.Text = 2;
        model.Personalize = true;
        Assert.True(model.ShowText);
        var started = chat.CompanionWorkStartedAt;
        Assert.True(started > 0);
        Assert.True(model.Detach(chat));
        Assert.Same(chat, model.BackgroundItem(10000));
        Assert.Null(model.Restore("other"));
        Assert.Same(chat, model.Restore("chat"));
        Assert.False(model.HasDetached);
        model.Attach(chat);
        Assert.Equal(started, chat.CompanionWorkStartedAt);
        var status = new RunStatusViewModel(new RunDto { Id = "active", ConversationId = "chat", Status = "running" });
        Assert.NotNull(model.TextDirector(status));
        model.Still = true;
        Assert.Null(model.TextDirector(status));
        model.Enabled = false;
        Assert.False(model.ShowText);
        Assert.False(model.Detach(chat));
        chat.IsTyping = false;
        model.Logout();
        user.Id = "second";
        await model.InitializeAsync();
        Assert.Equal(new CompanionPreferences(), model.Preferences);
        model.Logout();
        user.Id = "first";
        await model.InitializeAsync();
        Assert.False(model.Enabled);
        Assert.True(model.Still);
        Assert.Equal(2, model.Text);
    }

    [Fact]
    public async Task CompanionKeepsLiveCallOwnerAndNativeControlsUntilEndEvenIfDisabledAwayFromChat()
    {
        var fixture = new Fixture();
        var model = new CompanionViewModel(fixture.Settings, new AccountAccessPageViewModelTests.AuthServiceFake(new() { Id = "demo" }),
            new Endpoint(), new CompanionProbe(), fixture.Events, fixture.Dispatcher);
        await model.InitializeAsync();
        model.Auto = true;
        var chat = fixture.Page;
        model.Attach(chat);
        await LiveCallViewModelTests.StartCompanionCall(chat.LiveCall);
        model.ObserveCall(chat.LiveCall);
        Assert.True(model.ShowVoice);
        Assert.True(model.Detach(chat));
        Assert.True(chat.IsDetachedForCompanion);
        Assert.Same(chat, model.BackgroundItem(5000));
        Assert.Same(chat, model.Restore("chat"));
        model.Attach(chat);
        Assert.False(chat.IsDetachedForCompanion);
        Assert.True(model.Detach(chat));
        model.Enabled = false;
        Assert.False(model.ShowVoice);
        Assert.Null(model.VoiceDirector(chat.LiveCall));
        Assert.Same(chat, model.BackgroundItem(7000));
        Assert.True(chat.LiveCall.Ready);
        chat.LiveCall.StopAudio();
        model.CheckEnded();
        Assert.Null(model.BackgroundItem(9000));
        Assert.False(model.HasDetached);
    }

    [Fact]
    public void CompanionCancellationAndFailedDecisionsArePresentationOnly()
    {
        var waiting = new TaskCompletionSource<CompanionDirection>();
        var probe = new CompanionProbe { Response = waiting.Task };
        using var director = new CompanionDirector(probe);
        var options = new CompanionPreferences(Text: 2);
        director.Text("first", false, null, true, options, 10000);
        director.Text("first", false, null, true, options, 11000);
        director.Stop();
        Assert.True(Assert.Single(probe.Requests).Token.IsCancellationRequested);
        waiting.SetResult(new("nod", "Soft", "warm", "balanced", "natural"));
        Assert.Null(director.Direction);
        probe.Response = Task.FromException<CompanionDirection>(new HttpRequestException());
        director.Text("second", false, null, true, options, 20000);
        director.Text("second", false, null, true, options, 21500);
        Assert.Null(director.Direction);
        Assert.Equal(0, director.CueId);
        Assert.False(new CompanionDirection("bad gesture", "Neutral", "steady", "balanced", "natural").Valid);
        Assert.Equal(new string('a', 479), CompanionDirector.Clip("🚀" + new string('a', 479)));
    }
}
