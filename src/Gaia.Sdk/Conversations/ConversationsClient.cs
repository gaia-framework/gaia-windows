using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Contracts.Models.Chat;
using Gaia.Sdk.Contracts.Models.Conversations;
using Gaia.Sdk.Contracts.Resources;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gaia.Sdk.Conversations;

public sealed class ConversationsClient : GaiaApiClient, IConversationsClient
{
    public ConversationsClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler) : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public async Task<ConversationListResponse> GetConversationsAsync(ConversationsFilter? filter = null, CancellationToken cancellationToken = default)
    {
        var queryParams = new List<string>();

        if (filter?.Source != null)
        {
            queryParams.Add($"source={Uri.EscapeDataString(filter.Source)}");
        }

        if (filter?.SourceConversationId != null)
        {
            queryParams.Add($"sourceConversationId={Uri.EscapeDataString(filter.SourceConversationId)}");
        }

        var path = queryParams.Count > 0 ? $"/conversations?{string.Join("&", queryParams)}" : "/conversations";
        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Get, path, null, token), cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);

        return DeserializeConversationListResponse(json);
    }

    public async Task<ConversationRecallPreference> GetRecallPreferenceAsync(CancellationToken cancellationToken = default)
    {
        return await GetJsonOrDefaultAsync<ConversationRecallPreference>("/conversations/recall/preferences", cancellationToken) ?? throw new InvalidOperationException("The conversation recall preference response was empty.");
    }

    public async Task<ConversationRecallPreference> UpdateRecallPreferenceAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        return await SendJsonOrDefaultAsync<ConversationRecallPreference>(HttpMethod.Patch, "/conversations/recall/preferences", new { enabled }, cancellationToken) ?? throw new InvalidOperationException("The conversation recall preference response was empty.");
    }

    public Task<IReadOnlyList<ChatMessage>> GetMessagesByConversationIdAsync(string conversationId, CancellationToken cancellationToken = default)
    {
        return GetMessagesByConversationIdAsync(conversationId, false, cancellationToken);
    }

    public async Task<IReadOnlyList<ChatMessage>> GetMessagesByConversationIdAsync(string conversationId, bool includeIntermediate, CancellationToken cancellationToken = default)
    {
        var query = includeIntermediate ? "?includeIntermediate=true" : string.Empty;
        var messages = await GetJsonOrDefaultAsync<List<ChatMessage>>($"/conversations/{Uri.EscapeDataString(conversationId)}/messages{query}", cancellationToken);

        return messages ?? new List<ChatMessage>();
    }

    public Task<Conversation> SetPinAsync(string conversationId, bool pinned, long pinRevision,
        string? clientMutationId = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentOutOfRangeException.ThrowIfNegative(pinRevision);
        return SendScopedAsync<Conversation>(HttpMethod.Put, $"/conversations/{Uri.EscapeDataString(conversationId)}/pin",
            new { pinned, pinRevision, clientMutationId }, cancellationToken);
    }

    public Task<MessagePage> GetMessagePageAsync(string conversationId, MessagePageRequest options,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Limit is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(options));
        var anchors = new[] { options.Before, options.After, options.AroundMessageId };
        if (anchors.Count(value => value != null) > 1 || anchors.Any(value => value != null && string.IsNullOrWhiteSpace(value)))
            throw new ArgumentException("Choose one nonempty page anchor.", nameof(options));
        if ((options.SourceConversationId != null || options.AnswerMessageId != null) &&
            (string.IsNullOrWhiteSpace(options.SourceConversationId) || string.IsNullOrWhiteSpace(options.AnswerMessageId)
            || options.AroundMessageId == null))
            throw new ArgumentException("A source preview requires the original answer and the cited message.", nameof(options));

        var query = new List<string> { $"limit={options.Limit}" };
        if (options.IncludeIntermediate)
            query.Add("includeIntermediate=true");
        Add("before", options.Before);
        Add("after", options.After);
        Add("aroundMessageId", options.AroundMessageId);
        Add("sourceConversationId", options.SourceConversationId);
        Add("answerMessageId", options.AnswerMessageId);
        return SendScopedAsync<MessagePage>(HttpMethod.Get,
            $"/conversations/{Uri.EscapeDataString(conversationId)}/messages/page?{string.Join("&", query)}", null, cancellationToken);

        void Add(string name, string? value)
        {
            if (value != null)
                query.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    public Task<Conversation?> CreateConversationAsync(CreateConversationParams parameters, CancellationToken cancellationToken = default)
    {
        var body = JsonSerializer.SerializeToNode(new
        {
            title = parameters.Title,
            model = parameters.Model ?? ModelConstants.DefaultChatModel,
            instructions = parameters.Instructions,
            tools = parameters.Tools,
            parameters.ProjectId,
            parameters.Source,
            parameters.SourceConversationId,
            parameters.Fresh,
            workUpdates = ValidateWorkUpdates(parameters.WorkUpdates),
            parameters.Delegation,
        }, GaiaJson.Options)!.AsObject();
        if (parameters.HasAssistantId && parameters.AssistantId != string.Empty)
        {
            body["assistantId"] = parameters.AssistantId;
        }

        return SendJsonOrDefaultAsync<Conversation>(HttpMethod.Post, "/conversations", body, cancellationToken);
    }

    public async Task<bool> UpdateConversationAsync(UpdateConversationParams parameters, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(parameters.Id))
        {
            return false;
        }

        var body = new JsonObject();
        if (parameters.Title is not null) body["title"] = parameters.Title;
        if (parameters.Model is not null) body["model"] = parameters.Model;
        if (parameters.HasInstructions) body["instructions"] = parameters.Instructions;
        if (parameters.Fresh is bool fresh) body["fresh"] = fresh;
        if (ValidateWorkUpdates(parameters.WorkUpdates) is { } workUpdates)
            body["workUpdates"] = workUpdates;

        if (parameters.HasDelegation) body["delegation"] = JsonSerializer.SerializeToNode(parameters.Delegation, GaiaJson.Options);
        await SendForSuccessAsync(HttpMethod.Put, $"/conversations/{Uri.EscapeDataString(parameters.Id)}", body, cancellationToken);

        return true;
    }

    private static string? ValidateWorkUpdates(string? value) =>
        value is null or "inherit" or "on_request" ? value :
            throw new ArgumentException("Choose inherit or on_request for work updates.", nameof(value));

    public Task<Conversation?> GetConversationByIdAsync(string conversationId, CancellationToken cancellationToken = default)
    {
        return GetJsonOrDefaultAsync<Conversation>($"/conversations/{Uri.EscapeDataString(conversationId)}", cancellationToken);
    }

    public async Task<long?> MarkConversationReadAsync(string conversationId, long? readThroughSequence = null, CancellationToken cancellationToken = default)
    {
        var body = new
        {
            readThroughSequence,
        };
        var result = await SendJsonOrDefaultAsync<MarkConversationReadResponseDto>(HttpMethod.Post, $"/conversations/{Uri.EscapeDataString(conversationId)}/read", body, cancellationToken);

        return result?.LastReadMessageSequence;
    }

    public Task UpdateConversationModelAsync(string conversationId, string model, CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Patch, $"/conversations/{Uri.EscapeDataString(conversationId)}/model", new { model }, cancellationToken: cancellationToken);

    public Task ClearConversationContextAsync(string conversationId, CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Post, $"/conversations/{Uri.EscapeDataString(conversationId)}/clear", cancellationToken: cancellationToken);

    public async Task<bool> DeleteConversationAsync(string conversationId, CancellationToken cancellationToken = default)
    {
        await SendForSuccessAsync(HttpMethod.Delete, $"/conversations/{Uri.EscapeDataString(conversationId)}", cancellationToken: cancellationToken);

        return true;
    }

    private static ConversationListResponse DeserializeConversationListResponse(string json)
    {
        using var document = JsonDocument.Parse(json);

        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            return new ConversationListResponse
            {
                Conversations = JsonSerializer.Deserialize<List<Conversation>>(json, GaiaJson.Options) ?? new List<Conversation>(),
                Continuation = new HydrationContinuation
                {
                    UserEvents = new UserEventContinuation
                    {
                        Cursor = 0,
                    },
                },
            };
        }

        return JsonSerializer.Deserialize<ConversationListResponse>(json, GaiaJson.Options) ?? new ConversationListResponse();
    }
}
