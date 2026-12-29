using Gaia.Sdk.Conversations;
using Gaia.Sdk.Runs;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;
using Gaia.Sdk.Contracts.Models.Conversations;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Conversations;

namespace GaiaDesktop.Services.Conversations
{
    public class ConversationService : IConversationService, IConversationRecallNotifications
    {
        private const string TaskResultType = "task_result";
        private const string ToolInvocationType = "tool_invocation";

        public event EventHandler<bool>? RecallAvailabilityChanged;

        private readonly IConversationsClient _conversationsClient;
        private readonly ILoggerService _loggerService;
        private readonly IRunsClient? _runsClient;
        private readonly object _syncRoot = new();
        private long _userEventCursor;

        public long UserEventCursor
        {
            get
            {
                lock (_syncRoot)
                {
                    return _userEventCursor;
                }
            }
        }

        public ConversationService(IConversationsClient conversationsClient, ILoggerService loggerService, IRunsClient? runsClient = null)
        {
            _conversationsClient = conversationsClient;
            _loggerService = loggerService;
            _runsClient = runsClient;
        }

        public async Task EnsureHydratedCursorAsync(CancellationToken cancellationToken = default)
        {
            lock (_syncRoot)
            {
                _userEventCursor = 0;
            }

            await GetConversationsAsync();
        }

        public async Task<List<Conversation>> GetConversationsAsync(ConversationsFilter? filter = null)
        {
            try
            {
                var conversationListResponse = await _conversationsClient.GetConversationsAsync(filter);
                lock (_syncRoot)
                {
                    _userEventCursor = conversationListResponse.Continuation?.UserEvents?.Cursor ?? 0;
                }

                return conversationListResponse.Conversations;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get conversations from GAIA API.");

                throw;
            }
        }

        public async Task<ConversationRecallPreference> GetRecallPreferenceAsync()
        {
            try
            {
                return ObserveRecall(await _conversationsClient.GetRecallPreferenceAsync());
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get conversation recall preference from GAIA API.");
                throw;
            }
        }

        public async Task<ConversationRecallPreference> UpdateRecallPreferenceAsync(bool enabled)
        {
            try
            {
                return ObserveRecall(await _conversationsClient.UpdateRecallPreferenceAsync(enabled));
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to update conversation recall preference through GAIA API.");
                throw;
            }
        }

        private ConversationRecallPreference ObserveRecall(ConversationRecallPreference preference)
        {
            RecallAvailabilityChanged?.Invoke(this, preference.Enabled && preference.Available);

            return preference;
        }

        public async Task<List<ChatMessage>> GetMessagesByConversationIdAsync(string conversationId, bool includeIntermediate = false)
        {
            try
            {
                var messages = (await _conversationsClient.GetMessagesByConversationIdAsync(conversationId, includeIntermediate)).ToList();

                await RecoverVoiceTaskStatusAsync(conversationId, messages, CancellationToken.None);
                return messages;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get conversation messages from GAIA API.");

                throw;
            }
        }

        public Task<Conversation> SetPinAsync(string conversationId, bool pinned, long pinRevision, string? clientMutationId = null,
            CancellationToken cancellationToken = default) =>
            _conversationsClient.SetPinAsync(conversationId, pinned, pinRevision, clientMutationId, cancellationToken);

        public async Task<MessagePage> GetMessagePageAsync(string conversationId, MessagePageRequest options,
            CancellationToken cancellationToken = default)
        {
            var page = await _conversationsClient.GetMessagePageAsync(conversationId, options, cancellationToken);
            if (page.Messages.Any(message => message.ConversationId != conversationId || string.IsNullOrWhiteSpace(message.Id)))
                throw new InvalidDataException("Unexpected message in conversation history.");

            if (options.AnswerMessageId == null)
                await RecoverVoiceTaskStatusAsync(conversationId, page.Messages, cancellationToken);
            return page;
        }

        private async Task RecoverVoiceTaskStatusAsync(string conversationId, List<ChatMessage> messages, CancellationToken token)
        {
            if (_runsClient != null && messages.Any(message => message.Voice?.Kind == TaskResultType && message.Content.Any(item => item.Type == ToolInvocationType && item.Status is not ("completed" or "failed" or "rejected" or "denied" or "cancelled"))))
            {
                var pendingTools = messages.Where(message => message.Voice?.Kind == TaskResultType).SelectMany(message => message.Content).Where(item => item.Type == ToolInvocationType && item.Status == "requires_approval");

                foreach (var tool in pendingTools)
                    tool.ApprovalStatusUnavailable = true;

                try
                {
                    // The API offers at most 200 Runs and no cursor. Unmatched history remains explicitly unverified.
                    var runs = await _runsClient.ListRunsAsync(conversationId, 200, token);

                    foreach (var run in runs.Where(run => run.ConversationId == conversationId))
                    {
                        var known = messages.FirstOrDefault(message => message.Id == run.ResultMessageId && message.ConversationId == conversationId && message.Voice?.Kind == TaskResultType);

                        foreach (var tool in known?.Content.Where(item => item.Type == ToolInvocationType) ?? [])
                            tool.ApprovalStatusUnavailable = false;
                    }

                    foreach (var run in runs.Where(run => run.ConversationId == conversationId && run.Status is "completed" or "failed" or "cancelled"))
                    {
                        var message = messages.FirstOrDefault(message => message.Id == run.ResultMessageId && message.ConversationId == conversationId && message.Voice?.Kind == TaskResultType);

                        foreach (var tool in message?.Content.Where(item => item.Type == ToolInvocationType) ?? [])
                            tool.TerminalTaskStatus = run.Status;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _loggerService.Error(ex, "Failed to recover voice task history status.");
                }
            }
        }

        public async Task<Conversation?> CreateConversationAsync(CreateConversationParams parameters)
        {
            try
            {
                return await _conversationsClient.CreateConversationAsync(parameters);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to create conversation through GAIA API.");

                return null;
            }
        }

        public async Task<bool> UpdateConversationAsync(UpdateConversationParams parameters)
        {
            try
            {
                if (string.IsNullOrEmpty(parameters.Id))
                {
                    _loggerService.Warn("Conversation ID cannot be null or empty.");

                    return false;
                }

                return await _conversationsClient.UpdateConversationAsync(parameters);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to update conversation through GAIA API.");

                return false;
            }
        }

        public async Task<Conversation?> GetConversationByIdAsync(string conversationId)
        {
            try
            {
                return await _conversationsClient.GetConversationByIdAsync(conversationId);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get conversation by ID from GAIA API.");

                return null;
            }
        }

        public async Task<long?> MarkConversationReadAsync(string conversationId, long? readThroughSequence = null)
        {
            try
            {
                return await _conversationsClient.MarkConversationReadAsync(conversationId, readThroughSequence);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to mark conversation as read through GAIA API.");

                return null;
            }
        }

        public async Task<bool> DeleteConversationAsync(string conversationId)
        {
            try
            {
                return await _conversationsClient.DeleteConversationAsync(conversationId);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to delete conversation through GAIA API.");

                return false;
            }
        }
    }
}
