using System.Net.WebSockets;
using Gaia.Sdk.Authentication;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Events;
using Gaia.Sdk.Contracts.Models.Notifications;
using GaiaDesktop.Shared.Models.Session;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Authentication;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.Services.Session;

namespace GaiaDesktop.Services.Session
{
    public sealed class UserSessionService : IUserSessionService, IDisposable
    {
        private const string NotificationType = "notification";
        private const string PayloadKey = "payload";

        private static readonly TimeSpan[] RetryDelays =
        {
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(5),
        };
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };
        private static readonly JsonSerializerOptions SessionMessageJsonOptions = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };
        private readonly IAppSettingsService _appSettingsService;
        private readonly ITokenStorageService _tokenStorageService;
        private readonly IUserSettingsService _userSettingsService;
        private readonly IConversationService _conversationService;
        private readonly IEventAggregator _eventAggregator;
        private readonly INotificationService _notificationService;
        private readonly ILoggerService _loggerService;
        private readonly object _syncRoot = new();
        private readonly SemaphoreSlim _sendGate = new(1, 1);
        private readonly WebSocketRenewalFactory? _renewalFactory;
        private CancellationTokenSource? _lifecycleCts;
        private Task? _lifecycleTask;
        private ClientWebSocket? _socket;
        private CancellationToken _presenceToken;
        private string _sessionId = Guid.NewGuid().ToString();
        private string? _activeConversationId;
        private DateTimeOffset _lastInteractionAt = DateTimeOffset.UtcNow;
        private DateTimeOffset _lastPresenceUpdateAt = DateTimeOffset.MinValue;
        private int _presenceSequence;
        private long _lastConversationUserEventSequence;
        private long _lastNotificationUserEventSequence;
        private long _lastInsightUserEventSequence;
        private bool _windowActive = true;
        private bool _windowVisible = true;
        private bool _disposed;
        private UserSessionConnectionState _connectionState = UserSessionConnectionState.Closed;

        public UserSessionService(
            IAppSettingsService appSettingsService,
            ITokenStorageService tokenStorageService,
            IUserSettingsService userSettingsService,
            IConversationService conversationService,
            IEventAggregator eventAggregator,
            INotificationService notificationService,
            ILoggerService loggerService,
            WebSocketRenewalFactory? renewalFactory = null)
        {
            _appSettingsService = appSettingsService;
            _tokenStorageService = tokenStorageService;
            _userSettingsService = userSettingsService;
            _conversationService = conversationService;
            _eventAggregator = eventAggregator;
            _notificationService = notificationService;
            _loggerService = loggerService;
            _renewalFactory = renewalFactory;
        }

        public event EventHandler<UserSessionConnectionStateChangedEvent>? ConnectionStateChanged;

        public UserSessionConnectionState ConnectionState
        {
            get
            {
                lock (_syncRoot)
                {
                    return _connectionState;
                }
            }
        }

        public string? ActiveConversationId
        {
            get
            {
                lock (_syncRoot)
                {
                    return _activeConversationId;
                }
            }
        }

        public Task EnsureStartedAsync()
        {
            ThrowIfDisposed();
            lock (_syncRoot)
            {
                if (_lifecycleTask is { IsCompleted: false })
                {
                    return Task.CompletedTask;
                }

                _lifecycleCts = new CancellationTokenSource();
                _lifecycleTask = RunLifecycleAsync(_lifecycleCts.Token);

                return Task.CompletedTask;
            }
        }

        public async Task StopAsync()
        {
            CancellationTokenSource? lifecycleCts;
            Task? lifecycleTask;
            ClientWebSocket? socket;
            lock (_syncRoot)
            {
                lifecycleCts = _lifecycleCts;
                lifecycleTask = _lifecycleTask;
                socket = _socket;
                _lifecycleCts = null;
                _lifecycleTask = null;
                _socket = null;
                _presenceToken = default;
                _sessionId = Guid.NewGuid().ToString();
                _lastInsightUserEventSequence = 0;
            }

            lifecycleCts?.Cancel();

            if (socket != null)
            {
                await CloseSocketQuietlyAsync(socket);
                socket.Dispose();
            }

            if (lifecycleTask != null)
            {
                try
                {
                    await lifecycleTask;
                }
                catch (OperationCanceledException)
                {
                    // Stopping the session cancels the lifecycle task.
                }
            }

            SetConnectionState(UserSessionConnectionState.Closed);
        }

        public async Task ReconnectAsync()
        {
            await StopAsync();
            await EnsureStartedAsync();
        }

        public void SetActiveConversation(string? conversationId)
        {
            bool changed;
            lock (_syncRoot)
            {
                changed = !string.Equals(_activeConversationId, conversationId, StringComparison.Ordinal);
                _activeConversationId = conversationId;
            }

            if (changed)
            {
                _ = SendPresenceChangeAsync(force: true);
            }
        }

        public void SetWindowActive(bool isActive)
        {
            bool changed;
            lock (_syncRoot)
            {
                changed = _windowActive != isActive;
                _windowActive = isActive;
            }

            if (changed)
            {
                _ = SendPresenceChangeAsync(force: true);
            }
        }

        public void SetWindowVisible(bool isVisible)
        {
            bool changed;
            lock (_syncRoot)
            {
                changed = _windowVisible != isVisible;
                _windowVisible = isVisible;
            }

            if (changed)
            {
                _ = SendPresenceChangeAsync(force: true);
            }
        }

        public void ReportInteraction()
        {
            lock (_syncRoot)
            {
                _lastInteractionAt = DateTimeOffset.UtcNow;
            }

            _ = SendPresenceChangeAsync(force: false);
        }

        private async Task SendPresenceChangeAsync(bool force)
        {
            ClientWebSocket? socket;
            CancellationToken cancellationToken;
            lock (_syncRoot)
            {
                socket = _socket;
                cancellationToken = _presenceToken;
            }

            if (socket == null)
            {
                return;
            }

            try
            {
                await SendPresenceUpdateAsync(socket, "presence.update", force, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The connection closed before this update could be sent.
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to send user session presence update");
            }
        }

        private async Task RunLifecycleAsync(CancellationToken cancellationToken)
        {
            var retryAttempt = 0;

            while (!cancellationToken.IsCancellationRequested)
            {
                var authorizationGeneration = _renewalFactory?.Generation ?? 0;
                var token = _tokenStorageService.GetToken();

                if (string.IsNullOrWhiteSpace(token))
                {
                    SetConnectionState(UserSessionConnectionState.Closed);
                    await DelayBeforeRetryAsync(retryAttempt, cancellationToken);
                    retryAttempt += 1;
                    continue;
                }

                ClientWebSocket? socket = null;
                WebSocketRenewalClient? renewal = null;

                try
                {
                    socket = new ClientWebSocket();
                    socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");
                    SetConnectionState(UserSessionConnectionState.Connecting);
                    await socket.ConnectAsync(BuildSessionUri(), cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();

                    var connectedSocket = socket;
                    renewal = _renewalFactory?.Create((payload, ct) => SendJsonAsync(connectedSocket, payload, ct), connectedSocket.Abort, token, authorizationGeneration);
                    using var presenceCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    lock (_syncRoot)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        if (_lifecycleCts?.Token != cancellationToken)
                            throw new OperationCanceledException(cancellationToken);

                        _socket = socket;
                        _presenceToken = presenceCts.Token;
                        _sessionId = Guid.NewGuid().ToString();
                        _presenceSequence = 0;
                        _lastPresenceUpdateAt = DateTimeOffset.MinValue;
                    }

                    Task? heartbeatTask = null;
                    try
                    {
                        SetConnectionState(UserSessionConnectionState.Open);
                        retryAttempt = 0;
                        await SendUserEventsSubscribeAsync(cancellationToken);
                        await SendPresenceUpdateAsync(socket, "presence.hello", force: true, cancellationToken);

                        heartbeatTask = RunHeartbeatLoopAsync(socket, presenceCts.Token);
                        await ReceiveLoopAsync(socket, renewal, cancellationToken);
                    }
                    finally
                    {
                        // Automatic reconnects share a lifecycle, but each socket owns its pending presence sends.
                        await presenceCts.CancelAsync();

                        try
                        {
                            // The initial subscription or hello may have failed before the heartbeat started.
                            if (heartbeatTask != null)
                                await heartbeatTask;
                        }
                        catch (OperationCanceledException)
                        {
                            // The session shutdown also stops its heartbeat.
                        }
                        catch (WebSocketException)
                        {
                            // The heartbeat can lose its socket during teardown.
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (WebSocketException ex)
                {
                    _loggerService.Warn($"User session websocket disconnected: {ex.Message}");
                }
                catch (Exception ex)
                {
                    _loggerService.Error(ex, "User session websocket lifecycle error");
                }
                finally
                {
                    renewal?.Dispose();

                    if (socket != null)
                    {
                        await CloseSocketQuietlyAsync(socket);
                        socket.Dispose();
                    }

                    lock (_syncRoot)
                    {
                        if (ReferenceEquals(_socket, socket))
                        {
                            _socket = null;
                            _presenceToken = default;
                        }
                    }

                    SetConnectionState(UserSessionConnectionState.Closed);
                }

                if (!cancellationToken.IsCancellationRequested)
                {
                    await DelayBeforeRetryAsync(retryAttempt, cancellationToken);
                    retryAttempt += 1;
                }
            }
        }

        private async Task ReceiveLoopAsync(ClientWebSocket socket, WebSocketRenewalClient? renewal, CancellationToken cancellationToken)
        {
            var buffer = new byte[16 * 1024];

            while (!cancellationToken.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                using var messageBuffer = new MemoryStream();
                WebSocketReceiveResult? result;
                do
                {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);

                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    messageBuffer.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                if (result.MessageType != WebSocketMessageType.Text)
                {
                    continue;
                }

                var payload = Encoding.UTF8.GetString(messageBuffer.ToArray());
                using var parsed = JsonDocument.Parse(payload);

                if (renewal?.Consume(parsed.RootElement) == true)
                    continue;

                await HandleIncomingMessageAsync(payload, cancellationToken);
            }
        }

        private async Task HandleIncomingMessageAsync(string rawMessage, CancellationToken cancellationToken)
        {
            try
            {
                using var document = JsonDocument.Parse(rawMessage);
                var root = document.RootElement;

                if (!root.TryGetProperty("type", out var typeProperty))
                {
                    return;
                }

                var messageType = typeProperty.GetString();

                switch (messageType)
                {
                    case "ack":
                        HandleAckMessage(root);
                        return;
                    case "error":
                        HandleErrorMessage(root);
                        return;
                    case "user_events.event":
                        await HandleUserEventMessageAsync(root, cancellationToken);
                        return;
                    default:
                        return;
                }
            }
            catch (JsonException ex)
            {
                _loggerService.Warn($"Ignoring malformed user session message: {ex.Message}");
            }
        }

        private void HandleErrorMessage(JsonElement root)
        {
            if (!root.TryGetProperty(PayloadKey, out var payload) || !payload.TryGetProperty("message", out var message))
            {
                return;
            }

            _loggerService.Warn($"User session websocket error: {message.GetString()}");
        }

        private void HandleAckMessage(JsonElement root)
        {
            if (!root.TryGetProperty(PayloadKey, out var payload))
            {
                return;
            }

            var ackedType = payload.TryGetProperty("ackedType", out var ackedTypeProperty) ? ackedTypeProperty.GetString() : null;
            var accepted = payload.TryGetProperty("accepted", out var acceptedProperty) && acceptedProperty.ValueKind == JsonValueKind.True;
            var reason = payload.TryGetProperty("reason", out var reasonProperty) && reasonProperty.ValueKind != JsonValueKind.Null ? reasonProperty.GetString() : null;

            if (string.IsNullOrWhiteSpace(ackedType) || !ackedType.StartsWith("presence.", StringComparison.Ordinal))
            {
                return;
            }

            if (!accepted)
            {
                _loggerService.Warn($"User session presence snapshot rejected for '{ackedType}': {reason ?? "unknown"}");
            }
        }

        private async Task HandleUserEventMessageAsync(JsonElement root, CancellationToken cancellationToken)
        {
            if (!root.TryGetProperty(PayloadKey, out var payload) || !payload.TryGetProperty("event", out var eventElement))
            {
                return;
            }

            var replayed = payload.TryGetProperty("replayed", out var replayedProperty) && replayedProperty.ValueKind == JsonValueKind.True;
            var sequence = eventElement.TryGetProperty("sequence", out var sequenceProperty) && sequenceProperty.TryGetInt64(out var parsedSequence) ? parsedSequence : 0;
            var family = eventElement.TryGetProperty("family", out var familyProperty) ? familyProperty.GetString() : null;

            if (sequence > 0 && !string.IsNullOrWhiteSpace(family))
            {
                lock (_syncRoot)
                {
                    if (string.Equals(family, "conversation", StringComparison.Ordinal))
                    {
                        _lastConversationUserEventSequence = Math.Max(_lastConversationUserEventSequence, sequence);
                    }
                    else if (string.Equals(family, NotificationType, StringComparison.Ordinal))
                    {
                        _lastNotificationUserEventSequence = Math.Max(_lastNotificationUserEventSequence, sequence);
                    }
                }
            }

            if (!eventElement.TryGetProperty("type", out var eventTypeProperty))
            {
                return;
            }

            var eventType = eventTypeProperty.GetString();

            if (!eventElement.TryGetProperty(PayloadKey, out var eventPayload))
            {
                return;
            }

            switch (eventType)
            {
                case "activity.changed" when !cancellationToken.IsCancellationRequested:
                    if (_notificationService is IActivityUpdates activity)
                        activity.InvalidateActivity();
                    break;
                case "insight.changed" when family == "insight" && sequence > 0:
                    if (InsightInvalidation(eventPayload) is not { } change)
                        break;

                    lock (_syncRoot)
                    {
                        if (sequence <= _lastInsightUserEventSequence || cancellationToken.IsCancellationRequested)
                            break;

                        _lastInsightUserEventSequence = sequence;
                    }

                    // Hints carry no presentation data. Replays only invalidate the owner's active view.
                    if (_notificationService is IInsightUpdates updates)
                        updates.InvalidateInsights(change);

                    break;
                case "conversation.metadata.updated":
                    await HandleConversationUpdatedAsync(eventPayload);
                    break;
                case "conversation.deleted":
                    HandleConversationDeleted(eventPayload);
                    break;
                case "notification.created":
                    HandleNotificationCreated(eventPayload, replayed);
                    break;
                case "notification.updated":
                    HandleNotificationUpdated(eventPayload);
                    break;
                case "notification.all_read":
                    HandleNotificationsAllRead(eventPayload);
                    break;
                case "notification.read":
                    HandleNotificationReadState(eventPayload, true);
                    break;
                case "notification.unread":
                    HandleNotificationReadState(eventPayload, false);
                    break;
                case "notification.archived":
                    HandleNotificationArchivedState(eventPayload, true);
                    break;
                case "notification.deleted":
                    HandleNotificationDeleted(eventPayload);
                    break;
            }
        }

        internal static InsightChange? InsightInvalidation(JsonElement payload)
        {
            if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("reason", out var value)
                || value.ValueKind != JsonValueKind.String)
                return null;

            return value.GetString() switch
            {
                "items" => InsightChange.Items,
                "preferences" => InsightChange.Preferences,
                "review" => InsightChange.Review,
                "withdrawal" => InsightChange.Withdrawal,
                _ => null
            };
        }

        private async Task HandleConversationUpdatedAsync(JsonElement payload)
        {
            var conversationId = payload.TryGetProperty("conversationId", out var conversationIdProperty) ? conversationIdProperty.GetString() : null;

            if (string.IsNullOrWhiteSpace(conversationId))
            {
                return;
            }

            if (payload.TryGetProperty("summary", out var summary))
            {
                _eventAggregator.PublishChatUpdated(new ChatUpdatedEvent { Conversation = MapConversationSummary(summary), });

                return;
            }

            var conversation = await _conversationService.GetConversationByIdAsync(conversationId);

            if (conversation == null)
            {
                return;
            }

            _eventAggregator.PublishChatUpdated(new ChatUpdatedEvent { Conversation = ConversationDto.FromConversation(conversation), });
        }

        private void HandleConversationDeleted(JsonElement payload)
        {
            var conversationId = payload.TryGetProperty("conversationId", out var conversationIdProperty) ? conversationIdProperty.GetString() : null;

            if (string.IsNullOrWhiteSpace(conversationId))
            {
                return;
            }

            _eventAggregator.PublishConversationDeleted(new ConversationDeletedEvent(conversationId));
        }

        private void HandleNotificationCreated(JsonElement payload, bool replayed)
        {
            if (!payload.TryGetProperty(NotificationType, out var notificationElement))
            {
                return;
            }

            var notification = Deserialize<NotificationItem>(notificationElement);

            if (notification == null)
            {
                return;
            }

            _notificationService.ApplyCreated(notification, replayed, IsWindowActive(), ActiveConversationId);
        }

        private void HandleNotificationUpdated(JsonElement payload)
        {
            if (!payload.TryGetProperty(NotificationType, out var notificationElement))
            {
                return;
            }

            var notification = Deserialize<NotificationItem>(notificationElement);

            if (notification == null)
            {
                return;
            }

            _notificationService.ApplyUpdated(notification);
        }

        private void HandleNotificationReadState(JsonElement payload, bool isRead)
        {
            var notificationId = payload.TryGetProperty("notificationId", out var notificationIdProperty) ? notificationIdProperty.GetString() : null;
            var updatedAt = payload.TryGetProperty("updatedAt", out var updatedAtProperty) ? ParseDateTimeOffset(updatedAtProperty.GetString()) : null;

            if (string.IsNullOrWhiteSpace(notificationId) || updatedAt == null)
            {
                return;
            }

            _notificationService.ApplyReadState(notificationId, isRead, updatedAt.Value);
        }

        private void HandleNotificationsAllRead(JsonElement payload)
        {
            var updatedAt = payload.TryGetProperty("updatedAt", out var updatedAtProperty) ? ParseDateTimeOffset(updatedAtProperty.GetString()) : null;
            var unreadCount = payload.TryGetProperty("unreadCount", out var unreadCountProperty) && unreadCountProperty.TryGetInt32(out var parsedUnreadCount) ? parsedUnreadCount : 0;

            if (updatedAt == null)
            {
                return;
            }

            _notificationService.ApplyAllRead(updatedAt.Value, unreadCount);
        }

        private void HandleNotificationArchivedState(JsonElement payload, bool isArchived)
        {
            var notificationId = payload.TryGetProperty("notificationId", out var notificationIdProperty) ? notificationIdProperty.GetString() : null;
            var updatedAt = payload.TryGetProperty("updatedAt", out var updatedAtProperty) ? ParseDateTimeOffset(updatedAtProperty.GetString()) : null;

            if (string.IsNullOrWhiteSpace(notificationId) || updatedAt == null)
            {
                return;
            }

            _notificationService.ApplyArchivedState(notificationId, isArchived, updatedAt.Value);
        }

        private void HandleNotificationDeleted(JsonElement payload)
        {
            var notificationId = payload.TryGetProperty("notificationId", out var notificationIdProperty) ? notificationIdProperty.GetString() : null;

            if (string.IsNullOrWhiteSpace(notificationId))
            {
                return;
            }

            _notificationService.ApplyDeleted(notificationId);
        }

        private bool IsWindowActive()
        {
            lock (_syncRoot)
            {
                return _windowActive;
            }
        }

        private static T? Deserialize<T>(JsonElement element)
        {
            return JsonSerializer.Deserialize<T>(element.GetRawText(), JsonOptions);
        }

        private static DateTimeOffset? ParseDateTimeOffset(string? rawValue)
        {
            if (DateTimeOffset.TryParse(rawValue, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }

            return null;
        }

        private static long? ParseNullableInt64(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var numericValue))
            {
                return numericValue;
            }

            if (element.ValueKind == JsonValueKind.String && long.TryParse(element.GetString(), out numericValue))
            {
                return numericValue;
            }

            return null;
        }

        internal static ConversationDto MapConversationSummary(JsonElement summary)
        {
            var createdAt = summary.TryGetProperty("createdAt", out var createdAtProperty) ? ParseDateTimeOffset(createdAtProperty.GetString()) : null;
            var lastActivityAt = summary.TryGetProperty("lastActivityAt", out var lastActivityAtProperty) ? ParseDateTimeOffset(lastActivityAtProperty.GetString()) : null;
            var summaryVersion = summary.TryGetProperty("summaryVersion", out var summaryVersionProperty) ? ParseNullableInt64(summaryVersionProperty) : null;
            var lastReadSequence = summary.TryGetProperty("lastReadMessageSequence", out var lastReadSequenceProperty) ? ParseNullableInt64(lastReadSequenceProperty) : null;
            var latestMessageSequence = summary.TryGetProperty("latestMessageSequence", out var latestMessageSequenceProperty) ? ParseNullableInt64(latestMessageSequenceProperty) : null;

            var conversation = new ConversationDto
            {
                Id = summary.TryGetProperty("id", out var idProperty) ? idProperty.GetString() ?? string.Empty : string.Empty,
                Title = summary.TryGetProperty("title", out var titleProperty) ? titleProperty.GetString() ?? string.Empty : string.Empty,
                CreatedAt = createdAt?.UtcDateTime ?? default,
                LastActivityAt = lastActivityAt?.UtcDateTime,
                LastActivityType = summary.TryGetProperty("lastActivityType", out var lastActivityTypeProperty) ? lastActivityTypeProperty.GetString() : null,
                SummaryVersion = summaryVersion,
                PinRevision = summary.TryGetProperty("pinRevision", out var revision) && summary.TryGetProperty("pinnedAt", out _)
                    ? ParseNullableInt64(revision) : null,
                PinnedAt = summary.TryGetProperty("pinnedAt", out var pinnedAt) ? ParseDateTimeOffset(pinnedAt.GetString()) : null,
                MessagePagingSupported = summary.TryGetProperty("messagePagingSupported", out var paging) &&
                    paging.ValueKind is JsonValueKind.True or JsonValueKind.False ? paging.GetBoolean() : null,
                LastReadMessageSequence = lastReadSequence,
                LatestMessageSequence = latestMessageSequence,
                Model = summary.TryGetProperty("model", out var modelProperty) ? modelProperty.GetString() ?? string.Empty : string.Empty,
                AssistantId = summary.TryGetProperty("assistantId", out var assistantProperty) ? assistantProperty.GetString() : null,
                Source = summary.TryGetProperty("source", out var sourceProperty) ? sourceProperty.GetString() : null,
                SourceConversationId = summary.TryGetProperty("sourceConversationId", out var sourceConversationIdProperty) ? sourceConversationIdProperty.GetString() : null,
            };

            if (summary.TryGetProperty("hasUnread", out var unread) && unread.ValueKind is JsonValueKind.True or JsonValueKind.False)
                conversation.HasUnread = unread.GetBoolean();

            if (summary.TryGetProperty("fresh", out var fresh) && fresh.ValueKind is JsonValueKind.True or JsonValueKind.False)
                conversation.Fresh = fresh.GetBoolean();

            if (summary.TryGetProperty("workUpdates", out var updates) && updates.ValueKind == JsonValueKind.String)
                conversation.WorkUpdates = updates.GetString();

            if (summary.TryGetProperty("projectId", out var project) && project.ValueKind is JsonValueKind.String or JsonValueKind.Null)
                conversation.ProjectId = project.GetString();

            return conversation;
        }

        private async Task RunHeartbeatLoopAsync(ClientWebSocket socket, CancellationToken cancellationToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(12));

            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await SendPresenceUpdateAsync(socket, "presence.heartbeat", force: true, cancellationToken);
            }
        }

        private Task SendUserEventsSubscribeAsync(CancellationToken cancellationToken)
        {
            long conversationCursor;
            long notificationCursor;
            long insightCursor;
            lock (_syncRoot)
            {
                conversationCursor = Math.Max(_lastConversationUserEventSequence, _conversationService.UserEventCursor);
                notificationCursor = Math.Max(_lastNotificationUserEventSequence, _notificationService.UserEventCursor);
                insightCursor = _lastInsightUserEventSequence;
            }

            var cursors = new Dictionary<string, long> { ["insight"] = insightCursor };

            if (conversationCursor > 0)
            {
                cursors["conversation"] = conversationCursor;
            }

            if (notificationCursor > 0)
            {
                cursors[NotificationType] = notificationCursor;
            }

            var envelope = new
            {
                type = "user_events.subscribe",
                payload = new
                {
                    cursors
                }
            };

            return SendJsonAsync(envelope, cancellationToken);
        }

        private async Task SendPresenceUpdateAsync(ClientWebSocket socket, string messageType, bool force, CancellationToken cancellationToken)
        {
            object envelope;
            lock (_syncRoot)
            {
                if (!ReferenceEquals(_socket, socket) || socket.State != WebSocketState.Open)
                {
                    return;
                }

                var now = DateTimeOffset.UtcNow;

                if (!force && messageType == "presence.update" && now - _lastPresenceUpdateAt < TimeSpan.FromSeconds(5))
                {
                    return;
                }

                _presenceSequence += 1;
                _lastPresenceUpdateAt = now;

                var isVisible = _windowVisible;
                var hasFocus = isVisible && _windowActive;
                string appState;
                if (!isVisible)
                    appState = "background";
                else if (hasFocus)
                    appState = "foreground";
                else
                    appState = "inactive";
                var visibilityState = isVisible ? "visible" : "hidden";
                envelope = new
                {
                    type = messageType,
                    payload = new
                    {
                        deviceId = GetOrCreateDeviceId(),
                        sessionId = _sessionId,
                        platform = "winui",
                        clientClass = "desktop",
                        appState,
                        activeConversationId = _activeConversationId,
                        visibilityState,
                        hasFocus,
                        lastInteractionAt = FormatPresenceTimestamp(_lastInteractionAt),
                        seq = _presenceSequence,
                    }
                };
            }

            await SendJsonAsync(socket, envelope, cancellationToken);
        }

        private Task SendJsonAsync(object payload, CancellationToken cancellationToken)
        {
            ClientWebSocket? socket;
            lock (_syncRoot)
            {
                socket = _socket;
            }

            return socket == null ? Task.CompletedTask : SendJsonAsync(socket, payload, cancellationToken);
        }

        private async Task SendJsonAsync(ClientWebSocket socket, object payload, CancellationToken cancellationToken)
        {
            if (socket.State != WebSocketState.Open)
            {
                return;
            }

            var json = JsonSerializer.Serialize(payload, SessionMessageJsonOptions);
            var bytes = Encoding.UTF8.GetBytes(json);
            await _sendGate.WaitAsync(cancellationToken);

            try
            {
                if (socket.State == WebSocketState.Open)
                    await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancellationToken);
            }
            finally
            {
                _sendGate.Release();
            }
        }

        private Uri BuildSessionUri()
        {
            var apiUri = new Uri(_appSettingsService.ApiBaseUrl, UriKind.Absolute);
            var websocketScheme = string.Equals(apiUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
            var builder = new UriBuilder(apiUri)
            {
                Scheme = websocketScheme,
                Port = apiUri.IsDefaultPort ? -1 : apiUri.Port,
                Path = "/session",
                Query = _renewalFactory == null ? "platform=winui" : "platform=winui&authRenewal=1"
            };

            return builder.Uri;
        }

        private string GetOrCreateDeviceId()
        {
            var existing = _userSettingsService.Get<string>(UserSettings.SessionDeviceId, string.Empty);

            if (!string.IsNullOrWhiteSpace(existing))
            {
                return existing;
            }

            var created = Guid.NewGuid().ToString();
            _userSettingsService.Set(UserSettings.SessionDeviceId, created);

            return created;
        }

        private static string FormatPresenceTimestamp(DateTimeOffset value)
        {
            return value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        }

        private void SetConnectionState(UserSessionConnectionState state)
        {
            bool changed;
            lock (_syncRoot)
            {
                changed = _connectionState != state;
                _connectionState = state;
            }

            if (!changed)
            {
                return;
            }

            ConnectionStateChanged?.Invoke(this, new UserSessionConnectionStateChangedEvent(state));
        }

        private static async Task DelayBeforeRetryAsync(int retryAttempt, CancellationToken cancellationToken)
        {
            var delay = RetryDelays[Math.Min(retryAttempt, RetryDelays.Length - 1)];
            await Task.Delay(delay, cancellationToken);
        }

        private static async Task CloseSocketQuietlyAsync(ClientWebSocket socket)
        {
            try
            {
                if (socket.State == WebSocketState.Open || socket.State == WebSocketState.CloseReceived)
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing user session socket", CancellationToken.None);
                }
            }
            catch
            {
                // A peer may disconnect before the close handshake finishes. Disposal still runs.
            }
        }

        private void ThrowIfDisposed()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _ = StopAsync();
            GC.SuppressFinalize(this);
        }
    }
}
