using Gaia.Sdk.Code;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Models.Chat.Interactive;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Code;
using System.Net;
using System.Text.Json;

namespace GaiaDesktop.Tests.Code;

public sealed class ChatCodeTests
{
    private static readonly string DraftId = new('1', 64);
    private static readonly CodeTarget Target = new("calendar", "Calendar", "main", "Managed Docker");
    private static readonly CodeSession Session = new("task", "Calendar check", "Calendar", "main",
        "Managed Docker", "Quick", "running", 2, DateTimeOffset.UtcNow) { Origin = "chat", DraftId = DraftId };

    private static ConversationViewModel Chat() => new() { Fresh = false, Id = "chat" };

    private static MessageContentItem Tool(string? id = null) => new()
    {
        Type = "tool_invocation", ToolId = "gaiaCodeDelegation", FunctionName = "prepare_code_task",
        ToolInvocationId = "event", Status = "completed",
        DisplayResult = JsonSerializer.SerializeToElement(new
        {
            value = new { status = "draft", id = id ?? DraftId, task = "Check dates", targetId = "untrusted" }
        })
    };

    private static ChatMessageViewModel Reply(MessageContentItem tool) => new()
    {
        Role = "assistant", ConversationId = "chat", Content = [tool]
    };

    [Fact]
    public void OnlyCurrentTurnCompletedToolResultsCanSuggestAReview()
    {
        var item = Tool();
        var reply = Reply(item);
        Assert.Equal(new ChatCodeDraft(DraftId, "Check dates"), ChatCodeDraft.Latest("chat", [reply]));
        Assert.Null(ChatCodeDraft.Latest("chat", [reply, new() { Role = "user" }]));
        Assert.Null(ChatCodeDraft.Latest("other", [reply]));
        Assert.Null(ChatCodeDraft.Latest("chat", [Reply(Tool(new string('A', 64)))]));
        item.ToolId = "other";
        Assert.Null(ChatCodeDraft.Latest("chat", [reply]));
        item.ToolId = "gaiaCodeDelegation";
        item.Status = "running";
        Assert.Null(ChatCodeDraft.Latest("chat", [reply]));
        var update = Tool();
        update.DisplayResult = null;
        Assert.True(new ToolInvocationReconciler().Merge(item, update, "run", 1));
        Assert.Null(ChatCodeDraft.Latest("chat", [reply]));
    }

    [Fact]
    public async Task PersonalSavedChatOnlyAndAccountBound()
    {
        using var peer = new Peer();
        using var http = new HttpClient(peer);
        var model = peer.Model(http);
        ConversationViewModel[] excluded = [new() { Id = " " }, new() { Id = "linked", SourceConversationId = "other" },
            new() { Fresh = false, Id = "worker", Source = "worker" },
            new() { Fresh = false, Id = "custom", AssistantId = "custom" },
            ConversationViewModel.FromDto(new ConversationDto { Fresh = false, Id = "chat", ProjectId = "project" })];
        foreach (var conversation in excluded)
            await model.RefreshAsync(conversation, [], true, default);
        Assert.Empty(peer.Requests);

        var chat = Chat();
        await model.RefreshAsync(chat, [Reply(Tool())], true, default);
        Assert.True(model.CanCreate);
        model.Suggestions = true;
        peer.ChangeAccount();
        Assert.False(model.CanCreate);
        Assert.Empty(model.ToolsFor(chat));
        Assert.False(await model.StartAsync(Target, "try", null, model.Draft, default));
        await model.RefreshAsync(chat, [], true, default);
        Assert.Null(model.Origin);
        Assert.Null(model.Draft);
        Assert.Equal(2, peer.Requests.Count);
    }

    [Fact]
    public async Task FirstMessageOptInBindsOnlyWhenTheNewChatIsSavedAndPersonal()
    {
        using var peer = new Peer();
        using var http = new HttpClient(peer);
        var model = peer.Model(http);
        var pending = new ConversationViewModel();
        await model.RefreshAsync(pending, [], true, default);
        Assert.Equal("/code/capabilities", Assert.Single(peer.Requests));
        Assert.False(model.CanPrepare);
        Assert.False(model.CanCreate);
        model.Suggestions = true;
        var requested = model.ToolsFor(pending);
        Assert.Equal(["prepare_code_task"], requested);
        model.Controls = true;
        Assert.Empty(model.ConfirmTools(pending, requested));
        pending.Id = "chat";
        Assert.Empty(model.ConfirmTools(pending, requested));
        pending.Fresh = false;
        model.BindSavedConversation(pending);
        Assert.True(model.CanPrepare);
        Assert.Equal(["prepare_code_task"], model.ConfirmTools(pending, requested));
        Assert.False(model.CanCreate);
        await model.RefreshAsync(pending, [], false, default);
        Assert.Equal(["prepare_code_task"], model.ConfirmTools(pending, requested));
        Assert.True(model.CanCreate);
        Assert.Equal("/code/sessions?origin=chat", peer.Requests.Last());
        pending.Fresh = true;
        Assert.Equal(["prepare_code_task"], model.ConfirmTools(pending, requested));
        pending.AssistantId = "custom";
        Assert.Empty(model.ConfirmTools(pending, requested));
    }

    [Fact]
    public async Task FirstMessageTaskActionsAndResultsRequireTheSameVisitAndCurrentGrant()
    {
        using var peer = new Peer();
        using var http = new HttpClient(peer);
        var model = peer.Model(http);
        var chat = new ConversationViewModel { Fresh = true };
        peer.Access = peer.Access with { ChatTaskPolicy = "automatic" };
        await model.RefreshAsync(chat, [], true, default);
        model.Controls = true;
        var requested = model.ToolsFor(chat);
        Assert.Contains("continue_code_task_automatic", requested);
        Assert.Contains("stop_code_task_automatic", requested);
        Assert.Contains("get_code_task_results", requested);
        Assert.Empty(model.ConfirmTools(chat, requested));

        chat.Id = "chat";
        model.BindSavedConversation(chat);
        Assert.Equal(requested, model.ConfirmTools(chat, requested));
        Assert.Empty(model.ConfirmTools(Chat(), requested));
        model.Controls = false;
        Assert.Empty(model.ConfirmTools(chat, requested));
        Assert.Empty(InteractiveTools.RunNames(requested, true, new() { Settings = new() }));

        model.Controls = true;
        peer.Access = peer.Access with { CanCreate = false };
        await model.RefreshAsync(chat, [], true, default);
        Assert.False(model.Controls);
        Assert.Empty(model.ConfirmTools(chat, requested));
        peer.Access = peer.Access with { CanCreate = true };
        await model.RefreshAsync(chat, [], true, default);
        Assert.Empty(model.ConfirmTools(chat, requested));
        model.Controls = true;
        Assert.Equal(requested, model.ConfirmTools(chat, requested));
        peer.ChangeAccount();
        Assert.Empty(model.ConfirmTools(chat, requested));
    }

    [Fact]
    public async Task ChangedConfirmationPolicyRequiresANewOptIn()
    {
        using var peer = new Peer();
        using var http = new HttpClient(peer);
        var model = peer.Model(http);
        var chat = Chat();
        peer.Access = peer.Access with { ChatTaskPolicy = "confirm" };
        await model.RefreshAsync(chat, [], true, default);
        Assert.Empty(model.ToolStatus);
        model.Controls = true;
        Assert.Equal("Confirm first", model.ToolStatus);
        Assert.Contains("confirm before", model.PolicyHint);
        var prior = model.ToolsFor(chat);
        Assert.Contains("start_code_task", prior);
        peer.Access = peer.Access with { ChatTaskPolicy = "automatic" };
        await model.RefreshAsync(chat, [], true, default);
        Assert.Contains("without asking", model.PolicyHint);
        Assert.Empty(model.ToolsFor(chat));
        Assert.Empty(model.ToolStatus);
        model.Controls = true;
        Assert.Equal("Automatic", model.ToolStatus);
        var automatic = model.ToolsFor(chat);
        Assert.Equal(["list_code_targets", "list_code_tasks", "get_code_task_status", "get_code_task_results"],
            model.ConfirmTools(chat, prior));
        peer.Access = peer.Access with { ChatTaskPolicy = "confirm" };
        await model.RefreshAsync(chat, [], true, default);
        Assert.Empty(model.ToolsFor(chat));
        model.Controls = true;
        Assert.Equal(["list_code_targets", "list_code_tasks", "get_code_task_status", "get_code_task_results"],
            model.ConfirmTools(chat, automatic));
    }

    [Theory]
    [InlineData("automatic", "_automatic")]
    [InlineData("confirm", "")]
    [InlineData(null, "")]
    [InlineData("unknown", "")]
    public async Task PolicySelectsOnlyMatchingActionsAndReservesBothSets(string? policy, string suffix)
    {
        using var peer = new Peer();
        using var http = new HttpClient(peer);
        var model = peer.Model(http);
        var chat = Chat();
        peer.Access = peer.Access with { ChatTaskPolicy = policy };
        await model.RefreshAsync(chat, [], true, default);
        string[] saved = ["gaiaCodeChat", "start_code_task", "continue_code_task", "stop_code_task",
            "start_code_task_automatic", "continue_code_task_automatic", "stop_code_task_automatic", "other"];
        var request = new DefaultChatRequest { Settings = new(), CodeTools = model.ToolsFor(chat) };
        Assert.Equal(["other"], InteractiveTools.RunNames(saved, true, request));
        model.Controls = true;
        request.CodeTools = model.ConfirmTools(chat, model.ToolsFor(chat));
        Assert.Equal(["other", "list_code_targets", "list_code_tasks", "get_code_task_status", "get_code_task_results",
            "start_code_task" + suffix, "continue_code_task" + suffix, "stop_code_task" + suffix],
            InteractiveTools.RunNames(saved, true, request));
    }

    [Fact]
    public async Task ToolsAreSeparatelyOptedInAndNeverInheritedByAnotherChat()
    {
        using var peer = new Peer();
        using var http = new HttpClient(peer);
        var model = peer.Model(http);
        var chat = Chat();
        await model.RefreshAsync(chat, [], true, default);
        Assert.Empty(model.ToolsFor(chat));
        model.Suggestions = true;
        Assert.Equal(["prepare_code_task"], model.ToolsFor(chat));
        model.Controls = true;
        var request = new DefaultChatRequest { Settings = new(), CodeTools = model.ToolsFor(chat) };
        Assert.Equal(8, InteractiveTools.RunNames(["edit_image"], false, request).Length);
        request.SuppressClientTools = true;
        Assert.Empty(InteractiveTools.RunNames([], true, request));
        Assert.Equal(["other"], InteractiveTools.RunNames(["prepare_code_task", "stop_code_task", "other"], true, new() { Settings = new() }));
        Assert.Empty(model.ToolsFor(Chat()));

        peer.Access = peer.Access with { ChatTasks = false };
        await model.RefreshAsync(chat, [], true, default);
        Assert.Equal(["prepare_code_task"], model.ToolsFor(chat));
        peer.Access = peer.Access with { CanCreate = false };
        await model.RefreshAsync(chat, [Reply(Tool())], true, default);
        Assert.Empty(model.ToolsFor(chat));
        Assert.Null(model.Draft);
        Assert.False(model.CanCreate);
    }

    [Fact]
    public async Task RestoresOnlyConversationTasksAndHidesSubmittedDraftEvenAfterReopening()
    {
        using var peer = new Peer();
        using var http = new HttpClient(peer);
        var model = peer.Model(http);
        var chat = Chat();
        ChatMessageViewModel[] history = [Reply(Tool())];
        await model.RefreshAsync(chat, history, true, default);
        var review = Assert.IsType<ChatCodeDraft>(model.Draft);
        Assert.False(await model.StartAsync(Target with { Id = "untrusted" }, "try", "Quick", review, default));
        Assert.False(await model.StartAsync(Target, "try", "unavailable", review, default));
        Assert.False(await model.StartAsync(Target, "try", "Quick", null, default));
        Assert.True(await model.StartAsync(Target, "Edited task", "Quick", review, default));
        Assert.Null(model.Draft);
        model.Close();
        peer.Rows = [Session, Session with { Id = "second", Origin = "other", UpdatedAt = DateTimeOffset.UtcNow.AddDays(1) }];
        await model.RefreshAsync(chat, history, true, default);
        Assert.Null(model.Draft);
        Assert.Equal(Session, Assert.Single(model.Sessions));
        peer.Rows = [Session with { Version = 3, State = "review" }];
        await model.RefreshAsync(chat, history, false, default);
        Assert.Equal("Ready for review", model.Latest?.StateLabel);
        Assert.Equal(3, peer.Requests.Count(path => path == "/code/sessions?origin=chat"));
        Assert.Single(peer.Writes);
    }

    [Fact]
    public async Task ChatSummaryIncludesHostAndOnlyCountsLinkedTasks()
    {
        var local = Session with { Id = "other", Host = "Local Agent · Studio PC" };
        using var peer = new Peer { Rows = [Session, local, Session with { Id = "third", Origin = "elsewhere" }] };
        using var http = new HttpClient(peer);
        var model = peer.Model(http);
        await model.RefreshAsync(Chat(), [], true, default);
        model.Suggestions = true;
        Assert.Equal("Suggestions on", model.ToolStatus);
        Assert.Equal("2 tasks  ·  Calendar  ·  Managed Docker  ·  Calendar check", model.TaskSummary(Session));
        Assert.Equal("2 tasks  ·  Calendar  ·  Local Agent · Studio PC  ·  Calendar check", model.TaskSummary(local));
        model.Close();
        Assert.Empty(model.ToolStatus);
        Assert.Empty(model.TaskSummary(null));
    }

    [Fact]
    public async Task RefreshFailureBlocksStartsUntilRecheckedAndLossOfAccessClearsTasks()
    {
        using var peer = new Peer { Rows = [Session] };
        using var http = new HttpClient(peer);
        var model = peer.Model(http);
        var chat = Chat();
        await model.RefreshAsync(chat, [], true, default);
        model.Controls = true;

        peer.ReadFailure = HttpStatusCode.ServiceUnavailable;
        await model.RefreshAsync(chat, [], false, default);
        Assert.NotNull(model.Notice);
        Assert.Equal(Session, model.Latest);
        Assert.False(await model.StartAsync(Target, "check", null, null, default));
        Assert.Empty(peer.Writes);

        peer.ReadFailure = null;
        await model.RefreshAsync(chat, [], false, default);
        Assert.Null(model.Notice);
        Assert.True(model.CanCreate);
        peer.ReadFailure = HttpStatusCode.Forbidden;
        await model.RefreshAsync(chat, [], false, default);
        Assert.Null(model.Access);
        Assert.Empty(model.Sessions);
        Assert.False(model.Controls);
    }

    [Theory]
    [InlineData("different", "calendar")]
    [InlineData("chat", "different")]
    public async Task UnexpectedCreateBindingPreservesDraftForReview(string origin, string target)
    {
        using var peer = new Peer { Created = Session with { Origin = origin, TargetId = target } };
        using var http = new HttpClient(peer);
        var model = peer.Model(http);
        await model.RefreshAsync(Chat(), [Reply(Tool())], true, default);
        var draft = Assert.IsType<ChatCodeDraft>(model.Draft);
        Assert.False(await model.StartAsync(Target, "review", null, draft, default));
        Assert.False(model.Starting);
        Assert.Equal(draft, model.Draft);
        Assert.NotNull(model.Notice);
        Assert.Empty(model.Sessions);
    }

    [Fact]
    public async Task ReusesOnlyAnIdenticalUnconfirmedManualStart()
    {
        using var peer = new Peer { FailWrites = true };
        using var http = new HttpClient(peer);
        var model = peer.Model(http);
        await model.RefreshAsync(Chat(), [], true, default);
        Assert.False(await model.StartAsync(Target, "check", null, null, default));
        Assert.False(await model.StartAsync(Target, "check", null, null, default));
        Assert.False(await model.StartAsync(Target, "revised", null, null, default));
        Assert.Equal(peer.Writes[0], peer.Writes[1]);
        Assert.NotEqual(peer.Writes[1], peer.Writes[2]);
    }

    private sealed class Peer : HttpMessageHandler, IGaiaEndpointProvider, IGaiaTokenProvider,
        IGaiaAuthRefreshHandler, IGaiaAuthorizationNotifications
    {
        public string ApiBaseUrl => "https://test.invalid";
        public long AuthorizationGeneration { get; private set; }
        public event Action? AuthorizationChanged;
        public string? GetAccessToken() => "fixture";
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public CodeCapabilities Access { get; set; } = new(true, 1, true, true, [Target], Models: ["Quick", "Standard"])
            { ChatDelegation = true, ChatTasks = true };
        public CodeSession[] Rows { get; set; } = [];
        public CodeSession Created { get; init; } = Session;
        public HttpStatusCode? ReadFailure { get; set; }
        public bool FailWrites { get; init; }
        public List<string> Requests { get; } = [];
        public List<string> Writes { get; } = [];

        public ChatCodeViewModel Model(HttpClient http) => new(new(http, this, this, this), this, this);

        public void ChangeAccount()
        {
            AuthorizationGeneration++;
            AuthorizationChanged?.Invoke();
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.PathAndQuery);
            if (request.Method == HttpMethod.Get && ReadFailure is { } status)
                throw new HttpRequestException("Cannot read tasks", null, status);

            if (request.Content != null)
            {
                var body = JsonSerializer.Deserialize<JsonElement>(await request.Content.ReadAsStringAsync(cancellationToken));
                Writes.Add(body.GetProperty("requestId").GetString()!);
                if (FailWrites) throw new HttpRequestException();
            }
            object payload = request.RequestUri.PathAndQuery switch
            {
                "/code/capabilities" => Access,
                "/code/sessions?origin=chat" => new CodeSessionList(Rows),
                "/code/sessions" => Created,
                _ => throw new InvalidOperationException()
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(payload, GaiaJson.Options)) };
        }
    }
}
