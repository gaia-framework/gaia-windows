using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Services.Common;
using Gaia.Sdk.Contracts.Models.Model;
using System.Net;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Core;
using Gaia.Sdk.Runs;
using Gaia.Sdk.Media;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Services.Runs;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Factories.ViewModels;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Models.Chat.Interactive;
using Gaia.Sdk.Contracts.Models.Conversations;
using GaiaDesktop.Shared.Models.Session;
using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Runs;
using GaiaDesktop.Shared.Services.Session;
using GaiaDesktop.Shared.Services.Speech;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;
using JsonSerializerSettings = Newtonsoft.Json.JsonSerializerSettings;

namespace GaiaDesktop.Tests;

public sealed partial class ToolStatusTests
{
    [Fact]
    public void CompanionSharesTheRunSlotAsTheQueuedReplyStartsStreaming()
    {
        const string run = """{"id":"run","conversationId":"chat","triggerMessageId":"first","status":"queued"}""";
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.Query.Contains("conversationId")
            ? "{\"runs\":[" + run + "]}" : run)));
        using var page = fixture.Page;
        var first = new ChatMessageViewModel { Id = "first", Role = "user" };
        page.Messages = [first];
        page.SetCompanionMode(true, false, inline: true);
        page.IsTyping = true;
        page.IsRunStatusViewVisible = true;
        // A history snapshot alone must never attach the companion to an old run.
        Assert.DoesNotContain(page.TimelineMessages, item => item.HasCompanion);
        var observe = typeof(ChatPageViewModel).GetMethod("ObserveRunMetadata", BindingFlags.Instance | BindingFlags.NonPublic)!;
        observe.Invoke(page, [new RunMetadataUpdate(JsonSerializer.Deserialize<RunDto>(run, JsonSerializerOptions.Web)!)]);

        var queued = page.TimelineMessages.Last();
        Assert.True(queued.HasCompanion);
        Assert.False(queued.HasMessageBody);

        var reply = new ChatMessageViewModel { Role = "assistant", SourceRunId = "run", IsAwaitingResponse = true };
        page.Messages.Add(reply);
        Assert.False(queued.HasCompanion);
        Assert.True(reply.HasCompanion);
        Assert.False(reply.HasMessageBody);
        reply.IsAwaitingResponse = false;
        Assert.True(reply.HasMessageBody);
        Assert.False(first.HasCompanion);
        page.SetCompanionMode(false, false);
        Assert.False(reply.HasCompanion);
        Assert.Equal("run", reply.RunStatus?.RunId);
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("cancelled")]
    [InlineData("failed")]
    public async Task PausedStop_SettlesOnlyAfterAuthoritativeTerminalRecovery(string status)
    {
        var phase = 0;
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.AbsolutePath.EndsWith("recovery", StringComparison.Ordinal)
            ? JsonSerializer.Serialize(new RunRecoveryResponseDto { RunId = "run", ConversationId = "chat", Status = phase == 0 ? "running" : status,
                StatusDetail = phase == 0 ? "waiting_for_budget" : null, LatestSequence = phase + 1 }) : "{}")));
        await fixture.Service.ContinueRunStreamAsync("run", "chat");
        Assert.True(fixture.Page.HasRunPauseNotice);
        phase = 1;
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(fixture.Page.StopGeneratingResponseCommand).ExecuteAsync(null);
        Assert.False(fixture.Page.HasRunPauseNotice);
        Assert.False(fixture.Page.IsTyping);
        Assert.False(fixture.Page.StopGeneratingResponseCommand.CanExecute(null));
        Assert.Single(fixture.Requests, request => request.Uri.EndsWith("/runs/run/cancel", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("waiting_for_budget", false)]
    [InlineData("waiting_for_recovery", false)]
    [InlineData("waiting_for_budget", true)]
    [InlineData("waiting_for_recovery", true)]
    public async Task PausedRun_StopsStreamingWithoutFailureAndRetainsCancellation(string detail, bool snapshot)
    {
        var recovery = JsonSerializer.Serialize(new RunRecoveryResponseDto { RunId = "run", ConversationId = "chat",
            Status = "running", StatusDetail = snapshot ? detail : null, LatestSequence = 1 });
        var eventName = detail == "waiting_for_budget" ? "run.waiting_for_budget" : "run.recovery_required";
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.AbsolutePath.EndsWith("recovery", StringComparison.Ordinal)
            ? recovery : request.RequestUri.AbsolutePath.EndsWith("events", StringComparison.Ordinal)
                ? $"id: 2\nevent: {eventName}\ndata: {{\"runId\":\"run\"}}\n\n" : "{}")));
        var updates = new List<ChatResponseDto>();
        fixture.Events.ChatMessageReceived += (_, value) => updates.Add(Assert.IsType<ChatResponseDto>(value.Message));
        await fixture.Service.ContinueRunStreamAsync("run", "chat");
        Assert.Contains(updates, update => update.Pause?.StatusDetail == detail);
        Assert.DoesNotContain(updates, update => update.Failure != null);
        Assert.True(fixture.Page.HasRunPauseNotice);
        Assert.False(fixture.Page.IsTyping);
        Assert.True(fixture.Page.StopGeneratingResponseCommand.CanExecute(null));
        Assert.Equal("Stop response", fixture.Page.SendActionLabel);
        Assert.Contains("Saved work is retained", fixture.Page.RunPauseMessage);
        Assert.True(await fixture.Service.CancelActiveRunAsync("chat"));
        Assert.Contains(fixture.Requests, request => request.Method == HttpMethod.Post && request.Uri.EndsWith("/runs/run/cancel", StringComparison.Ordinal));
        Assert.Equal(snapshot ? 0 : 1, fixture.Requests.Count(request => request.Uri.Contains("/events", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("delta")]
    [InlineData("completed")]
    [InlineData("recovery")]
    [InlineData("result")]
    public async Task Service_ExplicitSubagentProgressSurvivesLiveAndRecoveryFiltersWithoutDiagnostics(string phase)
    {
        const string updateId = "subagent_update_parent_1";
        var content = new[] {
            new MessageContentItem { Type = "intermediate_text", ContentItemId = "diagnostic", Text = "Hidden intermediate detail" },
            new MessageContentItem { Type = "intermediate_text", ContentItemId = updateId, Text = "Checked the first source" } };
        string Event(int sequence, string name, object payload) => $"id: {sequence}\nevent: {name}\ndata: {JsonSerializer.Serialize(payload)}\n\n";
        var blocks = phase == "delta"
            ? Event(2, "message.intermediate.delta", new { delta = "Hidden intermediate detail", contentItemId = "diagnostic" })
                + Event(3, "message.intermediate.delta", new { delta = "Checked the first source", text = "Checked the first source", contentItemId = updateId })
            : phase == "completed" ? Event(2, "message.intermediate.completed", new { message = new {
                content = content.Append(new MessageContentItem { Type = "reasoning_text", ContentItemId = "subagent_update_forged", Text = "Hidden reasoning" }) } }) : "";
        blocks += Event(4, "run.completed", new { });
        var recovery = JsonSerializer.Serialize(new RunRecoveryResponseDto {
            RunId = "run", ConversationId = "chat", Status = phase == "result" ? "completed" : "running", LatestSequence = 1,
            PartialMessage = phase == "recovery" ? new() { ContentItems = content.ToList() } : null });
        var result = phase == "result" ? JsonSerializer.Serialize(new { runId = "run", status = "completed", message = new { content } })
            : "{\"runId\":\"run\",\"status\":\"completed\"}";
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.AbsolutePath.EndsWith("recovery", StringComparison.Ordinal)
            ? recovery : request.RequestUri.AbsolutePath.EndsWith("events", StringComparison.Ordinal) ? blocks : result)));
        var updates = new List<ChatResponseDto>();
        fixture.Events.ChatMessageReceived += (_, message) => updates.Add(Assert.IsType<ChatResponseDto>(message.Message));
        await fixture.Service.ContinueRunStreamAsync("run", "chat");
        var visible = updates.SelectMany(update => update.Content).ToList();
        Assert.Contains(visible, item => item.ContentItemId == updateId && item.Text == "Checked the first source");
        Assert.DoesNotContain(visible, item => item.ContentItemId == "diagnostic");
        Assert.DoesNotContain(visible, item => item.ContentItemId == "subagent_update_forged");
        Assert.Contains(fixture.Page.Messages.SelectMany(message => message.Content), item => item.ContentItemId == updateId);
    }

    [Theory]
    [InlineData(false, false, "generate_image,edit_image,get_weather")]
    [InlineData(false, true, "generate_image,get_weather")]
    [InlineData(true, false, "")]
    [InlineData(true, true, "")]
    public void RunBuilderPreservesToolOwnershipAndCanonicalSavedReferences(bool suppressClient, bool suppressEdit, string expectedTools)
    {
        var fixture = new Fixture();
        fixture.Settings.Set(GaiaDesktop.Shared.Models.Settings.UserSettings.ToolsEnabled, true);
        fixture.Settings.Set(GaiaDesktop.Shared.Models.Settings.UserSettings.SelectedTools, "generate_image,edit_image,get_weather,edit_image");

        var request = new DefaultChatRequest
        {
            ChatId = "chat",
            Model = "chat-model",
            Settings = new DefaultChatSettings(),
            SuppressClientTools = suppressClient,
            SuppressImageEditing = suppressEdit,
            Messages = [new ChatMessageDto
            {
                Role = "user",
                Content = [new MessageContentItem
                {
                    Type = "image",
                    MediaId = "saved",
                    Url = "https://must-not-send.test/private"
                }

                ]
            }

            ],
        };
        var method = typeof(RunService).GetMethod("BuildCreateRunRequest", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var body = Assert.IsType<CreateRunRequestDto>(method.Invoke(fixture.Service, [request, true]));

        Assert.Equal(expectedTools, string.Join(',', body.Tools?.Select(tool => tool.Name) ?? []));
        Assert.Equal("saved", Assert.Single(body.Content).MediaId);
        Assert.Null(body.Content[0].Url);
        Assert.DoesNotContain("imageEditSelection", JsonSerializer.Serialize(body), StringComparison.Ordinal);
        request.ImageEditSelection = new("image/model", "mask", "saved");
        var painted = Assert.IsType<CreateRunRequestDto>(method.Invoke(fixture.Service, [request, true]));
        Assert.Equal(request.ImageEditSelection, painted.ImageEditSelection);
        Assert.DoesNotContain(painted.Content, item => item.MediaId == "mask");
    }

    [Fact]
    public async Task Client_ListRunsUsesEncodedConversationAndSupportedEnvelope()
    {
        var fixture = new Fixture(_ => Task.FromResult(Response(ActiveRuns())));
        var runs = await fixture.Client.ListRunsAsync("chat/?&", limit: 10);

        Assert.Equal("run", Assert.Single(runs).Id);
        Assert.Equal("https://gaia.test/runs?conversationId=chat%2F%3F%26&limit=10", Assert.Single(fixture.Requests).Uri);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => fixture.Client.ListRunsAsync("chat", 201));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => fixture.Client.ListRunsAsync("chat", 0));

        Assert.Single(fixture.Requests);
    }

    [Fact]
    public async Task Client_ActiveRunDiscoveryRequestsFilteringBeforeTheLimit()
    {
        var fixture = new Fixture(_ => Task.FromResult(Response(ActiveRuns())));

        var runs = await fixture.Client.ListRunsAsync("chat/?&", limit: 10, activeOnly: true);

        Assert.Equal("run", Assert.Single(runs).Id);
        Assert.Equal("https://gaia.test/runs?conversationId=chat%2F%3F%26&limit=10&activeOnly=true", Assert.Single(fixture.Requests).Uri);
    }

    [Fact]
    public async Task ViewModel_ColdPendingDiscoveryAndReloadRecoverOneApprovalAndOneTool()
    {
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.AbsolutePath == "/runs" ? ActiveRuns() : ColdRecovery("requires_approval", pending: true))));

        try
        {
            await fixture.Page.LoadMessages();

            Assert.Equal("Needs approval", Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content)).ToolStatusLabel);
            Assert.True(Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>()).CanSubmitDecision);
            await fixture.Page.LoadMessages();

            Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content));
            Assert.True(Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>()).CanSubmitDecision);
            var discovery = Assert.Single(fixture.Requests, request => new Uri(request.Uri).AbsolutePath == "/runs");
            Assert.Equal("?conversationId=chat&limit=10&activeOnly=true", new Uri(discovery.Uri).Query);
            Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
        }
        finally
        {
            fixture.Page.IsActiveViewModel = false;
        }
    }

    [Theory]
    [InlineData("queued", "approved", "Approved")]
    [InlineData("running", "executing", "Running")]
    public async Task ViewModel_ColdActiveDiscoveryRestoresProgressAndContinuesSameRow(string runStatus, string toolStatus, string label)
    {
        var streamRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var streamResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixture = new Fixture(request =>
        {
            var path = request.RequestUri!.AbsolutePath;

            if (path == "/runs")
                return Task.FromResult(Response(ActiveRuns(runStatus)));

            if (path.EndsWith("/recovery", StringComparison.Ordinal))
                return Task.FromResult(Response(ColdRecovery(toolStatus, runStatus: runStatus)));

            if (path.EndsWith("/events", StringComparison.Ordinal))
            {
                streamRequested.TrySetResult();

                return streamResponse.Task;
            }

            return Task.FromResult(Response(JsonSerializer.Serialize(new RunResultResponseDto { RunId = "run", Status = "completed", Message = new ChatMessageDto { Role = "assistant", Content = [Tool("completed")] }, })));
        });
        var loading = fixture.Page.LoadMessages();

        try
        {
            await streamRequested.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var original = Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content));

            Assert.Equal(label, original.ToolStatusLabel);
            Assert.Empty(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>());
            streamResponse.SetResult(Response("id: 3\nevent: run.completed\ndata: {}\n\n"));
            await loading;

            Assert.Same(original, Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content)));
            Assert.Equal("completed", original.Status);
            Assert.Single(fixture.Requests, request => request.Uri.EndsWith("/events?after=2", StringComparison.Ordinal));
            Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
        }
        finally
        {
            fixture.Page.IsActiveViewModel = false;
            streamResponse.TrySetCanceled();
            await loading;
        }
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("failed")]
    [InlineData("cancelled")]
    public async Task Service_ColdDiscoveryIgnoresTerminalRuns(string status)
    {
        var fixture = new Fixture(_ => Task.FromResult(Response(ActiveRuns(status))));

        Assert.Null(await fixture.Service.RecoverPendingRunForConversationAsync("chat"));
        Assert.Single(fixture.Requests);
        Assert.Empty(fixture.Page.Messages);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Service_ColdDiscoveryRejectsForeignListOrRecoveryIdentity(bool foreignList)
    {
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.AbsolutePath == "/runs" ? ActiveRuns(conversationId: foreignList ? "other-chat" : "chat") : Recovery("running", pending: true, chatId: "other-chat"))));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.RecoverPendingRunForConversationAsync("chat"));

        Assert.False(await fixture.Service.CancelActiveRunAsync("chat"));
        Assert.Empty(fixture.Page.Messages);
        Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Service_ColdDiscoveryDropsLateListAndRecoveryAfterLogoutOrCancellation(bool holdList, bool logout)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixture = new Fixture(request =>
        {
            if ((request.RequestUri!.AbsolutePath == "/runs") == holdList)
            {
                reached.TrySetResult();

                return response.Task;
            }

            return Task.FromResult(Response(ActiveRuns()));
        });
        using var cancellation = new CancellationTokenSource();
        var recovering = fixture.Service.RecoverPendingRunForConversationAsync("chat", cancellation.Token);
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));

        if (logout)
            fixture.Events.PublishLogoutRequested(new LogoutRequestedEvent());
        else
            cancellation.Cancel();

        response.SetResult(Response(holdList ? ActiveRuns() : ColdRecovery("requires_approval", pending: true)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => recovering);

        Assert.False(await fixture.Service.CancelActiveRunAsync("chat"));
        Assert.Empty(fixture.Page.Messages);
        Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
        fixture.Page.IsActiveViewModel = false;
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task ViewModel_ColdRecoveryIsCancelledWhenNavigatingAwayOrDisposing(bool holdList, bool dispose)
    {
        var response = new TaskCompletionSource<HttpResponseMessage>();
        var fixture = new Fixture(request => (request.RequestUri!.AbsolutePath == "/runs") == holdList ? response.Task : Task.FromResult(Response(ActiveRuns())));
        var loading = fixture.Page.LoadMessages();

        if (dispose)
            fixture.Page.Dispose();
        else
            fixture.Page.CurrentConversation = new ConversationViewModel
            {
                Id = "other-chat"
            };

        response.SetResult(Response(holdList ? ActiveRuns() : ColdRecovery("requires_approval", pending: true)));
        await loading;

        Assert.Equal(holdList ? 1 : 2, fixture.Requests.Count);
        Assert.Empty(fixture.Page.Messages);
        Assert.False(await fixture.Service.CancelActiveRunAsync("chat"));
        Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetainedWorkspaceIsConsumedOnlyAfterCreationReceipt(bool accepted)
    {
        var fixture = new Fixture(request => Task.FromResult(request.Method == HttpMethod.Post && accepted
            ? Response("""{"runId":"accepted-run"}""")
            : new HttpResponseMessage(HttpStatusCode.UnprocessableEntity) { Content = new StringContent("{}") }));
        var request = new DefaultChatRequest
        {
            ChatId = "chat",
            Settings = new DefaultChatSettings(),
            WorkspaceIds = ["retained"],
            Messages = [new ChatMessageDto { Role = "user", Content = [new MessageContentItem { Type = "text", Text = "continue" }] }],
        };

        await fixture.Service.SendMessageAsync(request);

        Assert.Equal(accepted, request.RunAccepted);
        Assert.Single(fixture.Requests, sent => sent.Method == HttpMethod.Post);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Service_ColdDiscoveryCannotReplaceNewerLocallyCreatedRun(bool holdList)
    {
        var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixture = new Fixture(request =>
        {
            var path = request.RequestUri!.AbsolutePath;

            if (request.Method == HttpMethod.Post)
                return Task.FromResult(Response("{\"runId\":\"new-run\"}"));

            if (path == "/runs/new-run")
                return Task.FromResult(Response("{\"id\":\"new-run\",\"conversationId\":\"chat\",\"status\":\"running\",\"statusDetail\":\"waiting_for_approval\"}"));

            if (path == "/runs/new-run/recovery")
                return Task.FromResult(Response(Recovery("running", pending: true, runId: "new-run")));

            return (path == "/runs") == holdList ? response.Task : Task.FromResult(Response(path == "/runs" ? ActiveRuns() : ColdRecovery("requires_approval", pending: true)));
        });
        var recovering = fixture.Service.RecoverPendingRunForConversationAsync("chat");
        var created = await fixture.Service.SendMessageAsync(new DefaultChatRequest { ChatId = "chat", Settings = new DefaultChatSettings(), Messages = [new ChatMessageDto { Role = "user", Content = [new MessageContentItem { Type = "text", Text = "new request" }] }], });

        Assert.Equal("new-run", created.RunId);
        response.SetResult(Response(holdList ? ActiveRuns() : ColdRecovery("requires_approval", pending: true)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => recovering);

        Assert.Empty(fixture.Page.Messages);
        Assert.True(await fixture.Service.CancelActiveRunAsync("chat"));
        Assert.Equal("https://gaia.test/runs/new-run/cancel", fixture.Requests.Last().Uri);
        Assert.Equal(2, fixture.Requests.Count(request => request.Method == HttpMethod.Post));
    }

    [Fact]
    public async Task ViewModel_NewerReloadCancelsOlderColdRecoveryWithoutDuplicatingRows()
    {
        var firstRecovery = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        var fixture = new Fixture(request => request.RequestUri!.AbsolutePath == "/runs" ? Task.FromResult(Response(ActiveRuns())) : ++reads == 1 ? firstRecovery.Task : Task.FromResult(Response(ColdRecovery("requires_approval", pending: true))));
        var firstLoad = fixture.Page.LoadMessages();

        try
        {
            await fixture.Page.LoadMessages();
            firstRecovery.SetResult(Response(ColdRecovery("executing")));
            await firstLoad;

            Assert.Equal("requires_approval", Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content)).Status);
            Assert.True(Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>()).CanSubmitDecision);
            Assert.Equal(2, reads);
            Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
        }
        finally
        {
            fixture.Page.IsActiveViewModel = false;
        }
    }

    [Fact]
    public async Task Service_ColdDiscoverySelectsActiveRunAfterNewerTerminalHistory()
    {
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.AbsolutePath == "/runs" ? JsonSerializer.Serialize(new { runs = new[] { new RunDto { Id = "finished", ConversationId = "chat", Status = "completed" }, new RunDto { Id = "run", ConversationId = "chat", Status = "running" }, } }) : ColdRecovery("requires_approval", pending: true))));

        try
        {
            await fixture.Service.RecoverPendingRunForConversationAsync("chat");

            Assert.Contains(fixture.Requests, request => request.Uri.EndsWith("/runs/run/recovery", StringComparison.Ordinal));
            Assert.DoesNotContain(fixture.Requests, request => request.Uri.Contains("/runs/finished/", StringComparison.Ordinal));
            Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>());
            Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
        }
        finally
        {
            fixture.Page.IsActiveViewModel = false;
        }
    }

    private static string ActiveRuns(string status = "running", string conversationId = "chat") => JsonSerializer.Serialize(new { runs = new[] { new RunDto { Id = "run", ConversationId = conversationId, Status = status } } });

    private static string ColdRecovery(
        string toolStatus,
        bool pending = false,
        string runStatus = "running",
        int latestSequence = 2) => JsonSerializer.Serialize(new RunRecoveryResponseDto { RunId = "run", ConversationId = "chat", Status = runStatus, LatestSequence = latestSequence, StatusDetail = pending ? "waiting_for_approval" : null, PendingApproval = pending ? new PendingRunApprovalDto { ApprovalRequestId = "request" } : null, PartialMessage = new RunRecoveryPartialMessageDto { ContentItems = [Tool(toolStatus)] }, });

    [Theory]
    [InlineData("approved", "Approved")]
    [InlineData("executing", "Running")]
    [InlineData("denied", "Denied")]
    public void StatusLabels_AreExplicit(string status, string label) => Assert.Equal(label, Tool(status).ToolStatusLabel);

    [Fact]
    public void Reconciler_AdvancesFullStartedApprovalExecutionChain()
    {
        var reconciler = new ToolInvocationReconciler();
        var original = Tool("started");
        reconciler.Track(original, "run", 1);

        var sequence = 2;

        foreach (var status in new[]
        {
            "requires_approval",
            "approved",
            "executing",
            "completed"
        }

        )
        {
            Assert.True(reconciler.Merge(original, Tool(status), "run", sequence++));
            Assert.Equal(status, original.Status);
        }

        Assert.False(reconciler.Merge(original, Tool("started"), "run", sequence));
    }

    [Fact]
    public void ViewModel_StartedTransitionsToPendingApprovalOnOriginalRow()
    {
        var fixture = new Fixture();
        var original = Tool("started");
        fixture.Publish(original, 1);

        var pending = Tool("requires_approval");
        pending.PendingApproval = new PendingRunApprovalDto
        {
            ApprovalRequestId = "request"
        };
        fixture.Publish(pending, 2);

        Assert.Equal("requires_approval", original.Status);
        Assert.True(original.HasPendingApprovalPending);
        fixture.PublishApproval();
        fixture.Publish(Tool("approved"), 3);
        fixture.Publish(Tool("executing"), 4);

        Assert.Equal("executing", original.Status);
        Assert.False(original.HasPendingApprovalPending);
        Assert.Equal(2, fixture.Page.Messages.Count);
        Assert.Same(original, fixture.Page.Messages[0].Content[0]);
    }

    [Theory]
    [InlineData("approved", "requires_approval")]
    [InlineData("executing", "approved")]
    [InlineData("completed", "failed")]
    [InlineData("failed", "completed")]
    [InlineData("rejected", "executing")]
    [InlineData("denied", "completed")]
    [InlineData("approved", "rejected")]
    [InlineData("approved", "denied")]
    [InlineData("executing", "rejected")]
    [InlineData("executing", "denied")]
    public void Reconciler_RejectsBackwardsAndTerminalConflicts(string status, string incoming)
    {
        var reconciler = new ToolInvocationReconciler();
        var original = Tool(status);
        reconciler.Track(original, "run", 10);

        Assert.False(reconciler.Merge(original, Tool(incoming), "run", 11));
        Assert.Equal(status, original.Status);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("Pending")]
    [InlineData("PENDING")]
    public void Approval_PendingCasingCannotBecomeARecordedDecision(string status)
    {
        var approval = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { ApprovalRequestId = "request" }, 2);
        approval.MarkDecisionRecorded(status);

        Assert.True(approval.IsPending);
        Assert.Equal("pending", approval.Approval.Status);
    }

    [Theory]
    [InlineData("Approved", "rejected")]
    [InlineData("Rejected", "approved")]
    public void Approval_TerminalCasingStillProtectsTheRecordedDecision(string status, string conflict)
    {
        var approval = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { ApprovalRequestId = "request", Status = status }, 2);
        approval.MarkDecisionRecorded(conflict);

        Assert.Equal(status, approval.Approval.Status);
        Assert.False(approval.IsPending);
    }

    [Fact]
    public void Reconciler_PreservesDetailsAndAllowsSameStatusEnrichment()
    {
        var reconciler = new ToolInvocationReconciler();
        var original = Tool("completed");
        original.DisplayArguments = JsonSerializer.SerializeToElement(new { target = "device" });

        var update = Tool("completed");
        update.FunctionName = null;
        update.ContentItemId = "continuation-content";
        update.DisplayResult = JsonSerializer.SerializeToElement(new { ok = true });
        reconciler.Track(original, "run", 10);

        Assert.True(reconciler.Merge(original, update, "run", 11));
        Assert.Equal("content", original.ContentItemId);
        Assert.Equal("device_action", original.FunctionName);
        Assert.NotNull(original.DisplayArguments);
        Assert.NotNull(original.DisplayResult);
        Assert.False(reconciler.Merge(original, Tool("completed"), "run", 9));
    }

    [Fact]
    public void Reconciler_UsesContentIdentityOnlyWithoutConflictingInvocationOrRun()
    {
        var reconciler = new ToolInvocationReconciler();
        var original = Tool("approved");
        reconciler.Track(original, "run", 1);

        var update = Tool("executing");
        update.ToolInvocationId = null;

        Assert.True(reconciler.Matches(original, update, "run"));
        Assert.False(reconciler.Matches(original, update, "other-run"));
        update.ToolInvocationId = "other-tool";

        Assert.False(reconciler.Matches(original, update, "run"));
    }

    [Fact]
    public void ViewModel_ReconcilesOriginalAcrossApprovalAndContinuationWithoutNewRow()
    {
        var fixture = new Fixture();
        var original = Tool("requires_approval");
        fixture.Publish(original, 1);

        var owner = Assert.Single(fixture.Page.Messages);
        fixture.PublishApproval();

        var approval = Assert.IsType<ToolApprovalMessageViewModel>(fixture.Page.Messages[1]);
        fixture.Publish(Tool("approved"), 3);
        fixture.Publish(Tool("executing"), 4);
        fixture.Publish(Tool("requires_approval"), 2);

        var completed = Tool("completed");
        completed.DisplayResult = JsonSerializer.SerializeToElement("done");
        fixture.Publish(completed, 5, replace: true);
        fixture.Publish(Tool("failed"), 6);

        Assert.Equal(2, fixture.Page.Messages.Count);
        Assert.Same(owner, fixture.Page.Messages[0]);
        Assert.Same(original, Assert.Single(owner.Content));
        Assert.Same(approval, fixture.Page.Messages[1]);
        Assert.Equal("completed", original.Status);
        Assert.Equal("done", original.DisplayResult?.GetString());
    }

    [Fact]
    public void ViewModel_RejectsDifferentRunConversationAndQueuedNavigationUpdates()
    {
        var fixture = new Fixture();
        fixture.Publish(Tool("approved"), 1);
        fixture.Publish(Tool("failed"), 2, runId: "other-run");
        fixture.Publish(Tool("failed"), 2, chatId: "other-chat");
        fixture.Dispatcher.Hold = true;
        fixture.Publish(Tool("completed"), 3);
        fixture.Page.IsActiveViewModel = false;
        fixture.Page.IsActiveViewModel = true;
        fixture.Dispatcher.Flush();

        Assert.Equal("approved", fixture.Page.Messages[0].Content[0].Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ViewModel_AcknowledgementSurvivesRecoveryFailureAndApprovalReplay(bool reject)
    {
        var fixture = new Fixture(request => request.Method == HttpMethod.Post ? Task.FromResult(Response("{}")) : throw new HttpRequestException("offline"));
        var approval = fixture.PublishApproval();
        var command = reject ? approval.RejectCommand : approval.ApproveCommand;
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(command).ExecuteAsync(null);

        Assert.False(approval.IsPending);
        Assert.False(approval.CanSubmitDecision);
        Assert.True(approval.NeedsRecovery);
        Assert.Equal(reject ? "rejected" : "approved", approval.Approval.Status);
        fixture.PublishApproval();

        Assert.Same(approval, Assert.Single(fixture.Page.Messages));
        Assert.False(approval.CanSubmitDecision);
        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ViewModel_AcknowledgedRecoveryCardAndCompactStatusSurviveReloadAndNavigation(bool reject)
    {
        var fixture = OfflineAfterAcknowledgement();
        fixture.Publish(Tool("requires_approval"), 1);

        var approval = fixture.PublishApproval();
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(reject ? approval.RejectCommand : approval.ApproveCommand).ExecuteAsync(null);

        Assert.Equal(reject ? "Rejected" : "Approved", fixture.Page.Messages[0].Content[0].ToolStatusLabel);
        fixture.Conversations.Messages.Add(StoredToolMessage(Tool("requires_approval")));
        await fixture.Page.LoadMessages();
        AssertRecoveredApproval(fixture.Page, reject ? "rejected" : "approved");

        Assert.Equal(reject ? "rejected" : "approved", Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content)).Status);
        fixture.Page.CurrentConversation = new ConversationViewModel
        {
            Id = "other-chat"
        };
        await fixture.Page.LoadMessages();

        Assert.Empty(fixture.Page.Messages);
        fixture.Page.CurrentConversation = new ConversationViewModel
        {
            Id = "chat"
        };
        await fixture.Page.LoadMessages();
        AssertRecoveredApproval(fixture.Page, reject ? "rejected" : "approved");

        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ViewModel_RecreatedPageRestoresMissingOriginalToolAndRecoveryCard()
    {
        var fixture = OfflineAfterAcknowledgement();
        var original = Tool("requires_approval");
        original.DisplayArguments = JsonSerializer.SerializeToElement(new { expression = "1 + 1" });
        fixture.Publish(original, 1);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(fixture.PublishApproval().ApproveCommand).ExecuteAsync(null);
        fixture.Page.IsActiveViewModel = false;

        var page = fixture.CreatePage();
        await page.LoadMessages();
        AssertRecoveredApproval(page, "approved");

        var restored = Assert.Single(page.Messages[0].Content);

        Assert.Equal(original.ToolInvocationId, restored.ToolInvocationId);
        Assert.Equal("content", restored.ContentItemId);
        Assert.Equal("Approved", restored.ToolStatusLabel);
        Assert.Equal("1 + 1", restored.DisplayArguments?.GetProperty("expression").GetString());
        await page.LoadMessages();

        Assert.Equal(2, page.Messages.Count);
        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Theory]
    [InlineData("executing", "requires_approval")]
    [InlineData("completed", "requires_approval")]
    [InlineData("failed", "requires_approval")]
    [InlineData("rejected", "requires_approval")]
    [InlineData("completed", "failed")]
    public async Task ViewModel_ReloadNeverRollsBackObservedToolProgress(string observed, string stale)
    {
        var fixture = OfflineAfterAcknowledgement();
        fixture.Publish(Tool("requires_approval"), 1);

        var approval = fixture.PublishApproval();
        var decision = observed == "rejected" ? approval.RejectCommand : approval.ApproveCommand;
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(decision).ExecuteAsync(null);

        var update = Tool(observed);
        update.DisplayResult = JsonSerializer.SerializeToElement("retained result");
        fixture.Publish(update, 4);
        fixture.Conversations.Messages.Add(StoredToolMessage(Tool(stale)));
        await fixture.Page.LoadMessages();

        var restored = Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content));

        Assert.Equal(observed, restored.Status);
        Assert.Equal("retained result", restored.DisplayResult?.GetString());
        Assert.Empty(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>());
        Assert.True(Assert.Single(fixture.Service.GetApprovalRecoveryContexts("chat")).RecoveryCompleted);
    }

    [Fact]
    public async Task ViewModel_LateAcknowledgementRestoresOnlyInItsConversation()
    {
        var submitting = new TaskCompletionSource<HttpResponseMessage>();
        var fixture = new Fixture(request => request.Method == HttpMethod.Post ? submitting.Task : Task.FromResult(Unavailable()));
        fixture.Publish(Tool("requires_approval"), 1);
        fixture.PublishApproval();

        var decision = fixture.Service.ApproveRunApprovalAsync("run", "request");
        fixture.Page.CurrentConversation = new ConversationViewModel
        {
            Id = "other-chat"
        };
        await fixture.Page.LoadMessages();
        submitting.SetResult(Response("{}"));
        await decision;

        Assert.Empty(fixture.Page.Messages);
        fixture.Page.CurrentConversation = new ConversationViewModel
        {
            Id = "chat"
        };
        await fixture.Page.LoadMessages();
        AssertRecoveredApproval(fixture.Page, "approved");

        Assert.Equal("Approved", fixture.Page.Messages[0].Content[0].ToolStatusLabel);
    }

    [Fact]
    public async Task ViewModel_LateApprovalAfterNavigationClearsUncertaintyWhenReopenedExecutionIsHeld()
    {
        var acknowledgement = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var streamRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var streamResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executionCount = 0;
        var fixture = new Fixture(request =>
        {
            var path = request.RequestUri!.AbsolutePath;

            if (request.Method == HttpMethod.Post)
            {
                executionCount++;

                return acknowledgement.Task;
            }

            if (path == "/runs")
                return Task.FromResult(Response(request.RequestUri.Query.Contains("other-chat", StringComparison.Ordinal) ? "{\"runs\":[]}" : ActiveRuns()));

            if (path.EndsWith("/recovery", StringComparison.Ordinal))
                return Task.FromResult(Response(ColdRecovery("executing", latestSequence: 3)));

            if (path.EndsWith("/events", StringComparison.Ordinal))
            {
                streamRequested.TrySetResult();

                return streamResponse.Task;
            }

            return Task.FromResult(Response("{\"runId\":\"run\",\"status\":\"completed\"}"));
        });
        fixture.Publish(Tool("requires_approval"), 1);

        var approval = fixture.PublishApproval();
        var decision = Assert.IsAssignableFrom<IAsyncRelayCommand>(approval.ApproveCommand).ExecuteAsync(null);
        var rejected = StoredToolMessage(Tool("rejected"));
        rejected.ConversationId = "other-chat";
        fixture.Conversations.Messages.Add(rejected);
        fixture.Page.CurrentConversation = new ConversationViewModel
        {
            Id = "other-chat"
        };
        await fixture.Page.LoadMessages();

        var otherRow = Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content));
        acknowledgement.SetResult(Response("{}"));
        await decision;

        Assert.Same(otherRow, Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content)));
        Assert.Equal("rejected", otherRow.Status);
        fixture.Page.CurrentConversation = new ConversationViewModel
        {
            Id = "chat"
        };

        var loading = fixture.Page.LoadMessages();

        try
        {
            await streamRequested.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(loading.IsCompleted);

            var original = Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content));

            Assert.Equal("Running", original.ToolStatusLabel);

            var restored = Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>());

            Assert.False(restored.NeedsRecovery);
            Assert.False(restored.CanSubmitDecision);
            Assert.False(restored.IsTimelineVisible);
            Assert.True(Assert.Single(fixture.Service.GetApprovalRecoveryContexts("chat")).RecoveryCompleted);
            Assert.Equal(1, executionCount);
            Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
        }
        finally
        {
            fixture.Page.IsActiveViewModel = false;
            streamResponse.TrySetResult(Response("id: 4\nevent: run.completed\ndata: {}\n\n"));
            await loading;
        }
    }

    [Theory]
    [InlineData("approved")]
    [InlineData("executing")]
    [InlineData("completed")]
    [InlineData("failed")]
    [InlineData("rejected")]
    [InlineData("denied")]
    [InlineData("cancelled")]
    public void Service_AuthoritativeProgressResolvesOnlyItsStoredApproval(string status)
    {
        var fixture = new Fixture();
        fixture.Service.RememberApproval(new RunApprovalRecoveryContext("chat", "run", new PendingRunApprovalDto { ApprovalRequestId = "request" }, 2, [Tool("requires_approval")], 0));

        var otherTool = Tool("requires_approval");
        otherTool.ToolInvocationId = "other-tool";
        otherTool.ContentItemId = "other-content";
        fixture.Service.RememberApproval(new RunApprovalRecoveryContext("chat", "run", new PendingRunApprovalDto { ApprovalRequestId = "other-request" }, 5, [otherTool], 1));

        var resolved = fixture.Service.UpdateApprovalToolState("chat", "run", Tool(status), 6, authoritative: true);

        Assert.Equal("request", Assert.Single(resolved));
        Assert.Equal(RunApprovalSubmissionState.Resolved, fixture.Service.GetApprovalSubmissionState("run", "request"));
        Assert.Equal(RunApprovalSubmissionState.None, fixture.Service.GetApprovalSubmissionState("run", "other-request"));
        Assert.False(fixture.Service.GetApprovalRecoveryContexts("chat").Single(context => context.Approval.ApprovalRequestId == "other-request").RecoveryCompleted);
        Assert.Empty(fixture.Requests);
    }

    [Theory]
    [InlineData("wrong-run")]
    [InlineData("wrong-chat")]
    [InlineData("wrong-tool")]
    [InlineData("stale")]
    [InlineData("unsequenced")]
    [InlineData("local-cache")]
    [InlineData("pending")]
    public void Service_UnmatchedOrNonAuthoritativeProgressCannotResolveApproval(string scenario)
    {
        var fixture = new Fixture();
        fixture.Service.RememberApproval(new RunApprovalRecoveryContext("chat", "run", new PendingRunApprovalDto { ApprovalRequestId = "request" }, 2, [Tool("requires_approval")], 0));

        var update = Tool(scenario == "pending" ? "requires_approval" : "executing");

        if (scenario == "wrong-tool")
            update.ToolInvocationId = "safe-tool";

        var resolved = fixture.Service.UpdateApprovalToolState(scenario == "wrong-chat" ? "other-chat" : "chat", scenario == "wrong-run" ? "other-run" : "run", update, scenario == "unsequenced" ? null : scenario == "stale" ? 2 : 3, authoritative: scenario != "local-cache");

        Assert.Empty(resolved);
        Assert.False(Assert.Single(fixture.Service.GetApprovalRecoveryContexts("chat")).RecoveryCompleted);
        Assert.Equal(RunApprovalSubmissionState.None, fixture.Service.GetApprovalSubmissionState("run", "request"));
        Assert.Empty(fixture.Requests);
    }

    [Fact]
    public async Task Service_LostAcknowledgementCannotOverwriteObservedDecisionWithUncertainty()
    {
        var response = new TaskCompletionSource<HttpResponseMessage>();
        var fixture = new Fixture(_ => response.Task);
        fixture.Service.RememberApproval(new RunApprovalRecoveryContext("chat", "run", new PendingRunApprovalDto { ApprovalRequestId = "request" }, 2, [Tool("requires_approval")], 0));

        var submission = fixture.Service.ApproveRunApprovalAsync("run", "request");
        fixture.Service.UpdateApprovalToolState("chat", "run", Tool("executing"), 3, authoritative: true);
        response.SetException(new HttpRequestException("The acknowledgement was lost."));
        await Assert.ThrowsAsync<HttpRequestException>(() => submission);

        Assert.Equal(RunApprovalSubmissionState.Resolved, fixture.Service.GetApprovalSubmissionState("run", "request"));
        Assert.True(Assert.Single(fixture.Service.GetApprovalRecoveryContexts("chat")).RecoveryCompleted);
        Assert.Single(fixture.Requests);
    }

    [Theory]
    [InlineData("executing")]
    [InlineData("completed")]
    [InlineData("failed")]
    public async Task ViewModel_AcknowledgementNeverRollsBackProgressReceivedDuringSubmission(string status)
    {
        var submitting = new TaskCompletionSource<HttpResponseMessage>();
        var fixture = new Fixture(request => request.Method == HttpMethod.Post ? submitting.Task : Task.FromResult(Unavailable()));
        fixture.Publish(Tool("requires_approval"), 1);

        var approval = fixture.PublishApproval();
        var decision = Assert.IsAssignableFrom<IAsyncRelayCommand>(approval.ApproveCommand).ExecuteAsync(null);
        fixture.Publish(Tool(status), 4);
        submitting.SetResult(Response("{}"));
        await decision;

        Assert.Equal(status, fixture.Page.Messages[0].Content[0].Status);
        AssertRecoveredApproval(fixture.Page, "approved");

        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ViewModel_UncertainReloadCannotBecomeActionableOrShowApproved()
    {
        var fixture = new Fixture(_ => Task.FromResult(Unavailable()));
        fixture.Publish(Tool("requires_approval"), 1);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(fixture.PublishApproval().ApproveCommand).ExecuteAsync(null);
        await fixture.Page.LoadMessages();

        var approval = Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>());

        Assert.True(approval.IsPending);
        Assert.True(approval.NeedsRecovery);
        Assert.False(approval.CanSubmitDecision);
        Assert.Equal("requires_approval", fixture.Page.Messages[0].Content[0].Status);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(approval.ApproveCommand).ExecuteAsync(null);

        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ViewModel_OldAcknowledgementDoesNotAdvanceAnotherRequestOrRun()
    {
        var fixture = OfflineAfterAcknowledgement();
        fixture.Publish(Tool("requires_approval"), 1);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(fixture.PublishApproval().ApproveCommand).ExecuteAsync(null);

        var next = Tool("requires_approval");
        next.ToolInvocationId = "next-tool";
        next.ContentItemId = "next-content";
        fixture.Publish(next, 4);

        var nextApproval = fixture.PublishApproval("next-request", 5);
        fixture.PublishApproval();

        Assert.Equal("requires_approval", next.Status);
        Assert.True(nextApproval.CanSubmitDecision);
        Assert.Equal(RunApprovalSubmissionState.None, fixture.Service.GetApprovalSubmissionState("run", "next-request"));
        Assert.Equal(RunApprovalSubmissionState.None, fixture.Service.GetApprovalSubmissionState("other-run", "request"));
        Assert.Single(fixture.Service.GetApprovalRecoveryContexts("chat").Single(context => context.Approval.ApprovalRequestId == "request").ToolInvocations);
        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ViewModel_LogoutClearsRetainedRecoveryAndAcknowledgement()
    {
        var fixture = OfflineAfterAcknowledgement();
        fixture.Page.UserInput = "Edit both private images";
        fixture.Page.AttachedImages.Add("private-local-upload.png");
        fixture.Page.SavedImageReferences.Add(new MessageContentItem { Type = "image", MediaId = "private-saved-image" });
        fixture.Publish(Tool("requires_approval"), 1);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(fixture.PublishApproval().ApproveCommand).ExecuteAsync(null);
        fixture.Events.PublishLogoutRequested(new LogoutRequestedEvent());

        Assert.Empty(fixture.Page.UserInput);
        Assert.Empty(fixture.Page.AttachedImages);
        Assert.Empty(fixture.Page.SavedImageReferences);
        Assert.Empty(fixture.Service.GetApprovalRecoveryContexts("chat"));
        Assert.Equal(RunApprovalSubmissionState.None, fixture.Service.GetApprovalSubmissionState("run", "request"));

        var page = fixture.CreatePage();
        await page.LoadMessages();

        Assert.Empty(page.Messages);
    }

    [Fact]
    public async Task ViewModel_CompletedRecoveryDoesNotRecreateWarningOnReload()
    {
        var offline = true;
        var fixture = new Fixture(request => Task.FromResult(request.Method == HttpMethod.Post ? Response("{}") : offline ? Unavailable() : Response(request.RequestUri!.AbsolutePath.EndsWith("recovery", StringComparison.Ordinal) ? Recovery("completed") : "{\"runId\":\"run\",\"status\":\"completed\"}")));
        fixture.Publish(Tool("requires_approval"), 1);

        var approval = fixture.PublishApproval();
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(approval.ApproveCommand).ExecuteAsync(null);
        offline = false;
        await approval.RecoverCommand.ExecuteAsync(null);
        await fixture.Page.LoadMessages();

        Assert.Empty(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>());
        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    private static Fixture OfflineAfterAcknowledgement() => new(request => Task.FromResult(request.Method == HttpMethod.Post ? Response("{}") : Unavailable()));

    private static HttpResponseMessage Unavailable() => new(HttpStatusCode.ServiceUnavailable)
    {
        Content = new StringContent("unavailable")
    };

    private static ChatMessage StoredToolMessage(MessageContentItem item) => new()
    {
        Id = "stored-message",
        Role = "assistant",
        ConversationId = "chat",
        Content = [item]
    };

    private static void AssertRecoveredApproval(ChatPageViewModel page, string status)
    {
        var approval = Assert.Single(page.Messages.OfType<ToolApprovalMessageViewModel>());

        Assert.Equal(status, approval.Approval.Status);
        Assert.False(approval.IsPending);
        Assert.False(approval.CanSubmitDecision);
        Assert.True(approval.NeedsRecovery);
        Assert.True(approval.RecoverCommand.CanExecute(null));
    }

    [Fact]
    public async Task ViewModel_UncertainSubmissionRequiresMatchedPendingRecoveryBeforeRetry()
    {
        var recovering = new TaskCompletionSource<HttpResponseMessage>();
        var fixture = new Fixture(request => request.Method == HttpMethod.Post ? throw new HttpRequestException("lost acknowledgement") : recovering.Task);
        var approval = fixture.PublishApproval();
        var decision = Assert.IsAssignableFrom<IAsyncRelayCommand>(approval.ApproveCommand).ExecuteAsync(null);

        Assert.False(approval.CanSubmitDecision);
        Assert.True(approval.NeedsRecovery);
        recovering.SetResult(Response(Recovery("running", pending: true)));
        await decision;

        Assert.True(approval.CanSubmitDecision);
        Assert.Equal(RunApprovalSubmissionState.None, fixture.Service.GetApprovalSubmissionState("run", "request"));
        Assert.Collection(fixture.Requests, request => Assert.Equal(HttpMethod.Post, request.Method), request => Assert.EndsWith("/runs/run/recovery", request.Uri, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("other-run", "chat")]
    [InlineData("run", "other-chat")]
    public async Task ViewModel_MismatchedRecoveryNeverMakesUncertainSubmitActionable(string runId, string chatId)
    {
        var fixture = new Fixture(request => request.Method == HttpMethod.Post ? throw new HttpRequestException("lost acknowledgement") : Task.FromResult(Response(Recovery("running", true, runId, chatId))));
        var approval = fixture.PublishApproval();
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(approval.ApproveCommand).ExecuteAsync(null);

        Assert.False(approval.CanSubmitDecision);
        Assert.True(approval.NeedsRecovery);
        Assert.Equal(RunApprovalSubmissionState.Uncertain, fixture.Service.GetApprovalSubmissionState("run", "request"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ViewModel_LateAcknowledgementCannotContinueAfterNavigationOrLogout(bool logout)
    {
        var submitting = new TaskCompletionSource<HttpResponseMessage>();
        var fixture = new Fixture(_ => submitting.Task);
        var approval = fixture.PublishApproval();
        var decision = Assert.IsAssignableFrom<IAsyncRelayCommand>(approval.ApproveCommand).ExecuteAsync(null);

        if (logout)
            fixture.Events.PublishLogoutRequested(new LogoutRequestedEvent());
        else
            fixture.Page.CurrentConversation = new ConversationViewModel
            {
                Id = "other-chat"
            };

        submitting.SetResult(Response("{}"));
        await decision;

        Assert.Single(fixture.Requests);
        Assert.False(fixture.Page.IsTyping);
        Assert.True(approval.IsPending);
    }

    [Fact]
    public async Task Service_ConcurrentDecisionCannotResubmitAndRecoveryCannotUnlockInflightPost()
    {
        var submitting = new TaskCompletionSource<HttpResponseMessage>();
        var fixture = new Fixture(request => request.Method == HttpMethod.Post ? submitting.Task : Task.FromResult(Response(Recovery("running", true))));
        var decision = fixture.Service.ApproveRunApprovalAsync("run", "request");
        await fixture.Service.RecoverRunApprovalAsync("run", "chat", "request", 2);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.RejectRunApprovalAsync("run", "request"));
        submitting.SetResult(Response("{}"));
        await decision;

        Assert.Equal(RunApprovalSubmissionState.Approved, fixture.Service.GetApprovalSubmissionState("run", "request"));
        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ViewModel_RecoveryKeepsStopDisabledUntilEmptySnapshotRegistersTheRun()
    {
        var listing = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovering = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var streaming = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recoveryRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixture = new Fixture(request =>
        {
            if (request.Method == HttpMethod.Post) return Task.FromResult(Response("{}"));
            if (request.RequestUri!.AbsolutePath.EndsWith("/recovery", StringComparison.Ordinal))
            {
                recoveryRequested.TrySetResult();
                return recovering.Task;
            }
            return request.RequestUri.AbsolutePath.EndsWith("/events", StringComparison.Ordinal) ? streaming.Task : listing.Task;
        });
        fixture.Service.ActiveRunRegistered += (_, _) => registration.TrySetResult();
        var loading = fixture.Page.LoadMessages();
        try
        {
            Assert.True(fixture.Page.IsTyping);
            Assert.False(fixture.Page.StopGeneratingResponseCommand.CanExecute(null));
            listing.SetResult(Response("{\"runs\":[{\"id\":\"run\",\"conversationId\":\"chat\",\"status\":\"running\"}]}"));
            await recoveryRequested.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(fixture.Page.StopGeneratingResponseCommand.CanExecute(null));
            Assert.False(await fixture.Service.CancelActiveRunAsync("chat"));
            recovering.SetResult(Response("{\"runId\":\"run\",\"conversationId\":\"chat\",\"status\":\"running\",\"latestSequence\":0,\"partialMessage\":null}"));
            await registration.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(fixture.Page.StopGeneratingResponseCommand.CanExecute(null));
            Assert.Empty(fixture.Page.Messages);
            await ((IAsyncRelayCommand)fixture.Page.StopGeneratingResponseCommand).ExecuteAsync(null);
            Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post && request.Uri.EndsWith("/runs/run/cancel", StringComparison.Ordinal));
            streaming.SetResult(Response("id: 1\nevent: run.cancelled\ndata: {}\n\n"));
            await loading.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(fixture.Page.IsTyping);
        }
        finally
        {
            fixture.Page.IsActiveViewModel = false;
            listing.TrySetResult(Response("{\"runs\":[]}"));
            recovering.TrySetResult(Response(Recovery("cancelled")));
            streaming.TrySetResult(Response("id: 1\nevent: run.cancelled\ndata: {}\n\n"));
            await loading;
        }
    }

    [Fact]
    public async Task Service_StreamPreservesIdentitySequenceAndRejectsStaleAndWrongScope()
    {
        var blocks = "id: 2\nevent: message.tool_invocation.updated\ndata: {\"runId\":\"run\",\"conversationId\":\"chat\",\"toolInvocation\":{\"type\":\"tool_invocation\",\"toolInvocationId\":\"original\",\"contentItemId\":\"original-content\",\"status\":\"executing\"}}\n\n" + "id: 1\nevent: message.tool_invocation.updated\ndata: {\"toolInvocation\":{\"type\":\"tool_invocation\",\"status\":\"approved\"}}\n\n" + "id: 3\nevent: message.tool_invocation.updated\ndata: {\"runId\":\"other\",\"toolInvocation\":{\"type\":\"tool_invocation\",\"status\":\"failed\"}}\n\n" + "id: 4\nevent: run.completed\ndata: {}\n\n";
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.AbsolutePath.EndsWith("recovery", StringComparison.Ordinal) ? Recovery("running", latestSequence: 1) : request.RequestUri.AbsolutePath.EndsWith("events", StringComparison.Ordinal) ? blocks : "{\"runId\":\"run\",\"status\":\"completed\"}")));
        var updates = new List<ChatResponseDto>();
        fixture.Events.ChatMessageReceived += (_, message) => updates.Add(Assert.IsType<ChatResponseDto>(message.Message));
        await fixture.Service.ContinueRunStreamAsync("run", "chat");

        var update = Assert.Single(updates);

        Assert.Equal("run", update.RunId);
        Assert.Equal(2, update.LatestSequence);
        Assert.Equal("original", Assert.Single(update.Content).ToolInvocationId);
        Assert.Equal("original-content", update.Content[0].ContentItemId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Service_StreamClosureRecoversAndObservesCompletionWithoutRepeatingExecution(bool interrupted)
    {
        var reconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completion = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var streamReads = 0;
        var recoveryReads = 0;
        var fixture = new Fixture(request =>
        {
            var path = request.RequestUri!.AbsolutePath;

            if (path.EndsWith("/recovery", StringComparison.Ordinal))
                return Task.FromResult(Response(ColdRecovery("executing", latestSequence: ++recoveryReads == 1 ? 3 : 4)));

            if (path.EndsWith("/events", StringComparison.Ordinal))
            {
                const string observedEvent = "id: 5\nevent: run.progress\ndata: {}\n\n";

                if (++streamReads == 1)
                    return Task.FromResult(interrupted ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new InterruptedResponseStream(observedEvent)) } : Response(observedEvent));

                reconnected.TrySetResult();

                return completion.Task;
            }

            return Task.FromResult(Response(JsonSerializer.Serialize(new RunResultResponseDto { RunId = "run", Status = "completed", Message = new ChatMessageDto { Role = "assistant", Content = [Tool("completed")] }, })));
        });
        var running = fixture.Service.ContinueRunStreamAsync("run", "chat");

        try
        {
            await reconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(running.IsCompleted);

            var original = Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content));

            Assert.Equal("Running", original.ToolStatusLabel);
            Assert.Equal(2, recoveryReads);
            Assert.Equal(2, streamReads);
            completion.SetResult(Response("id: 10\nevent: run.completed\ndata: {}\n\n"));
            await running;

            Assert.Same(original, Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content)));
            Assert.Equal("Completed", original.ToolStatusLabel);
            Assert.Contains(fixture.Requests, request => request.Uri.EndsWith("/events?after=5", StringComparison.Ordinal));
            Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
        }
        finally
        {
            fixture.Page.IsActiveViewModel = false;
            completion.TrySetResult(Response("id: 10\nevent: run.completed\ndata: {}\n\n"));

            try
            {
                await running;
            }
            catch (IOException)
            {
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Service_StreamClosureAfterNavigationOrLogoutDoesNotReconnect(bool logout)
    {
        var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fixture = new Fixture(request => request.RequestUri!.AbsolutePath.EndsWith("/recovery", StringComparison.Ordinal) ? Task.FromResult(Response(ColdRecovery("executing", latestSequence: 3))) : response.Task);
        using var cancellation = new CancellationTokenSource();
        var running = fixture.Service.ContinueRunStreamAsync("run", "chat", cancellation.Token);

        if (logout)
            fixture.Events.PublishLogoutRequested(new LogoutRequestedEvent());
        else
            cancellation.Cancel();

        response.SetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new InterruptedResponseStream()) });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

        Assert.Equal(2, fixture.Requests.Count);
        Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
        fixture.Page.IsActiveViewModel = false;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true, 408)]
    [InlineData(false, true, 429)]
    [InlineData(false, true, 500)]
    [InlineData(false, true, 502)]
    [InlineData(false, true, 503)]
    [InlineData(false, true, 504)]
    [InlineData(false, false, 503)]
    public async Task Service_ExhaustedStreamsPollRecoveryForCompletionOrLaterApproval(bool interrupted, bool laterApproval, int retryableStatus = 0)
    {
        var recoveryReads = 0;
        var streamReads = 0;
        var secondTool = Tool("requires_approval");
        secondTool.ToolInvocationId = "second";
        secondTool.ContentItemId = "second-content";

        var finalRecovery = JsonSerializer.Serialize(new RunRecoveryResponseDto { RunId = "run", ConversationId = "chat", Status = laterApproval ? "running" : "completed", LatestSequence = 10, StatusDetail = laterApproval ? "waiting_for_approval" : null, PendingApproval = laterApproval ? new PendingRunApprovalDto { ApprovalRequestId = "second-request", GatedToolCalls = [new() { ProviderCallId = "second", ToolName = "device_action" }], } : null, PartialMessage = new RunRecoveryPartialMessageDto { ContentItems = laterApproval ? [Tool("completed"), secondTool] : [Tool("completed")], }, });
        var fixture = new Fixture(request =>
        {
            var path = request.RequestUri!.AbsolutePath;

            if (path.EndsWith("/recovery", StringComparison.Ordinal))
                return Task.FromResult(Response(++recoveryReads < 6 ? ColdRecovery("executing", latestSequence: 3) : finalRecovery));

            if (path.EndsWith("/events", StringComparison.Ordinal))
            {
                streamReads++;

                if (retryableStatus != 0 && streamReads > 1)
                    return Task.FromResult(new HttpResponseMessage((HttpStatusCode)retryableStatus) { Content = new StringContent("temporarily unavailable") });

                return Task.FromResult(interrupted ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new InterruptedResponseStream()) } : Response(string.Empty));
            }

            Assert.EndsWith("/result", path, StringComparison.Ordinal);

            return Task.FromResult(Response(JsonSerializer.Serialize(new RunResultResponseDto { RunId = "run", Status = "completed", Message = new ChatMessageDto { Role = "assistant", Content = [Tool("completed")] }, })));
        });
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        try
        {
            await fixture.Service.ContinueRunStreamAsync("run", "chat", cancellation.Token);

            Assert.Equal(6, recoveryReads);
            Assert.Equal(3, streamReads);

            var tools = fixture.Page.Messages.SelectMany(message => message.Content).Where(item => item.Type == "tool_invocation").ToList();

            Assert.Equal("Completed", Assert.Single(tools, tool => tool.ToolInvocationId == "tool").ToolStatusLabel);

            if (laterApproval)
            {
                var approval = Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>());

                Assert.Equal("second-request", approval.Approval.ApprovalRequestId);
                Assert.True(approval.CanSubmitDecision);
                Assert.Equal("Needs approval", Assert.Single(tools, tool => tool.ToolInvocationId == "second").ToolStatusLabel);
            }
            else
                Assert.Empty(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>());

            Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
        }
        finally
        {
            fixture.Page.IsActiveViewModel = false;
        }
    }

    [Theory]
    [InlineData(400, false)]
    [InlineData(401, false)]
    [InlineData(403, false)]
    [InlineData(404, false)]
    [InlineData(409, false)]
    [InlineData(422, false)]
    [InlineData(501, false)]
    [InlineData(503, false)]
    [InlineData(400, true)]
    [InlineData(401, true)]
    [InlineData(403, true)]
    [InlineData(404, true)]
    [InlineData(409, true)]
    [InlineData(422, true)]
    [InlineData(501, true)]
    [InlineData(503, true)]
    public async Task Service_NonRetryableApiErrorsEscapeWithoutRetry(int status, bool failRecovery)
    {
        var recoveryReads = 0;
        var streamReads = 0;
        var fixture = new Fixture(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/recovery", StringComparison.Ordinal))
            {
                if (++recoveryReads == 1 || !failRecovery)
                    return Task.FromResult(Response(ColdRecovery("executing", latestSequence: 3)));
            }
            else
            {
                streamReads++;

                if (failRecovery)
                    return Task.FromResult(Response(string.Empty));
            }

            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(JsonSerializer.Serialize(new { code = "fixture_error", retryable = status != 503 })), });
        });
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        try
        {
            var error = await Assert.ThrowsAsync<GaiaApiException>(() => fixture.Service.ContinueRunStreamAsync("run", "chat", cancellation.Token));

            Assert.Equal((HttpStatusCode)status, error.StatusCode);
            Assert.Equal(1, streamReads);
            Assert.Equal(failRecovery ? 2 : 1, recoveryReads);
            Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
        }
        finally
        {
            fixture.Page.IsActiveViewModel = false;
        }
    }

    [Fact]
    public async Task Sdk_ApprovalRoutesAndRecoveryRetainOriginalIdentityAndDetails()
    {
        var fixture = new Fixture(_ => Task.FromResult(Response("{\"runId\":\"run/id\",\"conversationId\":\"chat\",\"partialMessage\":{\"contentItems\":[{\"type\":\"tool_invocation\",\"toolInvocationId\":\"original\",\"contentItemId\":\"original-content\",\"status\":\"approved\",\"displayArguments\":{\"value\":{\"x\":1}}}]}}")));
        await fixture.Client.ApproveRunApprovalAsync("run/id", "request/id");
        await fixture.Client.RejectRunApprovalAsync("run/id", "request/id");

        var recovery = await fixture.Client.GetRunRecoveryAsync("run/id");

        var requests = fixture.Requests.ToArray();
        Assert.EndsWith("/runs/run%2Fid/approvals/request%2Fid/approve", requests[0].Uri, StringComparison.Ordinal);
        Assert.EndsWith("/runs/run%2Fid/approvals/request%2Fid/reject", requests[1].Uri, StringComparison.Ordinal);

        var item = Assert.Single(recovery.PartialMessage!.ContentItems!);

        Assert.Equal("original", item.ToolInvocationId);
        Assert.Equal("original-content", item.ContentItemId);
        Assert.Equal("Approved", item.ToolStatusLabel);
        Assert.True(item.HasDisplayArguments);
    }

    [Fact]
    public async Task NativeVoiceApproval_StillUsesRealtimeSessionInsteadOfRunsApi()
    {
        var fixture = new Fixture();
        var session = new VoiceSession();
        typeof(ChatPageViewModel).GetField("_realtimeVoiceSession", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fixture.Page, session);

        var item = Tool("requires_approval");
        item.PendingApproval = new PendingRunApprovalDto
        {
            ApprovalRequestId = "voice-request"
        };
        fixture.Page.Messages.Add(new ChatMessageViewModel { ConversationId = "chat", Content = [item] });
        await fixture.Page.ApproveRealtimeToolApprovalCommand.ExecuteAsync(item);

        Assert.Equal(("voice-request", "approve"), Assert.Single(session.Decisions));
        Assert.Empty(fixture.Requests);
    }

    [Theory]
    [InlineData("prepare_desk_item", false)]
    [InlineData("prepare_desk_mail", true)]
    [InlineData("prepare_desk_action", true)]
    [InlineData("track_mail_reply", false)]
    [InlineData("schedule_mail_briefing", false)]
    [InlineData("cancel_mail_tracking", false)]
    [InlineData("cancel_mail_tracking", true)]
    public async Task NativeVoiceApproval_CannotApproveDeskOrMailToolsInline(string tool, bool batch)
    {
        var fixture = new Fixture();
        var session = new VoiceSession();
        typeof(ChatPageViewModel).GetField("_realtimeVoiceSession", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fixture.Page, session);
        var item = Tool("requires_approval");
        if (!batch)
            item.FunctionName = tool;

        item.PendingApproval = new PendingRunApprovalDto
        {
            ApprovalRequestId = "voice-request",
            GatedToolCalls = batch ? [new() { ToolName = "ordinary" }, new() { ToolName = tool }] : []
        };
        fixture.Page.Messages.Add(new ChatMessageViewModel { ConversationId = "chat", Content = [item] });
        await fixture.Page.ApproveRealtimeToolApprovalCommand.ExecuteAsync(item);
        Assert.Empty(session.Decisions);
        Assert.False(fixture.Page.ApproveRealtimeToolApprovalCommand.CanExecute(item));
        await fixture.Page.RejectRealtimeToolApprovalCommand.ExecuteAsync(item);
        Assert.Equal(("voice-request", "reject"), Assert.Single(session.Decisions));
        Assert.Empty(fixture.Requests);
    }

    [Fact]
    public async Task ViewModel_OlderRecoveryCannotAuthorizeRetry()
    {
        var fixture = new Fixture(request => request.Method == HttpMethod.Post ? throw new HttpRequestException("lost acknowledgement") : Task.FromResult(Response(Recovery("running", true, latestSequence: 1))));
        var approval = fixture.PublishApproval();
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(approval.ApproveCommand).ExecuteAsync(null);

        Assert.False(approval.CanSubmitDecision);
        Assert.True(approval.NeedsRecovery);
        Assert.Equal(RunApprovalSubmissionState.Uncertain, fixture.Service.GetApprovalSubmissionState("run", "request"));
    }

    [Fact]
    public void ViewModel_RunFailurePreservesOriginalToolRowAndDetails()
    {
        var fixture = new Fixture();
        var original = Tool("failed");
        original.DisplayResult = JsonSerializer.SerializeToElement("tool failure");
        fixture.Publish(original, 1);
        fixture.Events.PublishMessageReceived(new MessageReceivedEvent { ChatId = "chat", Message = new ChatResponseDto { RunId = "run", Failure = new RunFailureDto { RunId = "run", Message = "Run failed" } }, });

        Assert.Equal(2, fixture.Page.Messages.Count);
        Assert.Same(original, fixture.Page.Messages[0].Content[0]);
        Assert.True(fixture.Page.Messages[1].IsErrorMessage);
    }

    [Fact]
    public async Task ViewModel_ReconnectClearsRecoveryWarningWithoutResubmittingAcknowledgedDecision()
    {
        var offline = true;
        var fixture = new Fixture(request =>
        {
            if (request.Method == HttpMethod.Post)
                return Task.FromResult(Response("{}"));

            if (offline)
                throw new HttpRequestException("offline");

            return Task.FromResult(Response(request.RequestUri!.AbsolutePath.EndsWith("recovery", StringComparison.Ordinal) ? Recovery("completed") : "{\"runId\":\"run\",\"status\":\"completed\"}"));
        });
        var approval = fixture.PublishApproval();
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(approval.ApproveCommand).ExecuteAsync(null);

        Assert.True(approval.NeedsRecovery);
        offline = false;
        await approval.RecoverCommand.ExecuteAsync(null);

        Assert.False(approval.NeedsRecovery);
        Assert.False(approval.CanSubmitDecision);
        Assert.Equal("Approved", approval.DecisionStatusText);
        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public void ViewModel_ConflictingInvocationIdsDoNotOverwriteOriginal()
    {
        var fixture = new Fixture();
        var original = Tool("approved");
        fixture.Publish(original, 1);

        var different = Tool("executing");
        different.ToolInvocationId = "different-tool";
        fixture.Publish(different, 2);

        Assert.Equal(2, fixture.Page.Messages[0].Content.Count);
        Assert.Same(original, fixture.Page.Messages[0].Content[0]);
        Assert.Equal("approved", original.Status);
    }

    [Fact]
    public void Reconciler_NullDetailsAndRejectedNewerStatusCannotEraseOrRewindEvidence()
    {
        var reconciler = new ToolInvocationReconciler();
        var original = Tool("completed");
        original.DisplayResult = JsonSerializer.SerializeToElement("result");

        var update = Tool("completed");
        update.DisplayResult = JsonSerializer.SerializeToElement<object?>(null);

        Assert.True(reconciler.Merge(original, update, "run", 10));
        Assert.Equal("result", original.DisplayResult?.GetString());
        Assert.False(reconciler.Merge(original, Tool("failed"), "run", 20));
        Assert.False(reconciler.Merge(original, Tool("completed"), "run", 19));
    }

    [Fact]
    public void ViewModel_NewCheckpointClosesOldCardAndRejectsOlderReplay()
    {
        var fixture = new Fixture();
        var original = fixture.PublishApproval();
        fixture.Events.PublishMessageReceived(new MessageReceivedEvent { ChatId = "chat", Message = new ChatResponseDto { RunId = "run", LatestSequence = 10, PendingApproval = new PendingRunApprovalDto { ApprovalRequestId = "next-request" } }, });

        Assert.False(original.CanSubmitDecision);
        fixture.Events.PublishMessageReceived(new MessageReceivedEvent { ChatId = "chat", Message = new ChatResponseDto { RunId = "run", LatestSequence = 9, PendingApproval = new PendingRunApprovalDto { ApprovalRequestId = "stale-request" } }, });

        Assert.Equal(2, fixture.Page.Messages.Count);
        Assert.Equal("next-request", Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>(), item => item.CanSubmitDecision).Approval.ApprovalRequestId);
    }

    [Theory]
    [InlineData("approved")]
    [InlineData("executing")]
    [InlineData("completed")]
    [InlineData("failed")]
    [InlineData("rejected")]
    [InlineData("denied")]
    public async Task ViewModel_RemoteDecisionReconcilesOriginalBeforeReconnectFailureAndSurvivesReload(string status)
    {
        var reads = 0;
        var fixture = new Fixture(_ => Task.FromResult(++reads == 1 ? Response(RecoveryWithTools(status)) : Unavailable()));
        var original = Tool("requires_approval");
        original.DisplayArguments = JsonSerializer.SerializeToElement(new { expression = "1 + 1" });
        fixture.Publish(original, 1);

        var approval = fixture.PublishApproval();
        await ObserveOnceAsync(fixture.Page, approval);

        Assert.Equal(status, original.Status);
        Assert.Same(original, fixture.Page.Messages[0].Content[0]);
        Assert.False(approval.CanSubmitDecision);
        Assert.False(approval.IsPending);
        Assert.True(approval.NeedsRecovery);
        Assert.Equal(RunApprovalSubmissionState.Resolved, fixture.Service.GetApprovalSubmissionState("run", "request"));
        await fixture.Page.LoadMessages();

        var restored = Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>());

        Assert.False(restored.IsPending);
        Assert.True(restored.NeedsRecovery);
        Assert.False(restored.CanSubmitDecision);
        Assert.Equal(status, fixture.Page.Messages[0].Content[0].Status);
        Assert.Equal("1 + 1", fixture.Page.Messages[0].Content[0].DisplayArguments?.GetProperty("expression").GetString());
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(restored.ApproveCommand).ExecuteAsync(null);

        Assert.DoesNotContain(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ViewModel_PendingCardAutomaticallyObservesRemoteDecision()
    {
        var reads = 0;
        var fixture = new Fixture(_ => Task.FromResult(++reads == 1 ? Response(RecoveryWithTools("executing")) : Unavailable()));
        var original = Tool("requires_approval");
        fixture.Publish(original, 1);

        var approval = fixture.PublishApproval();
        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        approval.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(approval.NeedsRecovery) && approval.NeedsRecovery)
                recovered.TrySetResult();
        };

        try
        {
            await recovered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal("Running", original.ToolStatusLabel);
            Assert.False(approval.CanSubmitDecision);
            Assert.False(approval.IsPending);
            Assert.Equal(2, fixture.Requests.Count);
            Assert.DoesNotContain(fixture.Requests, request => request.Method == HttpMethod.Post);
        }
        finally
        {
            fixture.Page.IsActiveViewModel = false;
        }
    }

    [Fact]
    public async Task ViewModel_ObservationOfSamePendingRequestDoesNotChangeCardOrSubmit()
    {
        var fixture = new Fixture(_ => Task.FromResult(Response(Recovery("running", pending: true))));
        var approval = fixture.PublishApproval();
        await ObserveOnceAsync(fixture.Page, approval);

        Assert.Same(approval, Assert.Single(fixture.Page.Messages));
        Assert.True(approval.CanSubmitDecision);
        Assert.False(approval.NeedsRecovery);
        Assert.Equal(RunApprovalSubmissionState.None, fixture.Service.GetApprovalSubmissionState("run", "request"));
        Assert.Single(fixture.Requests);
        fixture.Page.IsActiveViewModel = false;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ViewModel_RemoteObservationCannotApplyAfterNavigationOrLogout(bool logout)
    {
        var recovering = new TaskCompletionSource<HttpResponseMessage>();
        var fixture = new Fixture(_ => recovering.Task);
        var original = Tool("requires_approval");
        fixture.Publish(original, 1);

        var approval = fixture.PublishApproval();
        var observing = ObserveOnceAsync(fixture.Page, approval);

        if (logout)
            fixture.Events.PublishLogoutRequested(new LogoutRequestedEvent());
        else
            fixture.Page.CurrentConversation = new ConversationViewModel
            {
                Id = "other-chat"
            };

        recovering.SetResult(Response(RecoveryWithTools("executing")));

        try
        {
            await observing;
        }
        catch (OperationCanceledException)
        {
        }

        Assert.Equal("requires_approval", original.Status);
        Assert.True(approval.IsPending);
        Assert.Single(fixture.Requests);

        if (logout)
            Assert.Empty(fixture.Service.GetApprovalRecoveryContexts("chat"));
    }

    [Theory]
    [InlineData("other-run", "chat")]
    [InlineData("run", "other-chat")]
    public async Task ViewModel_RemoteObservationRejectsMismatchedScope(string runId, string conversationId)
    {
        var fixture = new Fixture(_ => Task.FromResult(Response(Recovery("running", runId: runId, chatId: conversationId))));
        var approval = fixture.PublishApproval();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ObserveOnceAsync(fixture.Page, approval));

        Assert.True(approval.IsPending);
        Assert.Single(fixture.Requests);
        Assert.Equal(RunApprovalSubmissionState.None, fixture.Service.GetApprovalSubmissionState("run", "request"));
        fixture.Page.IsActiveViewModel = false;
    }

    [Fact]
    public async Task ViewModel_RemoteObservationAdvancesToNextApprovalWithoutReopeningOldRequest()
    {
        var next = Tool("requires_approval");
        next.ToolInvocationId = "next-tool";
        next.ContentItemId = "next-content";

        var recovery = new RunRecoveryResponseDto
        {
            RunId = "run",
            ConversationId = "chat",
            Status = "running",
            StatusDetail = "waiting_for_approval",
            LatestSequence = 5,
            PendingApproval = new PendingRunApprovalDto
            {
                ApprovalRequestId = "next-request"
            },
            PartialMessage = new RunRecoveryPartialMessageDto
            {
                ContentItems = [Tool("completed"), next]
            },
        };
        var fixture = new Fixture(_ => Task.FromResult(Response(JsonSerializer.Serialize(recovery))));
        var original = Tool("requires_approval");
        fixture.Publish(original, 1);

        var approval = fixture.PublishApproval();
        await ObserveOnceAsync(fixture.Page, approval);

        Assert.False(approval.CanSubmitDecision);
        Assert.Equal("completed", original.Status);

        var current = Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>(), item => item.CanSubmitDecision);

        Assert.Equal("next-request", current.Approval.ApprovalRequestId);
        Assert.Equal("next-tool", Assert.Single(fixture.Service.GetApprovalRecoveryContexts("chat").Single(context => context.Approval.ApprovalRequestId == "next-request").ToolInvocations).ToolInvocationId);
        Assert.Single(fixture.Requests);
        fixture.Page.IsActiveViewModel = false;
    }

    [Fact]
    public async Task ViewModel_RemoteObservationDoesNotStartDuplicateContinuationAfterLocalAcknowledgement()
    {
        var recovering = new TaskCompletionSource<HttpResponseMessage>();
        var reads = 0;
        var fixture = new Fixture(request => request.Method == HttpMethod.Post ? Task.FromResult(Response("{}")) : ++reads == 1 ? recovering.Task : Task.FromResult(Unavailable()));
        fixture.Publish(Tool("requires_approval"), 1);

        var approval = fixture.PublishApproval();
        var observing = ObserveOnceAsync(fixture.Page, approval);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(approval.ApproveCommand).ExecuteAsync(null);
        recovering.SetResult(Response(RecoveryWithTools("executing")));
        await observing;

        Assert.Equal(2, reads);
        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
        Assert.False(approval.CanSubmitDecision);
        Assert.True(approval.NeedsRecovery);
        Assert.Equal("approved", approval.Approval.Status);
    }

    [Fact]
    public async Task Service_ObservationStartedBeforeSubmissionCannotUnlockUncertainDecision()
    {
        var recovering = new TaskCompletionSource<HttpResponseMessage>();
        var fixture = new Fixture(request => request.Method == HttpMethod.Post ? throw new HttpRequestException("lost acknowledgement") : recovering.Task);
        var observation = fixture.Service.RecoverRunApprovalAsync("run", "chat", "request", 2);
        await Assert.ThrowsAsync<HttpRequestException>(() => fixture.Service.ApproveRunApprovalAsync("run", "request"));
        recovering.SetResult(Response(Recovery("running", pending: true)));
        await observation;

        Assert.Equal(RunApprovalSubmissionState.Uncertain, fixture.Service.GetApprovalSubmissionState("run", "request"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.ApproveRunApprovalAsync("run", "request"));

        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Theory]
    [InlineData("approved")]
    [InlineData("rejected")]
    public async Task ViewModel_RemoteRecordedApprovalUsesExactServerRequestIdentity(string status)
    {
        var reads = 0;
        var recovery = new RunRecoveryResponseDto
        {
            RunId = "run",
            ConversationId = "chat",
            Status = "running",
            LatestSequence = 3,
            PendingApproval = new PendingRunApprovalDto
            {
                ApprovalRequestId = "request",
                Status = status
            },
        };
        var fixture = new Fixture(_ => Task.FromResult(++reads == 1 ? Response(JsonSerializer.Serialize(recovery)) : Unavailable()));
        var original = Tool("requires_approval");
        fixture.Publish(original, 1);

        var approval = fixture.PublishApproval();
        await ObserveOnceAsync(fixture.Page, approval);

        Assert.Equal(status, original.Status);
        Assert.Equal(status, approval.Approval.Status);
        Assert.False(approval.IsPending);
        Assert.True(approval.NeedsRecovery);
        Assert.DoesNotContain(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ViewModel_ReloadedPendingRunObservesRemoteExecution()
    {
        var remoteDecision = false;
        var remoteReads = 0;
        var pending = new RunRecoveryResponseDto
        {
            RunId = "run",
            ConversationId = "chat",
            Status = "running",
            StatusDetail = "waiting_for_approval",
            LatestSequence = 2,
            PendingApproval = new PendingRunApprovalDto
            {
                ApprovalRequestId = "request"
            },
            PartialMessage = new RunRecoveryPartialMessageDto
            {
                ContentItems = [Tool("requires_approval")]
            },
        };
        var fixture = new Fixture(_ => Task.FromResult(!remoteDecision ? Response(JsonSerializer.Serialize(pending)) : ++remoteReads == 1 ? Response(RecoveryWithTools("executing")) : Unavailable()));
        await fixture.Service.ContinueRunStreamAsync("run", "chat");

        var previous = Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>());
        fixture.Conversations.Messages.Add(StoredToolMessage(Tool("requires_approval")));
        await fixture.Page.LoadMessages();

        var reloaded = Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>());

        Assert.NotSame(previous, reloaded);
        Assert.True(reloaded.CanSubmitDecision);
        remoteDecision = true;
        await ObserveOnceAsync(fixture.Page, reloaded);

        Assert.Equal("Running", Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content)).ToolStatusLabel);
        Assert.False(reloaded.CanSubmitDecision);
        Assert.True(reloaded.NeedsRecovery);
        Assert.DoesNotContain(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ViewModel_AutomaticObservationFailureExposesRecoveryWithoutLeavingActionableCard()
    {
        var fixture = new Fixture(_ => Task.FromResult(Unavailable()));
        var approval = fixture.PublishApproval();
        var unavailable = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        approval.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(approval.NeedsRecovery) && approval.NeedsRecovery)
                unavailable.TrySetResult();
        };

        try
        {
            await unavailable.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(approval.IsPending);
            Assert.False(approval.CanSubmitDecision);
            Assert.True(approval.RecoverCommand.CanExecute(null));
            Assert.Single(fixture.Requests);
        }
        finally
        {
            fixture.Page.IsActiveViewModel = false;
        }
    }

    private static Task ObserveOnceAsync(ChatPageViewModel page, ToolApprovalMessageViewModel approval)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var version = (int)typeof(ChatPageViewModel).GetField("_approvalContextVersion", flags)!.GetValue(page)!;
        var cancellation = (CancellationTokenSource)typeof(ChatPageViewModel).GetField("_approvalContextCts", flags)!.GetValue(page)!;

        return (Task)typeof(ChatPageViewModel).GetMethod("ObservePendingApprovalOnceAsync", flags)!.Invoke(page, [approval, version, cancellation.Token])!;
    }

    [Fact]
    public async Task ViewModel_TwoApprovedCheckpointsInSameRunKeepOriginalToolsAndResolveBothCards()
    {
        const string secondRequest = "4070658e-35d0-43f0-8d29-75194c2f6674";
        var decisions = 0;
        MessageContentItem Start(string status) => new()
        {
            Type = "tool_invocation",
            ToolInvocationId = "start-tool",
            ContentItemId = "start-content",
            FunctionName = "connected_device_start_stream",
            Status = status,
            DisplayResult = status == "completed" ? JsonSerializer.SerializeToElement(new { sessionId = "test-session" }) : null,
        };
        MessageContentItem Frame(string status) => new()
        {
            Type = "tool_invocation",
            ToolInvocationId = "frame-tool",
            ContentItemId = "frame-content",
            FunctionName = "connected_device_capture_stream_frame",
            Status = status,
        };

        var fixture = new Fixture(request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                decisions++;

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent("{}") });
            }

            if (request.RequestUri!.AbsolutePath.EndsWith("recovery", StringComparison.Ordinal))
                return Task.FromResult(Response(JsonSerializer.Serialize(new RunRecoveryResponseDto { RunId = "run", ConversationId = "chat", Status = "running", LatestSequence = decisions == 1 ? 10 : 14, StatusDetail = decisions == 1 ? "waiting_for_approval" : null, PendingApproval = decisions == 1 ? new PendingRunApprovalDto { ApprovalRequestId = secondRequest, GatedToolCalls = [new() { ProviderCallId = "frame-tool", ToolName = "connected_device_capture_stream_frame" }] } : null, PartialMessage = new RunRecoveryPartialMessageDto { ContentItems = [Start("completed"), Frame(decisions == 1 ? "requires_approval" : "executing")] }, })));

            if (request.RequestUri.AbsolutePath.EndsWith("events", StringComparison.Ordinal))
                return Task.FromResult(Response("id: 17\nevent: run.completed\ndata: {}\n\n"));

            return Task.FromResult(Response(JsonSerializer.Serialize(new RunResultResponseDto { RunId = "run", Status = "completed", Message = new ChatMessageDto { Role = "assistant", Content = [Start("completed"), Frame("completed"), new MessageContentItem { Type = "text", ContentItemId = "final", Text = "Started once and captured one frame." }], }, })));
        });
        var originalStart = Start("requires_approval");
        fixture.Publish(originalStart, 2);

        var originalMessage = Assert.Single(fixture.Page.Messages);
        var first = fixture.PublishApproval();
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(first.ApproveCommand).ExecuteAsync(null);

        var second = Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>(), card => card.IsPending);
        var originalFrame = Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content), item => item.ToolInvocationId == "frame-tool");

        Assert.Equal(secondRequest, second.Approval.ApprovalRequestId);
        Assert.False(fixture.Page.IsTyping);
        Assert.Same(fixture.Page.SendMessageCommand, fixture.Page.CurrentCommand);
        Assert.False(first.IsDecisionInFlight);
        Assert.False(first.CanSubmitDecision);
        Assert.False(first.IsTimelineVisible);
        Assert.False(first.ShowApprovalForm);
        Assert.DoesNotContain(first, fixture.Page.TimelineMessages);
        Assert.True(second.CanSubmitDecision);
        Assert.True(second.ShowApprovalForm);
        Assert.True(second.IsTimelineVisible);
        Assert.Contains(second, fixture.Page.TimelineMessages);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(second.ApproveCommand).ExecuteAsync(null);

        Assert.Equal(2, decisions);
        Assert.Same(originalMessage, fixture.Page.Messages[0]);
        Assert.Same(originalStart, Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content), item => item.ToolInvocationId == "start-tool"));
        Assert.Same(originalFrame, Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content), item => item.ToolInvocationId == "frame-tool"));
        Assert.Equal("completed", originalStart.Status);
        Assert.Equal("test-session", originalStart.DisplayResult?.GetProperty("sessionId").GetString());
        Assert.Equal("completed", originalFrame.Status);
        Assert.Equal("Started once and captured one frame.", Assert.Single(fixture.Page.Messages.SelectMany(message => message.Content), item => item.Type == "text").Text);
        Assert.All(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>(), card =>
        {
            Assert.Equal("approved", card.Approval.Status);
            Assert.False(card.IsDecisionInFlight);
            Assert.False(card.IsPending);
            Assert.False(card.CanSubmitDecision);
            Assert.False(card.NeedsRecovery);
            Assert.False(card.ShowApprovalForm);
            Assert.False(card.IsTimelineVisible);
        });
        Assert.False(fixture.Page.IsTyping);
        Assert.DoesNotContain(fixture.Page.TimelineMessages, message => message is ToolApprovalMessageViewModel);
        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post && request.Uri.EndsWith("/request/approve", StringComparison.Ordinal));
        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post && request.Uri.EndsWith($"/{secondRequest}/approve", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ViewModel_AckHidesFullFormBeforeRecoveryAndFailureRestoresOnlyCompactNotice(bool reject)
    {
        var recovering = new TaskCompletionSource<HttpResponseMessage>();
        var fixture = new Fixture(request => request.Method == HttpMethod.Post ? Task.FromResult(Response("{}")) : recovering.Task);
        fixture.Publish(Tool("requires_approval"), 1);

        var approval = fixture.PublishApproval();
        var changes = new List<string?>();
        approval.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        var decision = Assert.IsAssignableFrom<IAsyncRelayCommand>(reject ? approval.RejectCommand : approval.ApproveCommand).ExecuteAsync(null);

        Assert.False(approval.ShowApprovalForm);
        Assert.False(approval.IsTimelineVisible);
        Assert.False(approval.NeedsRecovery);
        Assert.False(approval.CanSubmitDecision);
        Assert.DoesNotContain(approval, fixture.Page.TimelineMessages);
        Assert.Contains(nameof(approval.IsTimelineVisible), changes);
        Assert.Equal(reject ? "Rejected" : "Approved", fixture.Page.Messages[0].Content[0].ToolStatusLabel);
        recovering.SetResult(Unavailable());
        await decision;

        Assert.False(approval.ShowApprovalForm);
        Assert.True(approval.IsTimelineVisible);
        Assert.True(approval.NeedsRecovery);
        Assert.Equal("Decision recorded. Run updates unavailable.", approval.RecoveryNoticeText);
        Assert.Contains(approval, fixture.Page.TimelineMessages);
        await fixture.Page.LoadMessages();

        var restored = Assert.Single(fixture.Page.Messages.OfType<ToolApprovalMessageViewModel>());

        Assert.False(restored.ShowApprovalForm);
        Assert.True(restored.IsTimelineVisible);
        Assert.True(restored.NeedsRecovery);
        Assert.False(restored.CanSubmitDecision);
        Assert.Contains(restored, fixture.Page.TimelineMessages);
        Assert.Single(fixture.Requests, request => request.Method == HttpMethod.Post);
    }

    [Fact]
    public void ApprovalPresentation_RecoveryDoesNotExposeFormUntilVerifiedPendingAndNeverAfterResolution()
    {
        var approval = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { ApprovalRequestId = "request" }, 2);

        Assert.True(new ChatMessageViewModel().IsTimelineVisible);
        Assert.True(approval.ShowApprovalForm);
        approval.MarkRecoveryRequired("Unconfirmed submission");

        Assert.False(approval.ShowApprovalForm);
        Assert.True(approval.IsTimelineVisible);
        Assert.Equal("Approval status unavailable.", approval.RecoveryNoticeText);
        approval.MarkPendingRecovered();

        Assert.True(approval.ShowApprovalForm);
        approval.MarkDecisionResolved();

        Assert.False(approval.IsTimelineVisible);
        approval.MarkPendingRecovered();

        Assert.False(approval.ShowApprovalForm);
        Assert.False(approval.IsTimelineVisible);
    }

    [Fact]
    public void VoiceDeskLinksRouteThroughTheirHostSoActivityCanCloseBeforeTheNextDialog()
    {
        var views = Path.Combine(Path.GetDirectoryName(GetChatPageXamlPath())!, "..");
        var activity = XDocument.Load(Path.Combine(views, "Dialogs", "VoiceActivityDialog.xaml"));
        var panel = XDocument.Load(Path.Combine(views, "Controls", "Voice", "LiveVoicePanel.xaml"));

        static string? ReviewHandler(XDocument document)
        {
            var content = Assert.Single(document.Descendants(), element => element.Name.LocalName == "VoiceTaskContent");
            return (string?)content.Attribute("DeskReviewRequested");
        }

        Assert.Equal("RequestDesk", ReviewHandler(activity));
        Assert.Equal("OpenDesk", ReviewHandler(panel));
    }

    [Fact]
    public void ApprovalTemplate_UsesVisibleTimelineWithoutGlobalSpacingChangesAndRecoveryHasNoFormControls()
    {
        var document = XDocument.Load(GetChatPageXamlPath());
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var template = document.Descendants().Single(element => (string?)element.Attribute(xaml + "Key") == "ToolApprovalMessageTemplate");
        var form = template.Descendants().Single(element => (string?)element.Attribute(xaml + "Name") == "PendingApprovalForm");

        Assert.Contains("ShowApprovalForm", (string?)form.Attribute("Visibility"));

        var notice = template.Descendants().Single(element => (string?)element.Attribute(xaml + "Name") == "ApprovalRecoveryNotice");

        Assert.Contains("NeedsRecovery", (string?)notice.Attribute("Visibility"));
        Assert.DoesNotContain(notice.Descendants(), element => element.Name.LocalName is "ItemsControl" or "Expander" or "Button");
        Assert.Contains(notice.Descendants(), element => element.Name.LocalName == "HyperlinkButton" && (string?)element.Attribute("Command") == "{x:Bind RecoverCommand}");
        Assert.DoesNotContain(notice.Descendants().Attributes(), attribute => attribute.Value.Contains("ApproveCommand", StringComparison.Ordinal) || attribute.Value.Contains("RejectCommand", StringComparison.Ordinal) || attribute.Value.Contains("GatedToolCalls", StringComparison.Ordinal));

        var chatList = document.Descendants().Single(element => (string?)element.Attribute(xaml + "Name") == "ChatListView");

        Assert.Equal("{x:Bind ChatViewModel.TimelineMessages, Mode=OneWay}", (string?)chatList.Attribute("ItemsSource"));

        var containerStyle = chatList.Descendants().Single(element => element.Name.LocalName == "Style" && (string?)element.Attribute("TargetType") == "ListViewItem");

        Assert.DoesNotContain(containerStyle.Elements(), element => (string?)element.Attribute("Property") is "Margin" or "Padding" or "MinHeight" or "Height" or "Visibility");
    }

    [Fact]
    public void Timeline_AcknowledgedItemIsRemovedFromListSourceBetweenNormalRowsAndNextApprovalIsPreserved()
    {
        var fixture = new Fixture();
        var before = new ChatMessageViewModel
        {
            Role = "assistant"
        };
        var first = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { ApprovalRequestId = "first" }, 2);
        var after = new ChatMessageViewModel
        {
            Role = "assistant"
        };
        var second = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { ApprovalRequestId = "second" }, 10);
        fixture.Page.Messages = [before, first, after, second];

        var changes = new List<NotifyCollectionChangedEventArgs>();
        ((INotifyCollectionChanged)fixture.Page.TimelineMessages).CollectionChanged += (_, args) => changes.Add(args);
        first.MarkDecisionRecorded("approved");

        Assert.Equal(new ChatMessageViewModel[] { before, after, second }, fixture.Page.TimelineMessages);
        Assert.Equal(new ChatMessageViewModel[] { before, first, after, second }, fixture.Page.Messages);

        var removal = Assert.Single(changes);

        Assert.Equal(NotifyCollectionChangedAction.Remove, removal.Action);
        Assert.Same(first, Assert.Single(removal.OldItems!.Cast<ChatMessageViewModel>()));
        Assert.True(second.ShowApprovalForm);
        second.MarkDecisionRecorded("approved");

        Assert.Equal(new ChatMessageViewModel[] { before, after }, fixture.Page.TimelineMessages);
        Assert.Equal(2, changes.Count);
        Assert.All(changes, change => Assert.Equal(NotifyCollectionChangedAction.Remove, change.Action));
    }

    [Fact]
    public void Timeline_RecoveryNoticeReinsertsAtOriginalPositionThenLeavesNoItemWhenResolved()
    {
        var fixture = new Fixture();
        var before = new ChatMessageViewModel();
        var approval = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { ApprovalRequestId = "request" }, 2);
        var after = new ChatMessageViewModel();
        fixture.Page.Messages = [before, approval, after];
        approval.MarkDecisionRecorded("approved");

        Assert.Equal(new[] { before, after }, fixture.Page.TimelineMessages);
        approval.MarkRecoveryRequired("offline");

        Assert.Equal(new ChatMessageViewModel[] { before, approval, after }, fixture.Page.TimelineMessages);
        Assert.False(approval.ShowApprovalForm);
        approval.MarkDecisionResolved();

        Assert.Equal(new[] { before, after }, fixture.Page.TimelineMessages);
    }

    [Fact]
    public void Timeline_SourceMoveReplaceAndReloadKeepVisibleOrderingAndDetachOldApprovals()
    {
        var fixture = new Fixture();
        var first = new ChatMessageViewModel();
        var second = new ChatMessageViewModel();
        var approval = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { ApprovalRequestId = "request" }, 2);
        fixture.Page.Messages = [first, approval, second];
        approval.MarkDecisionRecorded("approved");

        var timeline = fixture.Page.TimelineMessages;
        fixture.Page.Messages.Move(2, 0);

        Assert.Equal(new[] { second, first }, timeline);

        var replacement = new ChatMessageViewModel();
        fixture.Page.Messages[1] = replacement;

        Assert.Equal(new[] { second, replacement }, timeline);
        fixture.Page.Messages = new ObservableCollection<ChatMessageViewModel>
        {
            first
        };

        Assert.Same(timeline, fixture.Page.TimelineMessages);
        approval.MarkRecoveryRequired("stale callback");

        Assert.Same(first, Assert.Single(timeline));
        fixture.Page.Messages.Clear();

        Assert.Empty(timeline);
    }

    [Fact]
    public void Timeline_DisposeDetachesSourceAndApprovalVisibilitySubscriptions()
    {
        var fixture = new Fixture();
        var before = new ChatMessageViewModel();
        var approval = new ToolApprovalMessageViewModel("run", new PendingRunApprovalDto { ApprovalRequestId = "request" }, 2);
        var after = new ChatMessageViewModel();
        fixture.Page.Messages = [before, approval, after];

        var source = fixture.Page.Messages;
        var timeline = fixture.Page.TimelineMessages;
        var changes = 0;
        ((INotifyCollectionChanged)timeline).CollectionChanged += (_, _) => changes++;
        fixture.Page.Dispose();
        approval.MarkDecisionRecorded("approved");
        source.Move(2, 0);
        source.Clear();
        fixture.Page.Dispose();

        Assert.Equal(0, changes);
        Assert.Equal(new ChatMessageViewModel[] { before, approval, after }, timeline);
    }

    [Fact]
    public void HiddenTechnicalCardsOwnNoResidualSpacingAndKeepIndependentImageAndApprovalContent()
    {
        var document = XDocument.Load(GetChatPageXamlPath());
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var template = document.Descendants().Single(element => (string?)element.Attribute(xaml + "Key") == "ToolInvocationContentTemplate");
        var root = Assert.Single(template.Elements());

        Assert.Null(root.Attribute("Margin"));

        var header = root.Elements().Single(element => element.Name.LocalName == "Expander");

        Assert.Equal("0,0,0,6", (string?)header.Attribute("Margin"));
        Assert.Equal("{ThemeResource ControlStrokeColorDefaultBrush}", (string?)header.Attribute("BorderBrush"));
        Assert.Equal("ToolHeaderLoaded", (string?)header.Attribute("Loaded"));

        var independentContent = root.Elements().Where(element => element != header).ToArray();

        Assert.Equal(8, independentContent.Length);
        var desk = Assert.Single(independentContent, element => (string?)element.Attribute("Content") == "Review in Desk");
        Assert.Contains("DeskReviewId", (string?)desk.Attribute("Visibility"));
        Assert.Equal("{Binding DeskReviewId}", (string?)desk.Attribute("Tag"));
        Assert.Contains(independentContent, element => ((string?)element.Attribute("Visibility"))?.Contains("HasToolMusic", StringComparison.Ordinal) == true);
        Assert.Contains(independentContent, element => ((string?)element.Attribute("Visibility"))?.Contains("IsMusicToolRunning", StringComparison.Ordinal) == true);
        Assert.Contains(independentContent, element => ((string?)element.Attribute("Visibility"))?.Contains("HasToolVideos", StringComparison.Ordinal) == true);
        Assert.Contains(independentContent, element => ((string?)element.Attribute("Visibility"))?.Contains("IsVideoToolRunning", StringComparison.Ordinal) == true);
        Assert.All(independentContent, element => Assert.Equal("0,2,0,6", (string?)element.Attribute("Margin")));
        Assert.Contains(independentContent, element => ((string?)element.Attribute("Visibility"))?.Contains("HasToolImages", StringComparison.Ordinal) == true);
        Assert.Contains(independentContent, element => ((string?)element.Attribute("Visibility"))?.Contains("IsImageToolRunning", StringComparison.Ordinal) == true);
        Assert.Contains(independentContent, element => ((string?)element.Attribute("Visibility"))?.Contains("HasPendingApprovalPending", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void LateBoundMediaSourcesDoNotReportFailureBeforeAPlaybackEvent()
    {
        // Static native-handler contract; the native XAML build remains a separate gate.
        var source = File.ReadAllText(GetChatPageXamlPath() + ".cs");
        var handlerStart = source.IndexOf("private void ChatMediaPlayerLoaded", StringComparison.Ordinal);
        var handlerEnd = source.IndexOf("private void ChatMediaPlayerUnloaded", handlerStart, StringComparison.Ordinal);
        var handler = source[handlerStart..handlerEnd];

        Assert.Contains("MediaFailed += failedHandler", handler);
        Assert.Contains("MediaOpened += openedHandler", handler);
        Assert.DoesNotContain("element.Source == null", handler);

        var readiness = handler[handler.IndexOf("// A cached source", StringComparison.Ordinal)..];

        Assert.Contains("?.Complete()", readiness);
        Assert.DoesNotContain("?.Fail()", readiness);
    }

    [Fact]
    public void SavedUserImagesUseAuthenticatedMediaAndLocalUploadsKeepTheirOriginalRenderer()
    {
        var document = XDocument.Load(GetChatPageXamlPath());
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var saved = document.Descendants().Single(node => (string?)node.Attribute(x + "Name") == "SavedUserImage");
        Assert.Equal("SavedImageView", saved.Name.LocalName);
        Assert.Contains("HasSavedImage", (string?)saved.Attribute(x + "Load"));
        var local = document.Descendants().Single(node => (string?)node.Attribute(x + "Name") == "LocalUserImage");
        Assert.Contains("InvertBooleanConverter", (string?)local.Attribute(x + "Load"));
        Assert.Contains(local.Descendants(), node => node.Name.LocalName == "Image" && (string?)node.Attribute("Source") == "{Binding ImageDeliveryUri}");
    }

    [Fact]
    public void NavigationCapabilityResultsAndFailuresAreGuardedAfterAwait()
    {
        var source = File.ReadAllText(GetChatPageXamlPath() + ".cs");
        var start = source.IndexOf("private async Task InitializeChatPageAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "Chat initialization handler was not found.");
        var end = source.IndexOf("switch (_navigationParameter)", start, StringComparison.Ordinal);
        Assert.True(end > start, "Chat navigation dispatch was not found after initialization.");
        var handler = source[start..end];

        foreach (var awaitedCall in new[] { "await ChatViewModel.RefreshModelCapabilitiesAsync();", "GetEditingCapabilitiesAsync();" })
        {
            var call = handler.IndexOf(awaitedCall, StringComparison.Ordinal);
            Assert.True(call >= 0, $"Capability request was not found: {awaitedCall}");
            Assert.StartsWith("if (!ChatViewModel.IsActiveViewModel) return;", handler[(call + awaitedCall.Length)..].TrimStart());
        }

        var failure = handler[handler.IndexOf("catch (Exception)", StringComparison.Ordinal)..];
        Assert.Contains("if (!ChatViewModel.IsActiveViewModel) return;", failure);
        Assert.Contains("ChatViewModel.ApplyImageCapabilities(null, failed: true);", failure);
        Assert.True(failure.IndexOf("if (!ChatViewModel.IsActiveViewModel) return;", StringComparison.Ordinal)
            < failure.IndexOf("ChatViewModel.ApplyImageCapabilities(null, failed: true);", StringComparison.Ordinal));

        var dialog = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(GetChatPageXamlPath())!, "..", "Dialogs", "ImageToolsDialog.xaml.cs")));

        Assert.Contains("finally { LoadingProgress.Visibility = Visibility.Collapsed; }", dialog);
        Assert.Contains("DiscoveryNotice.Severity = ViewModel.HasLoadError ? InfoBarSeverity.Error : InfoBarSeverity.Informational;", dialog);
    }

    [Fact]
    public void RecycledOrUnloadedMediaEventsCannotSetAnotherItemsLoadingStatus()
    {
        var source = File.ReadAllText(GetChatPageXamlPath() + ".cs");
        var start = source.IndexOf("private async void ChatImageDeliveryFailed", StringComparison.Ordinal);
        var end = source.IndexOf("private static MediaLoadingIndicator?", start, StringComparison.Ordinal);
        var imageHandlers = source[start..end];

        Assert.DoesNotContain("else FindLoadingIndicator", imageHandlers);
        Assert.Equal(2, imageHandlers.Split("IsLoaded: true", StringSplitOptions.None).Length - 1);

        var opened = imageHandlers[imageHandlers.IndexOf("private void ChatImageDeliveryOpened", StringComparison.Ordinal)..];

        Assert.True(opened.IndexOf("DataContext: MessageContentItem", StringComparison.Ordinal) < opened.IndexOf("?.Complete()", StringComparison.Ordinal));
        start = source.IndexOf("TypedEventHandler<MediaPlayer, MediaPlayerFailedEventArgs> failedHandler", StringComparison.Ordinal);
        end = source.IndexOf("_mediaDeliveryHandlers[element] =", start, StringComparison.Ordinal);

        var playerHandlers = source[start..end];

        Assert.DoesNotContain("else FindLoadingIndicator", playerHandlers);
        Assert.Equal(2, playerHandlers.Split("ReferenceEquals(player.Source, source)", StringSplitOptions.None).Length - 1);
        Assert.Equal(2, playerHandlers.Split("element.IsLoaded && ReferenceEquals(element.MediaPlayer, player)", StringSplitOptions.None).Length - 1);
        opened = playerHandlers[playerHandlers.IndexOf("openedHandler =", StringComparison.Ordinal)..];

        Assert.True(opened.IndexOf("currentItem.Type == currentExpectedType", StringComparison.Ordinal) < opened.IndexOf("?.Complete()", StringComparison.Ordinal));
    }

    [Fact]
    public void MediaRetryShowsLoadingAndRecyclingResetsOnlyDifferentIdentities()
    {
        var source = File.ReadAllText(GetChatPageXamlPath() + ".cs");
        var start = source.IndexOf("private async System.Threading.Tasks.Task RetryMediaDeliveryAsync", StringComparison.Ordinal);
        var handler = source[start..source.IndexOf("private void ChatImageDeliveryOpened", start, StringComparison.Ordinal)];

        Assert.True(handler.IndexOf("indicator?.Start()", StringComparison.Ordinal) < handler.IndexOf("await ChatViewModel", StringComparison.Ordinal));
        Assert.Contains("ReferenceEquals(element.DataContext, item) && !refreshed", handler);
        Assert.Contains("RetryMediaDeliveryAsync(element, currentItem)", source);

        var indicator = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(GetChatPageXamlPath())!, "..", "..", "Controls", "MediaLoadingIndicator.xaml.cs")));

        Assert.Contains("DataContextChanged +=", indicator);
        Assert.Contains("if (Equals(_boundIdentity, identity)) return;", indicator);
        Assert.Contains("MediaPresentationIdentity.Resolve(args.NewValue)", indicator);
        Assert.Contains("foreach (var header in _toolHeaders.ToArray())", source);
    }

    [Fact]
    public void RecycledSavedImageWithoutIdentityClearsAllPreviewStateBeforeCacheReuse()
    {
        var source = File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(GetChatPageXamlPath())!, "..", "..", "Controls", "SavedImageView.cs")));
        var loadStart = source.IndexOf("private async Task LoadAsync()", StringComparison.Ordinal);
        var load = source[loadStart..source.IndexOf("private void ResetPreview()", loadStart, StringComparison.Ordinal)];

        Assert.Contains("Media?.Type != \"image\" || string.IsNullOrWhiteSpace(identity)", load);
        Assert.True(load.IndexOf("ResetPreview();", StringComparison.Ordinal) < load.IndexOf("if (_identity == identity", StringComparison.Ordinal));

        var resetStart = source.IndexOf("private void ResetPreview()", StringComparison.Ordinal);
        var reset = source[resetStart..source.IndexOf("private void ShowUnavailable()", resetStart, StringComparison.Ordinal)];

        Assert.Contains("_loading?.Cancel();", reset);
        Assert.Contains("_loading = null;", reset);
        Assert.Contains("_exportCancellation?.Cancel();", reset);
        Assert.Contains("_identity = null;", reset);
        Assert.Contains("_image.Source = null;", reset);
        Assert.Contains("_metadata.Text = _status.Text = string.Empty;", reset);
        Assert.Contains("_edit.IsEnabled = _save.IsEnabled = false;", reset);
        Assert.Contains("_actions.Visibility = _metadata.Visibility = _status.Visibility = Visibility.Collapsed;", reset);
        Assert.Contains("_preview.Visibility = _loadingPlaceholder.Visibility = Visibility.Collapsed;", reset);
        Assert.Contains("_progress.IsActive = false;", reset);
        Assert.Contains("nameof(MessageContentItem.Url) or nameof(MessageContentItem.Type)", source);
    }

    private static string GetChatPageXamlPath([System.Runtime.CompilerServices.CallerFilePath] string sourcePath = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(sourcePath)!, "..", "..", "GaiaDesktop.WinUI", "Views", "Pages", "ChatPage.xaml"));

    private static string RecoveryWithTools(string status) => JsonSerializer.Serialize(new RunRecoveryResponseDto { RunId = "run", ConversationId = "chat", Status = "running", LatestSequence = 4, PartialMessage = new RunRecoveryPartialMessageDto { ContentItems = [Tool(status)] }, });

    [Fact]
    public async Task ViewModel_UncertainButCompletedRunStaysResolvedAcrossReplay()
    {
        var fixture = new Fixture(request => request.Method == HttpMethod.Post ? throw new HttpRequestException("lost acknowledgement") : Task.FromResult(Response(request.RequestUri!.AbsolutePath.EndsWith("recovery", StringComparison.Ordinal) ? Recovery("completed") : "{\"runId\":\"run\",\"status\":\"completed\"}")));
        var approval = fixture.PublishApproval();
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(approval.ApproveCommand).ExecuteAsync(null);

        Assert.False(approval.IsPending);
        fixture.Page.Messages.Clear();

        var replay = fixture.PublishApproval();

        Assert.False(replay.CanSubmitDecision);
        Assert.Equal(RunApprovalSubmissionState.Resolved, fixture.Service.GetApprovalSubmissionState("run", "request"));
    }

    [Fact]
    public async Task NativeVoiceApproval_RejectsRemovedAndNonpendingCards()
    {
        var fixture = new Fixture();
        var session = new VoiceSession();
        typeof(ChatPageViewModel).GetField("_realtimeVoiceSession", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fixture.Page, session);

        var item = Tool("requires_approval");
        item.PendingApproval = new PendingRunApprovalDto
        {
            ApprovalRequestId = "voice-request"
        };
        await fixture.Page.RejectRealtimeToolApprovalCommand.ExecuteAsync(item);
        fixture.Page.Messages.Add(new ChatMessageViewModel { Content = [item] });
        item.Status = "executing";
        await fixture.Page.RejectRealtimeToolApprovalCommand.ExecuteAsync(item);

        Assert.Empty(session.Decisions);
        Assert.Empty(fixture.Requests);
    }

    private static MessageContentItem Tool(string status) => new()
    {
        Type = "tool_invocation",
        ToolInvocationId = "tool",
        ContentItemId = "content",
        FunctionName = "device_action",
        Status = status,
    };

    private static string Recovery(
        string status,
        bool pending = false,
        string runId = "run",
        string chatId = "chat",
        int latestSequence = 2) => JsonSerializer.Serialize(new RunRecoveryResponseDto { RunId = runId, ConversationId = chatId, Status = status, LatestSequence = latestSequence, StatusDetail = pending ? "waiting_for_approval" : null, PendingApproval = pending ? new PendingRunApprovalDto { ApprovalRequestId = "request", GatedToolCalls = [new() { ProviderCallId = "tool", ToolName = "device_action" }] } : null, });

    private static HttpResponseMessage Response(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body)
    };

    private sealed class InterruptedResponseStream : MemoryStream
    {
        public InterruptedResponseStream(string deliveredEvents = "") : base(System.Text.Encoding.UTF8.GetBytes(deliveredEvents))
        {
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => Position < Length ? base.ReadAsync(buffer, cancellationToken) : ValueTask.FromException<int>(new IOException("The HTTP event response ended unexpectedly."));
    }

    [Fact]
    public async Task RunStatusStreamErrorSignalsTerminalStateWithoutTimingRead()
    {
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.AbsolutePath.EndsWith("/recovery", StringComparison.Ordinal)
            ? """{"runId":"run","conversationId":"chat","status":"running","latestSequence":1}"""
            : "id: 2\nevent: error\ndata: {\"message\":\"Fixture failure\"}\n\n")));
        using var page = fixture.Page;
        var updates = new List<RunMetadataUpdate>();
        fixture.Service.RunMetadataChanged += (_, update) => updates.Add(update);

        await fixture.Service.ContinueRunStreamAsync("run", "chat");

        Assert.True(updates.First().IsRecoverySnapshot);
        Assert.False(updates.Last().IsRecoverySnapshot);
        Assert.Equal("failed", updates.Last().Run.Status);
        Assert.Equal(2, fixture.Requests.Count);
        Assert.All(fixture.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Fact]
    public void QueuedRunAppearsAfterItsTriggerUntilTheAssistantReplyArrives()
    {
        const string run = """{"id":"run","conversationId":"chat","triggerMessageId":"first","status":"queued"}""";
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.Query.Contains("conversationId")
            ? "{\"runs\":[" + run + "]}" : """{"id":"run","conversationId":"chat","status":"queued"}""")));
        using var page = fixture.Page;
        var first = new ChatMessageViewModel { Id = "first", Role = "user" };
        var later = new ChatMessageViewModel { Id = "later", Role = "user" };
        page.Messages = [first, later];
        page.IsRunStatusViewVisible = true;

        Assert.Collection(page.TimelineMessages,
            item => Assert.Same(first, item),
            item => { Assert.False(item.HasMessageBody); Assert.Equal("run", item.RunStatus?.RunId); },
            item => Assert.Same(later, item));

        var reply = new ChatMessageViewModel { Role = "assistant", SourceRunId = "run" };
        page.Messages.Insert(1, reply);
        Assert.Collection(page.TimelineMessages, item => Assert.Same(first, item),
            item => Assert.Same(reply, item), item => Assert.Same(later, item));
        Assert.Equal("run", reply.RunStatus?.RunId);
    }

    [Fact]
    public void RunStatusPreferenceDefaultsOnAndTurningItOffPreservesStopAndApprovalControls()
    {
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.Query.Contains("conversationId", StringComparison.Ordinal)
            ? """{"runs":[{"id":"run","conversationId":"chat","status":"running","statusDetail":"waiting_for_approval","createdAt":"2026-10-21T12:00:00Z"}]}"""
            : """{"id":"run","conversationId":"chat","status":"running","createdAt":"2026-10-21T12:00:00Z"}""")));
        fixture.Page.Dispose();
        using var page = fixture.CreatePage(fixture.Settings);
        var tool = new MessageContentItem { Type = "tool_invocation", Status = "requires_approval", ToolInvocationId = "tool" };
        var first = new ChatMessageViewModel { Role = "assistant", SourceRunId = "run", Content = [tool] };
        var approval = new ToolApprovalMessageViewModel("run", new() { ApprovalRequestId = "request" }, 1);
        approval.ConfigureActions((_, _) => Task.CompletedTask, _ => { });
        page.Messages = [first, approval];
        page.IsTyping = true;
        page.IsRunStatusViewVisible = true;
        Assert.NotNull(first.RunStatus);
        Assert.Null(approval.RunStatus);
        fixture.Settings.Set(GaiaDesktop.Shared.Models.Settings.UserSettings.ShowRunStatusAndDuration, false);
        Assert.Null(first.RunStatus);
        Assert.DoesNotContain(page.TimelineMessages, row => !row.HasMessageBody);
        Assert.Equal(2, page.Messages.Count);
        Assert.Same(tool, first.Content.Single());
        Assert.True(approval.CanSubmitDecision);
        Assert.Same(page.StopGeneratingResponseCommand, page.CurrentCommand);
        fixture.Settings.Set(GaiaDesktop.Shared.Models.Settings.UserSettings.ShowRunStatusAndDuration, true);
        Assert.NotNull(first.RunStatus);
        Assert.Null(approval.RunStatus);
    }

    [Fact]
    public void RunStatusClockStopsOnHiddenNavigationAndDisposeAndHistoryHydratesOnce()
    {
        var fixture = new Fixture(request => Task.FromResult(Response(request.RequestUri!.Query.Contains("conversationId", StringComparison.Ordinal)
            ? """{"runs":[{"id":"run","conversationId":"chat","status":"running","createdAt":"2026-10-21T12:00:00Z"}]}"""
            : """{"id":"run","conversationId":"chat","status":"running","createdAt":"2026-10-21T12:00:00Z"}""")));
        using var page = fixture.Page;
        page.Messages = [new() { Role = "assistant", SourceRunId = "run" }];
        page.IsRunStatusViewVisible = true;
        var clockField = typeof(ChatPageViewModel).GetField("_runStatusClock", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var clock = Assert.IsType<CancellationTokenSource>(clockField.GetValue(page));
        var token = clock.Token;
        page.IsRunStatusViewVisible = false;
        Assert.True(token.IsCancellationRequested);
        Assert.Null(clockField.GetValue(page));
        page.IsRunStatusViewVisible = true;
        Assert.IsType<CancellationTokenSource>(clockField.GetValue(page));
        Assert.Single(fixture.Requests, request => new Uri(request.Uri).Query.Contains("conversationId", StringComparison.Ordinal));
        page.IsActiveViewModel = false;
        Assert.Null(clockField.GetValue(page));
        page.CurrentConversation = new() { Id = "other-chat" };
        Assert.All(page.Messages, message => Assert.Null(message.RunStatus));
        page.Dispose();
        Assert.Null(clockField.GetValue(page));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedChatContentUsesTypedAudioAndHonorsTheEncodedBudgetBeforePosting(bool oversized)
    {
        var files = new AudioFiles(oversized);
        JsonElement? sent = null;
        var fixture = new Fixture(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            sent = body.RootElement.GetProperty("content").Clone();
            return Response("{}");
        }, files);
        var message = new DefaultChatRequest
        {
            ChatId = "chat",
            Settings = new DefaultChatSettings(),
            Messages = [new() { Role = "user", Content =
            [
                new() { Type = "audio", Url = "ms-appdata:///temp/recording.wav" },
                new() { Type = "video", Url = "ms-appdata:///temp/movie.mp4" },
            ] }],
        };
        try { await fixture.Service.SendMessageAsync(message); }
        catch (InvalidOperationException) { /* The test transport does not start a run. */ }
        if (oversized)
        {
            Assert.Empty(fixture.Requests);
            Assert.False(message.RunAccepted);
            return;
        }
        Assert.NotNull(sent);
        Assert.Equal("audio", sent.Value[0].GetProperty("type").GetString());
        Assert.Equal("data:audio/wav;base64,AQID", sent.Value[0].GetProperty("url").GetString());
        Assert.Equal("video", sent.Value[1].GetProperty("type").GetString());
        Assert.Equal("data:video/mp4;base64,BAUG", sent.Value[1].GetProperty("url").GetString());
        Assert.True(files.Limits[1] < files.Limits[0]);
    }

    [Theory]
    [InlineData(6, 6, 0, true)]
    [InlineData(6, 5, 0, false)]
    [InlineData(6, 6, -1, false)]
    [InlineData(7, 7, 100, false)]
    public async Task RunsEnforceTheSelectedModelsAttachmentLimitsBeforePosting(
        int videoCount, int maxVideos, int spareBytes, bool expectedToPost)
    {
        var limits = new ModelInputLimits
        {
            MaxAttachments = 7,
            MaxVideos = maxVideos,
            MaxInlineBytes = 6 * "data:video/mp4;base64,BAUG".Length + spareBytes,
        };
        var manager = new ModelManagerService(new ChatCatalog(limits));
        await manager.RefreshDynamicModelsAsync();
        var files = new AudioFiles(false);
        JsonElement? sent = null;

        var fixture = new Fixture(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            sent = body.RootElement.GetProperty("content").Clone();
            return Response("{}");
        }, files, manager);
        var content = Enumerable.Range(1, videoCount)
            .Select(index => new MessageContentItem { Type = "video", Url = $"ms-appdata:///temp/{index}.mp4" }).ToList();
        content.Add(new() { Type = "image", MediaId = "saved" });

        var request = new DefaultChatRequest
        {
            ChatId = "chat",
            Model = "selected",
            Settings = new DefaultChatSettings(),
            Messages = [new() { Role = "user", Content = content }],
        };

        // Valid requests reach the stub HTTP handler, which deliberately returns no run ID.
        var response = await fixture.Service.SendMessageAsync(request);
        Assert.NotNull(response.Failure);
        Assert.False(request.RunAccepted);
        if (!expectedToPost)
        {
            Assert.Empty(fixture.Requests);
            return;
        }

        Assert.Single(fixture.Requests);
        Assert.NotNull(sent);
        Assert.Equal(7, sent.Value.GetArrayLength());
        Assert.All(sent.Value.EnumerateArray().Take(6), item =>
            Assert.Equal("data:video/mp4;base64,BAUG", item.GetProperty("url").GetString()));
        Assert.Equal("saved", sent.Value[6].GetProperty("mediaId").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VideoRunsUploadBeforeCreatingAndOnlySendGaiaReferences(bool rejectUpload)
    {
        var manager = new ModelManagerService(new ChatCatalog(new ModelInputLimits
        {
            MaxVideoUploadBytes = 3,
            MaxInlineBytes = 2,
        }));
        await manager.RefreshDynamicModelsAsync();

        var files = new AudioFiles(false);
        var uploads = 0;
        using var http = new HttpClient(new Handler(req =>
        {
            uploads++;
            return Task.FromResult(Response(rejectUpload ? "{}" : """{"id":"saved-mp4","type":"video"}"""));
        }));
        var client = new MediaCreationClient(http, new Endpoint(), null!, null!);
        JsonElement? outgoing = null;
        var fixture = new Fixture(async req =>
        {
            using var body = JsonDocument.Parse(await req.Content!.ReadAsStringAsync());
            outgoing = body.RootElement.Clone();
            return Response("{}");
        }, files, manager, client);
        var options = new VideoUnderstandingOptions
        {
            Execution = "server", Review = "range", StartSeconds = 0.5, EndSeconds = 2.25,
        };
        var source = new MessageContentItem { Type = "video", Url = "ms-appdata:///temp/clip.mp4" };
        var request = new DefaultChatRequest
        {
            ChatId = "chat",
            Model = "selected",
            VideoUnderstanding = options,
            Settings = new DefaultChatSettings(),
            Messages = [new() { Role = "user", Content = [source] }],
        };

        await fixture.Service.SendMessageAsync(request);
        Assert.False(request.RunAccepted);
        Assert.Equal("ms-appdata:///temp/clip.mp4", source.Url);
        Assert.Empty(files.Limits);
        Assert.Equal(1, uploads);
        if (rejectUpload)
        {
            Assert.Empty(fixture.Requests);
            return;
        }

        Assert.NotNull(outgoing);
        Assert.Equal(options, outgoing.Value.GetProperty("videoUnderstanding").Deserialize<VideoUnderstandingOptions>());
        var content = Assert.Single(outgoing.Value.GetProperty("content").EnumerateArray());
        Assert.Equal("saved-mp4", content.GetProperty("mediaId").GetString());
        Assert.False(content.TryGetProperty("url", out _));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AudioAndVideoUseResumableUploadsAndFastModeRequiresCatalogSupport(bool supportsFast)
    {
        var manager = new ModelManagerService(new ChatCatalog(new ModelInputLimits
        {
            MaxVideoUploadBytes = 3,
            MaxAudioUploadBytes = 3,
            UploadPartBytes = 2,
            MaxInlineBytes = 1,
            AudioSegmentSeconds = 900,
        }, supportsFast));
        await manager.RefreshDynamicModelsAsync();

        var files = new AudioFiles(false);
        var types = new List<string>();
        var finalized = 0;
        using var http = new HttpClient(new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/complete", StringComparison.Ordinal))
                return Response(JsonSerializer.Serialize(new { id = "saved" + ++finalized, type = types.Last().Split('/')[0] }));

            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            types.Add(body.RootElement.GetProperty("mimeType").GetString()!);
            return Response("""{"uploadId":"resume","missingParts":[]}""");
        }));
        var client = new MediaCreationClient(http, new Endpoint(), null!, null!);
        JsonElement? outgoing = null;
        var fixture = new Fixture(async req =>
        {
            using var body = JsonDocument.Parse(await req.Content!.ReadAsStringAsync());
            outgoing = body.RootElement.Clone();
            return Response("{}");
        }, files, manager, client);
        var request = new DefaultChatRequest
        {
            ChatId = "chat",
            Model = "selected",
            AudioUnderstanding = new(0.25, 1.5),
            FastMode = true,
            Settings = new DefaultChatSettings(),
            Messages =
            [
                new()
                {
                    Role = "user",
                    Content =
                    [
                        new() { Type = "audio", Url = "ms-appdata:///temp/Recording.wav" },
                        new() { Type = "video", Url = "ms-appdata:///temp/video.mp4" },
                    ],
                },
            ],
        };

        await fixture.Service.SendMessageAsync(request);

        Assert.Empty(files.Limits);
        Assert.Equal(["audio/wav", "video/mp4"], types);
        Assert.Equal(2, finalized);
        Assert.NotNull(outgoing);
        var sent = outgoing.Value;
        Assert.Equal(supportsFast, sent.TryGetProperty("fastMode", out var fast));
        if (supportsFast) Assert.True(fast.GetBoolean());
        var range = sent.GetProperty("audioUnderstanding");
        Assert.Equal("range", range.GetProperty("review").GetString());
        Assert.Equal(0.25, range.GetProperty("startSeconds").GetDouble());
        Assert.Equal(1.5, range.GetProperty("endSeconds").GetDouble());
        var content = sent.GetProperty("content");
        Assert.Equal("saved1", content[0].GetProperty("mediaId").GetString());
        Assert.Equal("saved2", content[1].GetProperty("mediaId").GetString());
        Assert.DoesNotContain("ms-appdata", sent.GetRawText());
    }

    [Fact]
    public async Task CancellingDuringPartsKeepsTheDraftAndDoesNotCreateARun()
    {
        var manager = new ModelManagerService(new ChatCatalog(new ModelInputLimits
        {
            MaxAudioUploadBytes = 3,
            UploadPartBytes = 2,
        }));
        await manager.RefreshDynamicModelsAsync();
        using var cancel = new CancellationTokenSource();
        using var http = new HttpClient(new Handler(req =>
        {
            if (req.Method == HttpMethod.Put) cancel.Cancel();
            return Task.FromResult(Response("""{"uploadId":"session","missingParts":[0,1]}"""));
        }));
        var client = new MediaCreationClient(http, new Endpoint(), null!, null!);
        var fixture = new Fixture(null, new AudioFiles(false), manager, client);
        var audio = new MessageContentItem { Type = "audio", Url = "ms-appdata:///temp/Recording.wav" };
        var request = new DefaultChatRequest
        {
            ChatId = "chat",
            Model = "selected",
            UploadCancellation = cancel.Token,
            Settings = new DefaultChatSettings(),
            Messages = [new() { Role = "user", Content = [audio] }],
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Service.SendMessageAsync(request));
        Assert.False(request.RunAccepted);
        Assert.Empty(fixture.Requests);
        Assert.Equal("ms-appdata:///temp/Recording.wav", audio.Url);
        Assert.Null(audio.MediaId);
    }

    [Theory]
    [InlineData("audio", "clip.wav")]
    [InlineData("video", "clip.mp4")]
    public async Task RunsRejectClipsBeforeReadingOrUploadingWhenTheModelNoLongerSupportsThem(string kind, string name)
    {
        var manager = new ModelManagerService(new ChatCatalog(new()));
        await manager.RefreshDynamicModelsAsync();
        var files = new AudioFiles(false);
        var fixture = new Fixture(null, files, manager);
        var source = new MessageContentItem { Type = kind, Url = $"ms-appdata:///temp/{name}" };
        var request = new DefaultChatRequest
        {
            ChatId = "chat",
            Model = "legacy",
            Settings = new DefaultChatSettings(),
            Messages = [new() { Role = "user", Content = [source] }],
        };

        var response = await fixture.Service.SendMessageAsync(request);

        Assert.NotNull(response.Failure);
        Assert.False(request.RunAccepted);
        Assert.Empty(files.Limits);
        Assert.Empty(fixture.Requests);
        Assert.Equal($"ms-appdata:///temp/{name}", source.Url);
    }

    private sealed class ChatCatalog(ModelInputLimits limits, bool supportsFast = false) : IModelService
    {
        public Task<ModelApiResponse> GetModelCatalogAsync() => Task.FromResult(new ModelApiResponse
        {
            DefaultModel = "legacy",
            Models =
            [
                new() { Id = "legacy" },
                new()
                {
                    Id = "selected", InputLimits = limits, SupportsFastMode = supportsFast,
                    InputModalities = ["text", "audio", "image", "video"],
                },
            ],
        });

        public Task<List<ModelInfo>> GetModelsAsync() => throw new NotSupportedException();

        public Task<List<ModelInfo>> GetImageModelsAsync() => throw new NotSupportedException();
    }

    private sealed class AudioFiles(bool oversized) : IImageFileService
    {
        public List<int> Limits { get; } = [];

        public Task<Stream> OpenChatVideoAsync(string path, CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));

        public Task<Stream> OpenChatClipAsync(string path, CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new MemoryStream([1, 2, 3]));

        public Task<IEnumerable<string>> ChooseImagesAsync() => throw new NotSupportedException();
        public Task<string> SaveImageToTemporaryAsync(byte[] imageBytes) => throw new NotSupportedException();
        public Task<string> ConvertImageToDataUrl(string localUri) => throw new NotSupportedException();

        public Task<string> ConvertImageToDataUrl(string localUri, int maximumBytes, CancellationToken cancellationToken)
        {
            Limits.Add(maximumBytes);
            var data = localUri.EndsWith(".wav", StringComparison.Ordinal)
                ? "data:audio/wav;base64," + (oversized ? new string('A', ChatMediaAttachment.MaximumEncodedBytes) : "AQID")
                : "data:video/mp4;base64,BAUG";
            return Task.FromResult(data);
        }
    }

    private sealed class Fixture
    {
        public EventAggregator Events { get; } = new();

        public Dispatcher Dispatcher { get; } = new();

        // Recovery and cancellation can arrive on separate continuations. Assertions need a stable snapshot.
        public ConcurrentQueue<(HttpMethod Method, string Uri)> Requests { get; } = new();

        public RunsClient Client { get; }

        public RunService Service { get; }

        public ChatPageViewModel Page { get; }

        public ConversationStore Conversations { get; } = new();

        public Settings Settings { get; } = new();

        public Fixture(Func<HttpRequestMessage, Task<HttpResponseMessage>>? callback = null,
            IImageFileService? files = null, IModelManagerService? models = null, MediaCreationClient? mediaCreation = null,
            InteractiveSession? interactive = null)
        {
            var settings = Settings;
            var logger = new Logger();
            Client = new RunsClient(new HttpClient(new Handler(request =>
            {
                Requests.Enqueue((request.Method, request.RequestUri!.AbsoluteUri));

                return callback?.Invoke(request) ?? Task.FromResult(Response("{}"));
            })), new Endpoint(), null!, null!);
            Service = new RunService(files!, settings, Events, Client, logger, models, mediaCreation);
            // Unused collaborators stay absent so accidental I/O outside this workflow fails the test.
            Page = CreatePage(interactive: interactive);
        }

        public ChatPageViewModel CreatePage(IUserSettingsService? settings = null, InteractiveSession? interactive = null) =>
            new(Dispatcher, settings ?? new Settings(), null!, null!, null!, null!, null!, new ReadAloud(), null!, Events,
                null!, new ChatMessageViewModelFactory(), null!, null!, null!, null!, new Logger(), null!, Service,
                Conversations, new UserSession(), null!, new AudioSession(), null!, null!, interactive: interactive)
        {
            CurrentConversation = new ConversationViewModel
            {
                Id = "chat"
            },
            IsActiveViewModel = true
        };

        public void Publish(
            MessageContentItem item,
            int sequence,
            bool replace = false,
            string runId = "run",
            string chatId = "chat") => Events.PublishMessageReceived(new MessageReceivedEvent { ChatId = chatId, Message = new ChatResponseDto { RunId = runId, LatestSequence = sequence, Content = [item], IsIntermediateMessageComplete = true, ReplaceContent = replace }, });

        public ToolApprovalMessageViewModel PublishApproval(string requestId = "request", int sequence = 2)
        {
            Events.PublishMessageReceived(new MessageReceivedEvent { ChatId = "chat", Message = new ChatResponseDto { RunId = "run", LatestSequence = sequence, PendingApproval = new PendingRunApprovalDto { ApprovalRequestId = requestId, GatedToolCalls = [new() { ProviderCallId = "tool", ToolName = "device_action" }] } }, });

            return Page.Messages.OfType<ToolApprovalMessageViewModel>().Single(approval => approval.Approval.ApprovalRequestId == requestId);
        }
    }

    private sealed class ConversationStore : IConversationService
    {
        public List<ChatMessage> Messages { get; } = [];

        public long UserEventCursor => 0;

        public Task<List<ChatMessage>> GetMessagesByConversationIdAsync(string conversationId, bool includeIntermediate = false) => Task.FromResult(JsonSerializer.Deserialize<List<ChatMessage>>(JsonSerializer.Serialize(Messages.Where(message => message.ConversationId == conversationId)))!);

        public Task EnsureHydratedCursorAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<List<Conversation>> GetConversationsAsync(ConversationsFilter? filter = null) => throw new NotSupportedException();

        public Task<ConversationRecallPreference> GetRecallPreferenceAsync() => throw new NotSupportedException();

        public Task<ConversationRecallPreference> UpdateRecallPreferenceAsync(bool enabled) => throw new NotSupportedException();

        public Task<Conversation?> CreateConversationAsync(CreateConversationParams parameters) => throw new NotSupportedException();

        public Task<bool> UpdateConversationAsync(UpdateConversationParams parameters) => throw new NotSupportedException();

        public Task<Conversation?> GetConversationByIdAsync(string conversationId) => throw new NotSupportedException();

        public Task<long?> MarkConversationReadAsync(string conversationId, long? readThroughSequence = null) => throw new NotSupportedException();

        public Task<bool> DeleteConversationAsync(string conversationId) => throw new NotSupportedException();
    }

    private sealed class Dispatcher : IDispatcherService
    {
        private readonly Queue<(Action Action, TaskCompletionSource Completion)> _pending = new();

        public bool Hold { get; set; }

        public Task RunOnUIThreadAsync(Action action)
        {
            if (!Hold)
            {
                action();

                return Task.CompletedTask;
            }

            var completion = new TaskCompletionSource();
            _pending.Enqueue((action, completion));

            return completion.Task;
        }

        public void Flush()
        {
            Hold = false;

            while (_pending.TryDequeue(out var pending))
            {
                pending.Action();
                pending.Completion.SetResult();
            }
        }
    }

    [Fact]
    public void SettingsStubHonorsStoredValuesBeforeAnExplicitFallback()
    {
        var settings = new Settings();

        Assert.True(settings.Get("enabled", true));
        settings.Set("enabled", false);

        Assert.False(settings.Get("enabled", true));
        settings.Set("model", "selected");

        Assert.Equal("selected", settings.Get("model", "fallback"));
    }

    private sealed class Settings : IUserSettingsService
    {
        public event EventHandler<string>? SettingChanged;

        private readonly Dictionary<string, object?> _values = [];

        public T? Get<T>(string settingKey) => _values.TryGetValue(settingKey, out var value) ? (T?)value : default;

        public T Get<T>(string settingKey, T defaultOverride) => _values.TryGetValue(settingKey, out var value) && value is T stored ? stored : defaultOverride;

        public void Set<T>(string settingKey, T value)
        {
            _values[settingKey] = value;
            SettingChanged?.Invoke(this, settingKey);
        }

        public T? GetAndDeserialize<T>(string settingKey, JsonSerializerSettings options) => default;

        public void SetAndSerialize<T>(string settingKey, T value, JsonSerializerSettings options) => Set(settingKey, value);
    }

    private sealed class Logger : ILoggerService
    {
        public void Debug(string message)
        {
        }

        public void Info(string message)
        {
        }

        public void Warn(string message)
        {
        }

        public void Error(string message)
        {
        }

        public void Error(Exception ex, string message)
        {
        }

        public void Fatal(string message)
        {
        }

        public void Fatal(Exception ex, string message)
        {
        }
    }

    private sealed class AudioSession : IAudioSessionService
    {
        public event Action<byte[]>? AudioChunkCaptured
        {
            add
            {
            }

            remove
            {
            }
        }

        public Task StartRecordingAsync() => Task.CompletedTask;

        public void StopRecording()
        {
        }

        public void ClearPlayer()
        {
        }

        public Task PlayAudioFromBase64(string base64Data) => Task.CompletedTask;

        public Task WaitForPlaybackCompletionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Dispose()
        {
        }
    }

    private sealed class ReadAloud : IMessageReadAloudService
    {
        public Task ReadAloudAsync(ChatMessageViewModel message) => throw new NotSupportedException();

        public void Stop(ChatMessageViewModel? message = null)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class UserSession : IUserSessionService
    {
        public event EventHandler<UserSessionConnectionStateChangedEvent>? ConnectionStateChanged
        {
            add
            {
            }

            remove
            {
            }
        }

        public UserSessionConnectionState ConnectionState => default;

        public string? ActiveConversationId { get; private set; }

        public void SetActiveConversation(string? conversationId) => ActiveConversationId = conversationId;

        public Task EnsureStartedAsync() => throw new NotSupportedException();

        public Task StopAsync() => throw new NotSupportedException();

        public Task ReconnectAsync() => throw new NotSupportedException();

        public void SetWindowActive(bool isActive) => throw new NotSupportedException();

        public void SetWindowVisible(bool isVisible) => throw new NotSupportedException();

        public void ReportInteraction() => throw new NotSupportedException();
    }

    private sealed class VoiceSession : IRealtimeVoiceSession
    {
        public List<(string RequestId, string Decision)> Decisions { get; } = [];

        public bool IsOpen => true;

        public Task SendToolApprovalDecisionAsync(string approvalRequestId, string decision, CancellationToken cancellationToken = default)
        {
            Decisions.Add((approvalRequestId, decision));

            return Task.CompletedTask;
        }

        public Task ConfigureAsync(RealtimeVoiceConfigureOptions options, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SendTextAsync(string text, string platform, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SendPlaybackCompletedAsync(string continuationId, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SendAudioAsync(byte[] audio, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<RealtimeVoiceSessionMessage> ReceiveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task CloseAsync(string reason, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Endpoint : IGaiaEndpointProvider
    {
        public string ApiBaseUrl => "https://gaia.test";
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => callback(request);
    }
}
