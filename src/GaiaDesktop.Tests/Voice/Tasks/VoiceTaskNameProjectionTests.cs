using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Common;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Voice;

namespace GaiaDesktop.Tests;

public sealed class VoiceTaskNameProjectionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LiveNameBeforeOrAfterTaskUpdatesTheSameActivityRow(bool nameFirst)
    {
        using var f = new Fixture();
        await f.Start();

        if (nameFirst)
            await f.Name("request", "run", 1, "Inspect image");

        await f.Associate("run");

        var row = Assert.Single(f.Model.Tasks);

        if (!nameFirst)
            await f.Name("request", "run", 1, "Inspect image");

        Assert.Same(row, Assert.Single(f.Model.Tasks));
        Assert.Equal("Inspect image", row.Title);
        Assert.Equal("1. Inspect image", row.ActivityTitle);
    }

    [Fact]
    public async Task RevisionOrderWinsOverLateLiveAndSnapshotNames()
    {
        using var f = new Fixture();
        await f.Start();
        await f.Associate("run");
        await f.Name("request", "run", 3, "Corrected goal");
        await f.Name("request", "run", 2, "Old goal");
        await f.Name("request", "run", 3, "Conflicting duplicate");
        f.Saved = Snapshot([new() { Id = "request", RunId = "run", Revision = 1, DisplayName = "Old snapshot" }]);
        await f.Refresh();

        Assert.Equal("Corrected goal", Assert.Single(f.Model.Tasks).Title);
        f.Saved = Snapshot([new() { Id = "request", RunId = "run", Revision = 4, DisplayName = "Latest durable goal" }]);
        await f.Refresh();

        Assert.Equal("Latest durable goal", Assert.Single(f.Model.Tasks).Title);
    }

    [Theory]
    [InlineData("other", "conversation", 1, 1)]
    [InlineData("session", "other", 1, 1)]
    [InlineData("session", "conversation", 0, 1)]
    [InlineData("session", "conversation", 1, 2)]
    public async Task WrongSessionConversationEpochOrGenerationCannotRename(
        string session,
        string conversation,
        int epoch,
        int generation)
    {
        using var f = new Fixture();
        await f.Start();
        await f.Associate("run");
        await f.Name("request", "run", 1, "Wrong owner", session, conversation, epoch, generation);

        Assert.Equal("Task", Assert.Single(f.Model.Tasks).Title);
    }

    [Fact]
    public async Task RecoveryRejectsOldGenerationButAcceptsCurrentName()
    {
        using var f = new Fixture();
        await f.Start();
        await f.Associate("run");
        await f.Model.ApplyAsync(Ready(2, 2));
        await f.Name("request", "run", 8, "Old generation", epoch: 1, generation: 1);
        f.Saved = Snapshot([new() { Id = "request", RunId = "run", Revision = 8, DisplayName = "Old generation snapshot" }]);
        await f.Refresh();

        Assert.Equal("Task", Assert.Single(f.Model.Tasks).Title);
        await f.Name("request", "run", 2, "Recovered task", epoch: 2, generation: 2);

        Assert.Equal("Recovered task", Assert.Single(f.Model.Tasks).Title);
    }

    [Fact]
    public async Task QueuedOldCallNamesCannotEnterReplacementCall()
    {
        using var f = new Fixture();
        await f.Start();
        f.Defer = true;
        await f.Name("request", "run", 1, "Old call");
        f.Model.Begin(f.Session);
        f.Defer = false;
        await f.Model.ApplyAsync(Ready());
        await f.Associate("run");
        f.Drain();

        Assert.Equal("Task", Assert.Single(f.Model.Tasks).Title);
        await f.Name("request", "run", 1, "Current call");

        Assert.Equal("Current call", Assert.Single(f.Model.Tasks).Title);
    }

    [Fact]
    public async Task DistinctRequestsAndCorrectedRunNeverShareTaskRowsOrActions()
    {
        using var f = new Fixture();
        await f.Start();
        await f.Associate("old-run");
        await f.Associate("image-run");

        var old = f.Model.Tasks[0];
        var image = f.Model.Tasks[1];
        await f.Name("calc", "old-run", 1, "Original calculation");
        await f.Name("image", "image-run", 1, "Inspect image");
        await f.Name("calc", "new-run", 2, "Corrected calculation");

        Assert.Equal("Original calculation", old.Title);
        Assert.Equal("Inspect image", image.Title);
        Assert.Equal(2, f.Model.Tasks.Count);
        await f.Associate("new-run");

        Assert.Equal("Corrected calculation", f.Model.Tasks[2].Title);
        Assert.Same(old, f.Model.Tasks[0]);
        Assert.Same(image, f.Model.Tasks[1]);
        Assert.Collection(f.Model.Tasks, task => Assert.Equal("old-run", task.RunId), task => Assert.Equal("image-run", task.RunId), task => Assert.Equal("new-run", task.RunId));
        Assert.Empty(f.Actions);
    }

    [Fact]
    public async Task AuthoritativeNameOverridesApprovalTitleWithoutChangingApprovalState()
    {
        using var f = new Fixture();
        await f.Start();
        await f.Associate("run");
        f.Pending = true;

        var row = Assert.Single(f.Model.Tasks);
        await row.RefreshAsync(CancellationToken.None);

        Assert.Equal("Approval summary", row.Title);
        Assert.True(row.PendingApproval);
        await f.Name("request", "run", 1, "Human task goal");

        Assert.Equal("Human task goal", row.Title);
        Assert.True(row.PendingApproval);
        Assert.True(row.CanSubmitApproval);
        Assert.Equal("Needs approval", row.DisplayStatus);
        Assert.Empty(f.Actions);
    }

    [Fact]
    public async Task EndedHistoryNamesLoadFromSnapshotWithoutLiveEvents()
    {
        using var f = new Fixture();
        f.Saved = Snapshot([new() { Id = "request", RunId = "run", Revision = 7, DisplayName = "Saved image task" }]);
        await f.Model.OpenHistoryAsync("session", "conversation");

        var row = Assert.Single(f.Model.Tasks);

        Assert.Equal("Saved image task", row.Title);
        Assert.True(f.Model.History);
        Assert.Equal("Disconnected", f.Model.Status);
        Assert.Equal("Completed", row.DisplayStatus);
    }

    [Fact]
    public async Task LegacySnapshotAndMalformedLiveRequestKeepExistingFallback()
    {
        using var f = new Fixture();
        f.Saved = Snapshot([]);
        await f.Model.OpenHistoryAsync("session", "conversation");

        Assert.Equal("Task", Assert.Single(f.Model.Tasks).Title);

        using var malformed = JsonDocument.Parse("{\"type\":\"voice.request.updated\",\"sessionId\":\"session\",\"conversationId\":\"conversation\",\"epoch\":1,\"generation\":1,\"payload\":{\"request\":{\"id\":\"request\",\"revision\":\"wrong\",\"runId\":\"run\",\"displayName\":\"Wrong\"}}}");
        await f.Model.ApplyAsync(malformed.RootElement);

        Assert.Equal("Task", Assert.Single(f.Model.Tasks).Title);
        Assert.Empty(f.Model.Error);
    }

    [Fact]
    public async Task RequestWithoutAnAdmittedRunCannotCreateOrRenameATask()
    {
        using var f = new Fixture();
        await f.Start();
        await f.Associate("run");
        await f.Model.ApplyAsync(JsonSerializer.SerializeToElement(new { type = "voice.request.updated", sessionId = "session", conversationId = "conversation", epoch = 1, generation = 1, payload = new { request = new { id = "request", revision = 1, displayName = "Awaiting admission" } } }));

        Assert.Equal("Task", Assert.Single(f.Model.Tasks).Title);
        await f.Name("request", "run", 2, "Admitted task");

        Assert.Equal("Admitted task", Assert.Single(f.Model.Tasks).Title);
        await f.Name("request", "run", 3, "");

        Assert.Equal("Task", Assert.Single(f.Model.Tasks).Title);
        Assert.Empty(f.Actions);
    }

    [Fact]
    public async Task EndRetainsNamesButAReplacementSessionClearsTheirOwnership()
    {
        using var f = new Fixture();
        await f.Start();
        await f.Associate("run");
        await f.Name("request", "run", 1, "Original goal");

        var old = Assert.Single(f.Model.Tasks);
        f.Model.StopAudio();

        Assert.Same(old, Assert.Single(f.Model.Tasks));
        Assert.Equal("Original goal", old.Title);
        f.Model.Begin(f.Session);
        await f.Model.ApplyAsync(JsonSerializer.SerializeToElement(new { type = "voice.session.ready", sessionId = "other-session", conversationId = "conversation", epoch = 1, generation = 1, payload = new { recording = new { allowed = false } } }));
        await f.Associate("run");

        Assert.NotSame(old, Assert.Single(f.Model.Tasks));
        Assert.Equal("Task", f.Model.Tasks[0].Title);
        await f.Name("request", "run", 9, "Old session label");

        Assert.Equal("Task", f.Model.Tasks[0].Title);
        await f.Name("request", "run", 1, "New session goal", session: "other-session");

        Assert.Equal("New session goal", f.Model.Tasks[0].Title);
    }

    [Fact]
    public async Task SameRevisionAdmissionFillsBindingAndOlderUnboundSnapshotCannotEraseIt()
    {
        using var f = new Fixture();
        await f.Start();
        f.Saved = Snapshot([new() { Id = "request", Revision = 5, DisplayName = "Reviewed goal" }]);
        await f.Refresh();

        var row = Assert.Single(f.Model.Tasks);

        Assert.Equal("Task", row.Title);
        await f.Name("request", "run", 5, "Reviewed goal");

        Assert.Equal("Reviewed goal", row.Title);
        f.Saved = Snapshot([new() { Id = "request", Revision = 5, DisplayName = "Stale different label" }]);
        await f.Refresh();

        Assert.Equal("Reviewed goal", row.Title);
        await f.Name("request", "different-run", 5, "Conflicting binding");
        await f.Associate("different-run");

        Assert.Equal("Reviewed goal", row.Title);
        Assert.Equal("Task", f.Model.Tasks[1].Title);
        Assert.Empty(f.Actions);
    }

    [Fact]
    public async Task OnlyACompatibleRequestCanSupplyAMissingNameAtTheSameRevision()
    {
        using var f = new Fixture();
        await f.Start();
        await f.Associate("run");
        await f.Associate("other");
        f.Saved = Snapshot([new() { Id = "request", RunId = "run", Revision = 5 }]);
        await f.Refresh();
        await f.Name("request", "other", 5, "Wrong binding");

        Assert.All(f.Model.Tasks, row => Assert.Equal("Task", row.Title));

        f.Saved = Snapshot([new() { Id = "request", Revision = 5, DisplayName = "Recovered goal" }]);
        await f.Refresh();

        Assert.Equal("Recovered goal", f.Model.Tasks[0].Title);
        Assert.Equal("Task", f.Model.Tasks[1].Title);
    }

    [Fact]
    public async Task SameRevisionCanFillMissingNameButCannotReplaceAnExistingName()
    {
        using var f = new Fixture();
        await f.Start();
        f.Saved = Snapshot([new() { Id = "request", RunId = "run", Revision = 5 }]);
        await f.Refresh();

        var row = Assert.Single(f.Model.Tasks);

        Assert.Equal("Task", row.Title);
        await f.Name("request", "run", 5, "Admitted goal");

        Assert.Equal("Admitted goal", row.Title);
        await f.Name("request", "run", 5, "Different same-revision goal");

        Assert.Equal("Admitted goal", row.Title);
        await f.Name("request", "new-run", 6, "Corrected goal");
        await f.Associate("new-run");

        Assert.Equal("Admitted goal", row.Title);
        Assert.Equal("Corrected goal", f.Model.Tasks[1].Title);
    }

    private static JsonElement Ready(int epoch = 1, int generation = 1) => JsonSerializer.SerializeToElement(new { type = "voice.session.ready", sessionId = "session", conversationId = "conversation", epoch, generation, payload = new { recording = new { allowed = false } } });

    private static JsonElement Snapshot(VoicePendingRequestDto[] names) => JsonSerializer.SerializeToElement(new { session = new { sessionId = "session", conversationId = "conversation", epoch = 1, generation = 1 }, tasks = new[] { new { runId = "run" } }, pendingRequests = names }, JsonSerializerOptions.Web);

    private sealed class Fixture : IDisposable
    {
        public JsonElement? Saved;
        public bool Defer, Pending;

        public List<string> Actions { get; } = [];

        private readonly Queue<(Action Action, TaskCompletionSource Completion)> queue = new();

        public ILiveVoiceSession Session { get; }

        public LiveCallViewModel Model { get; }

        public Fixture()
        {
            var dispatcher = (IDispatcherService)Stub(typeof(IDispatcherService), (method, args) =>
            {
                if (method.Name != "RunOnUIThreadAsync")
                    return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);

                if (!Defer)
                {
                    ((Action)args![0]!)();

                    return Task.CompletedTask;
                }

                var completion = new TaskCompletionSource();
                queue.Enqueue(((Action)args![0]!, completion));

                return completion.Task;
            });
            var data = (IVoiceSessionDataService)Stub(typeof(IVoiceSessionDataService), (method, args) => method.Name switch
            {
                "GetSessionAsync" => Task.FromResult(Saved),
                "GetSessionSnapshotAsync" => Task.FromResult(Saved is { } saved ? VoiceSessionSnapshotDto.FromJson(saved) : null),
                "GetRecordingsAsync" => Task.FromResult(new VoiceRecordingsDto()),
                "GetTaskAsync" => Task.FromResult(new RunRecoveryResponseDto { RunId = (string)args![0]!, ConversationId = "conversation", Status = Pending ? "running" : "completed", PendingApproval = Pending ? new() { ApprovalRequestId = "approval", Status = "pending", Summary = "Approval summary", GatedToolCalls = [new() { ProviderCallId = "invocation", ToolName = "harmless_test" }] } : null }),
                "GetTaskResultAsync" => Task.FromResult(new RunResultResponseDto { RunId = (string)args![0]!, Status = "completed" }),
                "DecideApprovalAsync" or "CancelTaskAsync" or "AnswerClarificationAsync" => RecordAction(method.Name),
                _ => ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType),
            });
            Session = (ILiveVoiceSession)Stub(typeof(ILiveVoiceSession));
            Model = new(dispatcher, (IAudioSessionService)Stub(typeof(IAudioSessionService)), data);
        }

        private Task RecordAction(string name)
        {
            Actions.Add(name);

            return Task.CompletedTask;
        }

        public async Task Start()
        {
            Model.Begin(Session);
            await Model.ApplyAsync(Ready());
        }

        public Task<bool> Associate(string runId) => Model.ApplyAsync(JsonSerializer.SerializeToElement(new { type = "voice.task.associated", sessionId = "session", conversationId = "conversation", epoch = 1, generation = 1, payload = new { runId } }));

        public Task<bool> Name(
            string id,
            string runId,
            long revision,
            string name,
            string session = "session",
            string conversation = "conversation",
            int epoch = 1,
            int generation = 1) => Model.ApplyAsync(JsonSerializer.SerializeToElement(new { type = "voice.request.updated", sessionId = session, conversationId = conversation, epoch, generation, payload = new { request = new { id, runId, revision, displayName = name } } }));

        public Task Refresh() => (Task)typeof(LiveCallViewModel).GetMethod("RefreshSavedStateAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Model, [CancellationToken.None])!;

        public void Drain()
        {
            while (queue.TryDequeue(out var work))
            {
                work.Action();
                work.Completion.SetResult();
            }
        }

        public void Dispose()
        {
            Model.Dispose();
            Drain();
        }
    }

    private static object Stub(Type type, Func<MethodInfo, object?[]?, object?>? handler = null)
    {
        var proxy = DispatchProxy.Create(type, typeof(ChatImageDraftSettingsTests.InterfaceStub));

        if (handler != null)
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = handler;

        return proxy;
    }
}
