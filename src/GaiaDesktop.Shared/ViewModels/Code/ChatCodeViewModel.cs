using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using System.Net;
using System.Text.Json;

namespace GaiaDesktop.Shared.ViewModels.Code;

/// <summary>One visit to one personal conversation. Never infer a target or instructions from chat text.</summary>
public sealed class ChatCodeViewModel(CodeSessionsClient client, IGaiaEndpointProvider endpoint,
    IGaiaTokenProvider tokens) : ObservableObject
{
    private const string Suggestion = "prepare_code_task";
    private static readonly string[] TaskReads = ["list_code_targets", "list_code_tasks", "get_code_task_status", "get_code_task_results"];
    private static readonly string[] ConfirmedActions = ["start_code_task", "continue_code_task", "stop_code_task"];
    private static readonly string[] AutomaticActions = ["start_code_task_automatic", "continue_code_task_automatic", "stop_code_task_automatic"];
    private readonly string server = endpoint.ApiBaseUrl;
    private readonly long? generation = (tokens as IGaiaAuthorizationNotifications)?.AuthorizationGeneration;
    private sealed record Submission(string Target, string Prompt, string? Model, string? Draft);
    private (Submission Data, Guid Key)? retry;
    private string? submitted;
    private int visit;
    private bool refreshing;
    private ConversationViewModel? chat;

    public static bool ReservedTool(string name) => name is Suggestion or "gaiaCodeDelegation" or "gaiaCodeChat" ||
        TaskReads.Contains(name, StringComparer.Ordinal) || ConfirmedActions.Contains(name, StringComparer.Ordinal) ||
        AutomaticActions.Contains(name, StringComparer.Ordinal);

    private static bool Personal(ConversationViewModel conversation) =>
        !conversation.IsProjectChat &&
        string.IsNullOrWhiteSpace(conversation.AssistantId) && string.IsNullOrWhiteSpace(conversation.SourceConversationId) &&
        conversation.Source is not ("subagent" or "worker" or "workflow");

    public static bool Eligible(ConversationViewModel? conversation) =>
        conversation is { Id: null } && Personal(conversation) || PersonalId(conversation) != null;

    public static string? PersonalId(ConversationViewModel? conversation) =>
        conversation is { Id: { Length: > 0 and <= 100 } id } &&
        Personal(conversation) && !string.IsNullOrWhiteSpace(id)
            ? id : null;

    public bool Current => chat != null && Personal(chat) && (Origin == null || Origin == PersonalId(chat)) &&
        server == endpoint.ApiBaseUrl &&
        generation == (tokens as IGaiaAuthorizationNotifications)?.AuthorizationGeneration &&
        !string.IsNullOrWhiteSpace(tokens.GetAccessToken());

    public string? Origin { get; private set; }
    public CodeCapabilities? Access { get; private set; }
    public CodeSession[] Sessions { get; private set; } = [];
    public CodeSession? Latest => Sessions.FirstOrDefault();
    public ChatCodeDraft? Draft { get; private set; }
    public bool Starting { get; private set; }
    public bool Checked { get; private set; }
    public bool Suggestions { get; set; }
    public bool Controls { get; set; }
    public string? Notice { get; private set; }

    public bool CanPrepare => Current && Origin != null && Access is { CanCreate: true, Targets.Length: > 0 };

    public bool CanCreate => CanPrepare && Checked;

    public string PolicyHint => Access?.ChatTaskPolicy switch
    {
        "confirm" => "You’ll be asked to confirm before Assistant starts, continues or stops a task.",
        "automatic" => "Assistant can start, continue or stop a task without asking you to confirm again.",
        _ => "The server may allow Assistant to act without a second confirmation."
    };

    public string Guidance => Access switch
    {
        null => "Code is unavailable. Ask your administrator to enable GAIA Code for this account, then refresh.",
        { CanCreate: false } => "You can review tasks. Ask your administrator for permission to start one.",
        _ when Origin == null => "Choose tools for your first message. To start a task manually, send a message to save this chat.",
        { Targets.Length: > 0 } => "Only these instructions go to the selected repository. You can review changes in Code.",
        { CanManageRepositories: true } => "Open Code to add a repository from your linked GitHub account.",
        _ => "Ask your administrator to approve a repository for Code or check your linked GitHub account."
    };

    public string[] ToolsFor(ConversationViewModel current)
    {
        if (!ReferenceEquals(current, chat) || !Current || Access is not { CanCreate: true }) return [];
        List<string> names = [];
        if (Suggestions && Access.ChatDelegation) names.Add(Suggestion);
        if (Controls && Access.ChatTasks)
        {
            names.AddRange(TaskReads);
            // Distinct names bind the selected actions to the policy shown at opt-in.
            names.AddRange(Access.ChatTaskPolicy == "automatic" ? AutomaticActions : ConfirmedActions);
        }

        return [.. names];
    }

    public string[] ConfirmTools(ConversationViewModel current, string[] requested) =>
        Origin == null || Origin != PersonalId(current) ? [] :
            ToolsFor(current).Intersect(requested, StringComparer.Ordinal).ToArray();

    public void BindSavedConversation(ConversationViewModel conversation)
    {
        if (Origin != null || !ReferenceEquals(chat, conversation) || !Current ||
            PersonalId(conversation) is not { } id) return;

        // The server assigned the first ID to this same composer. Keep only its explicit opt-ins.
        visit++;
        refreshing = false;
        Origin = id;
    }

    public void Close()
    {
        visit++;
        chat = null;
        Origin = null;
        Access = null;
        Sessions = [];
        Draft = null;
        retry = null;
        submitted = null;
        Suggestions = Controls = Checked = refreshing = Starting = false;
        Notice = null;
        OnPropertyChanged(string.Empty);
    }

    public async Task RefreshAsync(ConversationViewModel conversation, IReadOnlyList<ChatMessageViewModel> messages,
        bool discover, CancellationToken token)
    {
        var id = PersonalId(conversation);
        if (!ReferenceEquals(chat, conversation) || Origin != null && Origin != id)
        {
            Close();
            chat = conversation;
            Origin = id;
            discover = true;
        }
        else if (Origin == null && id != null)
        {
            BindSavedConversation(conversation);
            discover |= Access == null;
        }

        if (!Current || !Eligible(conversation))
        {
            Close();
            return;
        }

        if (refreshing || Starting || (!discover && Access == null)) return;
        var ticket = visit;
        refreshing = true;
        try
        {
            var access = discover ? await client.RefreshCapabilitiesAsync(token) : Access;
            if (ticket != visit || token.IsCancellationRequested || !Current) return;
            var changedPolicy = access?.ChatTaskPolicy != Access?.ChatTaskPolicy;
            Access = access;
            if (access?.CanReview != true)
            {
                ClearResults();
                return;
            }

            if (!access.ChatDelegation || !access.CanCreate) Suggestions = false;
            if (changedPolicy || !access.ChatTasks || !access.CanCreate) Controls = false;
            if (changedPolicy) OnPropertyChanged(nameof(PolicyHint));
            if (id == null) return;

            var rows = await client.ListConversationAsync(id, token);
            if (ticket != visit || token.IsCancellationRequested || !Current) return;
            Sessions = rows.OrderByDescending(row => row.UpdatedAt).ToArray();
            Checked = true;
            Notice = null;
            var draft = access is { ChatDelegation: true, CanCreate: true } ? ChatCodeDraft.Latest(id, messages) : null;
            Draft = draft != null && draft.Id != submitted && !rows.Any(row => row.DraftId == draft.Id) ? draft : null;
        }
        catch (Exception error) when (Expected(error))
        {
            if (ticket != visit || token.IsCancellationRequested) return;
            if (LostAccess(error)) ClearResults();
            else
            {
                Checked = false;
                Notice = "Couldn’t refresh coding tasks. Retry to check their status.";
            }
        }
        finally
        {
            if (ticket == visit)
            {
                refreshing = false;
                if (!Current) Close();
                else OnPropertyChanged(string.Empty);
            }
        }
    }

    private void ClearResults()
    {
        Access = null;
        Sessions = [];
        Draft = null;
        Checked = Controls = Suggestions = false;
        Notice = null;
        retry = null;
    }

    public async Task<bool> StartAsync(CodeTarget target, string instructions, string? model, ChatCodeDraft? draft,
        CancellationToken token)
    {
        if (!CanCreate || Starting || Access?.Targets?.Contains(target) != true || draft != Draft ||
            string.IsNullOrWhiteSpace(instructions) || instructions.Length > 1500 ||
            model != null && !Access.GetModelChoices().Contains(model, StringComparer.Ordinal)) return false;

        var payload = new Submission(target.Id, instructions.Trim(), model, draft?.Id);
        var key = retry is { } prior && prior.Data == payload ? prior.Key : Guid.NewGuid();
        retry = (payload, key);
        var ticket = ++visit;
        refreshing = false;
        Starting = true;
        Notice = null;
        OnPropertyChanged(string.Empty);
        try
        {
            var result = await client.CreateConversationTaskAsync(key, Origin!, target.Id, payload.Prompt, model, draft?.Id, token);
            if (ticket != visit || token.IsCancellationRequested || !Current) return false;
            if (result.Origin != null && result.Origin != Origin || result.TargetId != null && result.TargetId != target.Id)
                throw new JsonException("Unexpected task binding.");

            // Mutations may omit conversation bindings. Only show rows from the filtered list.
            submitted = draft?.Id;
            Draft = null;
            retry = null;
            Notice = "Task started. Checking progress…";
            return true;
        }
        catch (Exception error) when (Expected(error))
        {
            if (ticket != visit || token.IsCancellationRequested) return false;
            if (LostAccess(error)) ClearResults();
            else Notice = "Couldn’t confirm the start. Refresh or retry the same instructions.";
            return false;
        }
        finally
        {
            if (ticket == visit)
            {
                Starting = false;
                if (!Current) Close();
                else OnPropertyChanged(string.Empty);
            }
        }
    }

    private static bool Expected(Exception error) => error is HttpRequestException or GaiaApiException or JsonException
        or OperationCanceledException or ArgumentException or InvalidOperationException or UriFormatException;

    private static bool LostAccess(Exception error) => error is
        GaiaApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound }
        or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden };
}
