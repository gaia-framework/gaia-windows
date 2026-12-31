using Gaia.Sdk.Runs;
using Gaia.Sdk.Media;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Events;
using Gaia.Sdk.Contracts.Models.Chat;
using Gaia.Sdk.Contracts.Models.Model;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Models.Settings;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.Services.Runs;
using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace GaiaDesktop.Services.Runs
{
    public partial class RunService : IRunService
    {
        private const string AssistantRole = "assistant";
        private const string AudioType = "audio";
        private const string CancelledEvent = "run.cancelled";
        private const string CancelledStatus = "cancelled";
        private const string CompletedEvent = "run.completed";
        private const string CompletedStatus = "completed";
        private const string ContentItemIdKey = "contentItemId";
        private const string CreatedEvent = "run.created";
        private const string ErrorType = "error";
        private const string FailedEvent = "run.failed";
        private const string FailedStatus = "failed";
        private const string IntermediateTextType = "intermediate_text";
        private const string PendingStatus = "pending";
        private const string ReasoningTextType = "reasoning_text";
        private const string RunningStatus = "running";
        private const string VideoType = "video";
        private const string WaitingForApprovalStatus = "waiting_for_approval";

        public event EventHandler<ActiveRunRegisteredEventArgs>? ActiveRunRegistered;
        public event EventHandler<RunMetadataUpdate>? RunMetadataChanged;

        public Task<IReadOnlyList<RunDto>> ListConversationRunsAsync(string conversationId, CancellationToken cancellationToken = default) =>
            _runsClient.ListRunsAsync(conversationId, 200, cancellationToken);

        public Task<RunDto> GetRunMetadataAsync(string runId, CancellationToken cancellationToken = default) =>
            _runsClient.GetRunAsync(runId, cancellationToken);

        private readonly IImageFileService _imageFileService;
        private readonly IModelManagerService? _modelManager;
        private readonly MediaCreationClient? _mediaCreation;
        private readonly IUserSettingsService _userSettingsService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IRunsClient _runsClient;
        private readonly ILoggerService _loggerService;
        private readonly ConcurrentDictionary<string, string> _activeRunsByConversation = new();
        private readonly ConcurrentDictionary<string, byte> _pausedRunIds = new();
        private readonly ConcurrentDictionary<(string RunId, string RequestId), RunApprovalSubmissionState> _approvalSubmissions = new();
        private int _sessionVersion;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
        private static readonly int[] ResultLookupRetryDelaysMs = new[] { 200, 400, 800, 1200, 2000 };
        private const int MaxSseRecoveryAttempts = 3;

        public RunService(
            IImageFileService imageFileService,
            IUserSettingsService userSettingsService,
            IEventAggregator eventAggregator,
            IRunsClient runsClient,
            ILoggerService loggerService,
            IModelManagerService? modelManager = null,
            MediaCreationClient? mediaCreation = null)
        {
            _imageFileService = imageFileService;
            _modelManager = modelManager;
            _mediaCreation = mediaCreation;
            _userSettingsService = userSettingsService;
            _eventAggregator = eventAggregator;
            _runsClient = runsClient;
            _loggerService = loggerService;
            _eventAggregator.LogoutRequested += (_, _) =>
            {
                Interlocked.Increment(ref _sessionVersion);
                _activeRunsByConversation.Clear();
                _pausedRunIds.Clear();
                _approvalSubmissions.Clear();
                ClearApprovalRecoveryContexts();
            };
        }

        public async Task<ChatResponseDto> SendMessageAsync(DefaultChatRequest chatRequest, CancellationToken cancellationToken = default)
        {
            var sessionVersion = _sessionVersion;
            try
            {
                var createdRun = await CreateRunAsync(chatRequest, providerStreamingEnabled: false, cancellationToken);
                EnsureCurrentSession(sessionVersion);
                RegisterActiveRun(chatRequest.ChatId, createdRun.RunId, createdRun.Status, createdRun.TriggerMessageId);
                var run = await PollRunUntilTerminalAsync(createdRun.RunId, cancellationToken);

                if (RunPauseDto.IsPaused(run.Status, run.StatusDetail))
                {
                    EnsureCurrentSession(sessionVersion);
                    _pausedRunIds.TryAdd(run.Id, 0);
                    return new ChatResponseDto { RunId = run.Id, Pause = new() { RunId = run.Id, StatusDetail = run.StatusDetail! } };
                }

                if (IsWaitingForApproval(run))
                {
                    var recovery = await GetRunRecoveryAsync(createdRun.RunId, cancellationToken);
                    if (recovery.PendingApproval != null)
                    {
                        return CreateApprovalResponse(createdRun.RunId, recovery.PendingApproval, recovery.LatestSequence);
                    }

                    return CreateFailureResponse(null, "approval_state_invalid", "Run approval state is unavailable.", false);
                }

                if (!string.Equals(run.Status, CompletedStatus, StringComparison.OrdinalIgnoreCase))
                {
                    return CreateFailureResponse(run.Id, run.ErrorCode, run.ErrorMessage, run.ErrorRetryable);
                }

                var result = await GetRunResultAsync(createdRun.RunId, cancellationToken);
                ClearActiveRun(chatRequest.ChatId, createdRun.RunId);
                return MapResultToChatResponse(result);
            }
            catch (OperationCanceledException) when (chatRequest.UploadCancellation.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to send message through GAIA runs API.");
                return CreateFailureResponse(null, ex);
            }
        }

        public async Task<string> SendMessageStreamAsync(DefaultChatRequest chatRequest, CancellationToken cancellationToken = default)
        {
            var sessionVersion = _sessionVersion;
            try
            {
                var createdRun = await CreateRunAsync(chatRequest, providerStreamingEnabled: true, cancellationToken);
                EnsureCurrentSession(sessionVersion);
                RegisterActiveRun(chatRequest.ChatId, createdRun.RunId, createdRun.Status, createdRun.TriggerMessageId);
                var streamState = await StreamRunWithRecoveryAsync(createdRun.RunId, chatRequest.ChatId, cancellationToken);

                if (string.Equals(streamState.TerminalEvent, CompletedEvent, StringComparison.Ordinal))
                {
                    var result = await GetRunResultWithRetryAsync(createdRun.RunId, cancellationToken);
                    if (result?.Message?.Content != null)
                    {
                        PublishRecoveredContent(chatRequest.ChatId, streamState, result.Message.Content, result.Message.WebSources, result.Message.ConversationSources, result.Message.Id, result.Message.Sequence);
                        ClearActiveRun(chatRequest.ChatId, createdRun.RunId);
                        return ExtractTextContent(result.Message.Content) ?? streamState.AssistantText;
                    }

                    ClearActiveRun(chatRequest.ChatId, createdRun.RunId);
                    return streamState.AssistantText;
                }

                if (streamState.Pause != null) return streamState.AssistantText;

                if (streamState.PendingApproval != null)
                {
                    return streamState.AssistantText;
                }

                if (string.Equals(streamState.TerminalEvent, CancelledEvent, StringComparison.Ordinal))
                {
                    ClearActiveRun(chatRequest.ChatId, createdRun.RunId);
                    PublishRunFailure(chatRequest.ChatId, createdRun.RunId, "operation_cancelled", "The run was cancelled.", false);
                    return streamState.AssistantText;
                }

                ClearActiveRun(chatRequest.ChatId, createdRun.RunId);
                PublishRunFailure(
                    chatRequest.ChatId,
                    createdRun.RunId,
                    streamState.ErrorCode,
                    streamState.ErrorMessage,
                    streamState.ErrorRetryable);
                return streamState.AssistantText;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to stream message through GAIA runs API.");
                throw;
            }
        }

        public Task ApproveRunApprovalAsync(string runId, string approvalRequestId, CancellationToken cancellationToken = default)
        {
            return SubmitApprovalAsync(runId, approvalRequestId, RunApprovalSubmissionState.Approved, cancellationToken);
        }

        public Task RejectRunApprovalAsync(string runId, string approvalRequestId, CancellationToken cancellationToken = default)
        {
            return SubmitApprovalAsync(runId, approvalRequestId, RunApprovalSubmissionState.Rejected, cancellationToken);
        }

        public RunApprovalSubmissionState GetApprovalSubmissionState(string runId, string approvalRequestId) =>
            _approvalSubmissions.GetValueOrDefault((runId, approvalRequestId));

        private async Task SubmitApprovalAsync(string runId, string requestId, RunApprovalSubmissionState decision, CancellationToken cancellationToken)
        {
            var sessionVersion = _sessionVersion;
            var key = (runId, requestId);
            if (!_approvalSubmissions.TryAdd(key, RunApprovalSubmissionState.Submitting))
                throw new InvalidOperationException("Recover the existing approval decision before submitting again.");

            try
            {
                if (decision == RunApprovalSubmissionState.Approved)
                    await _runsClient.ApproveRunApprovalAsync(runId, requestId, cancellationToken);
                else
                    await _runsClient.RejectRunApprovalAsync(runId, requestId, cancellationToken);
            }
            catch
            {
                if (sessionVersion == _sessionVersion)
                    _approvalSubmissions.TryUpdate(key, RunApprovalSubmissionState.Uncertain, RunApprovalSubmissionState.Submitting);
                throw;
            }

            if (sessionVersion == _sessionVersion) _approvalSubmissions[key] = decision;
        }

        public async Task<RunRecoveryResponseDto> RecoverRunApprovalAsync(string runId, string chatId, string approvalRequestId,
            int? latestSequence, CancellationToken cancellationToken = default)
        {
            var sessionVersion = _sessionVersion;
            var submissionAtReadStart = GetApprovalSubmissionState(runId, approvalRequestId);
            var recovery = await GetRunRecoveryAsync(runId, cancellationToken);
            if (sessionVersion != _sessionVersion) throw new OperationCanceledException("The user session changed.");
            ValidateRecovery(recovery, runId, chatId);
            if (latestSequence.HasValue && recovery.LatestSequence < latestSequence.Value)
                throw new InvalidOperationException("Run recovery is older than the approval request.");
            if (recovery.Status == RunningStatus && recovery.StatusDetail == WaitingForApprovalStatus
                && recovery.PendingApproval is { Status: PendingStatus } pending && pending.ApprovalRequestId == approvalRequestId)
            {
                if (submissionAtReadStart == RunApprovalSubmissionState.Uncertain)
                    _approvalSubmissions.TryRemove(new KeyValuePair<(string, string), RunApprovalSubmissionState>(
                        (runId, pending.ApprovalRequestId), RunApprovalSubmissionState.Uncertain));
            }
            else if (recovery.PendingApproval is { Status: "approved" or "rejected" } decided
                && decided.ApprovalRequestId == approvalRequestId)
            {
                var decision = decided.Status == "approved" ? RunApprovalSubmissionState.Approved : RunApprovalSubmissionState.Rejected;
                RecordRecoveryDecision(runId, approvalRequestId, decision);
            }
            else if (IsResolvedApproval(recovery, approvalRequestId))
            {
                RecordRecoveryDecision(runId, approvalRequestId, RunApprovalSubmissionState.Resolved);
            }
            return recovery;
        }

        private static bool IsResolvedApproval(RunRecoveryResponseDto recovery, string approvalRequestId)
        {
            return IsTerminalRunStatus(recovery.Status)
                || recovery.PendingApproval?.ApprovalRequestId != approvalRequestId
                    && recovery.Status == RunningStatus && recovery.StatusDetail != WaitingForApprovalStatus
                || recovery.PendingApproval is { } next && next.ApprovalRequestId != approvalRequestId;
        }

        private void RecordRecoveryDecision(string runId, string approvalRequestId, RunApprovalSubmissionState decision)
        {
            _approvalSubmissions.AddOrUpdate((runId, approvalRequestId), decision,
                (_, current) => current is RunApprovalSubmissionState.Approved or RunApprovalSubmissionState.Rejected ? current : decision);
        }

        private static void ValidateRecovery(RunRecoveryResponseDto recovery, string runId, string chatId)
        {
            if (recovery.RunId != runId || recovery.ConversationId != chatId)
                throw new InvalidOperationException("Run recovery did not match the requested conversation and Run.");
        }

        public async Task<bool> CancelActiveRunAsync(string chatId, CancellationToken cancellationToken = default)
        {
            if (!_activeRunsByConversation.TryGetValue(chatId, out var runId))
            {
                return false;
            }

            await _runsClient.CancelRunAsync(runId, cancellationToken);
            PublishRunMetadata(new RunDto { Id = runId, ConversationId = chatId, Status = RunningStatus, StatusDetail = "cancelling" });
            return true;
        }

        public Task<string> ContinueRunStreamAsync(string runId, string chatId, CancellationToken cancellationToken = default) =>
            ContinueRunStreamAsync(runId, chatId, _sessionVersion, cancellationToken);

        private async Task<string> ContinueRunStreamAsync(string runId, string chatId, int sessionVersion, CancellationToken cancellationToken)
        {
            var recovery = await GetRunRecoveryAsync(runId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            EnsureCurrentSession(sessionVersion);
            ValidateRecovery(recovery, runId, chatId);
            if (!_activeRunsByConversation.TryAdd(chatId, runId)
                && _activeRunsByConversation.GetValueOrDefault(chatId) != runId)
                throw new OperationCanceledException("The active Run changed.");
            ActiveRunRegistered?.Invoke(this, new(chatId, runId));
            var initialState = new StreamRunState { RunId = runId, SessionVersion = sessionVersion };
            ApplyRecoverySnapshot(chatId, initialState, recovery, runId);

            if (initialState.Pause != null) return initialState.AssistantText;

            if (recovery.PendingApproval is { Status: PendingStatus })
            {
                initialState.PendingApproval = recovery.PendingApproval;
                return initialState.AssistantText;
            }

            if (IsTerminalRunStatus(recovery.Status))
            {
                if (string.Equals(recovery.Status, CompletedStatus, StringComparison.OrdinalIgnoreCase))
                {
                    await PublishRunResultAsync(runId, chatId, initialState, cancellationToken);
                }

                ClearActiveRun(chatId, runId);
                PublishSettledRun(chatId, runId, recovery.Status, sessionVersion);
                return initialState.AssistantText;
            }

            var streamState = await StreamRunWithRecoveryAsync(runId, chatId, cancellationToken, initialState);
            if (string.Equals(streamState.TerminalEvent, CompletedEvent, StringComparison.Ordinal))
            {
                await PublishRunResultAsync(runId, chatId, streamState, cancellationToken);

                ClearActiveRun(chatId, runId);
                PublishSettledRun(chatId, runId, CompletedStatus, sessionVersion);
            }

            if (string.Equals(streamState.TerminalEvent, CancelledEvent, StringComparison.Ordinal))
            {
                ClearActiveRun(chatId, runId);
                PublishRunFailure(chatId, runId, "operation_cancelled", "The run was cancelled.", false);
                PublishSettledRun(chatId, runId, CancelledStatus, sessionVersion);
                return streamState.AssistantText;
            }

            if (string.Equals(streamState.TerminalEvent, FailedEvent, StringComparison.Ordinal)
                || string.Equals(streamState.TerminalEvent, ErrorType, StringComparison.Ordinal))
            {
                ClearActiveRun(chatId, runId);
                PublishRunFailure(chatId, runId, streamState.ErrorCode, streamState.ErrorMessage, streamState.ErrorRetryable);
                PublishSettledRun(chatId, runId, FailedStatus, sessionVersion);
                return streamState.AssistantText;
            }

            return streamState.AssistantText;
        }

        private async Task PublishRunResultAsync(string runId, string chatId, StreamRunState streamState, CancellationToken cancellationToken)
        {
            var result = await GetRunResultWithRetryAsync(runId, cancellationToken);
            if (result?.Message?.Content != null)
            {
                PublishRecoveredContent(chatId, streamState, result.Message.Content, result.Message.WebSources, result.Message.ConversationSources, result.Message.Id, result.Message.Sequence);
            }
        }

        public async Task<ChatResponseDto?> RecoverPendingRunForConversationAsync(string chatId, CancellationToken cancellationToken = default)
        {
            var sessionVersion = _sessionVersion;
            cancellationToken.ThrowIfCancellationRequested();
            if (!_activeRunsByConversation.TryGetValue(chatId, out var runId))
            {
                var runs = await _runsClient.ListRunsAsync(chatId, limit: 10, activeOnly: true, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                EnsureCurrentSession(sessionVersion);
                var active = runs.FirstOrDefault(run => run.Status is "queued" or RunningStatus);
                if (active == null) return null;
                if (active.ConversationId != chatId || string.IsNullOrWhiteSpace(active.Id))
                    throw new InvalidOperationException("Run discovery did not match the requested conversation.");
                runId = active.Id;
            }

            await ContinueRunStreamAsync(runId, chatId, sessionVersion, cancellationToken);
            return null;
        }

        private async Task UploadChatClipAsync(MessageContentInputDto item, long maximumBytes, int? partBytes,
            IProgress<MediaUploadProgress>? progress, int sessionVersion, CancellationToken cancellationToken)
        {
            if (_mediaCreation == null || string.IsNullOrWhiteSpace(item.Url))
                throw new InvalidOperationException("Clip uploads are unavailable.");

            await using var stream = await _imageFileService.OpenChatClipAsync(item.Url, cancellationToken);
            var name = Path.GetFileName(Uri.UnescapeDataString(item.Url));
            var mime = item.Type == VideoType ? "video/mp4" : ChatMediaAttachment.AudioMime(name)
                ?? throw new InvalidOperationException("Unsupported audio format.");
            EnsureCurrentSession(sessionVersion);

            var saved = partBytes is > 0
                ? await _mediaCreation.UploadClipAsync(stream, name, mime, maximumBytes, partBytes.Value, progress, cancellationToken)
                : await _mediaCreation.UploadVideoAsync(stream, name, maximumBytes, cancellationToken);
            item.MediaId = saved.Id;
            item.Url = null;
        }

        private async Task PrepareAttachmentsAsync(CreateRunRequestDto request, IProgress<MediaUploadProgress>? progress,
            int sessionVersion, CancellationToken cancellationToken)
        {
            var media = request.Content.Where(item => item.Type is "image" or VideoType or AudioType).ToArray();
            if (media.Length == 0) return;

            var model = request.Model ?? _modelManager?.DefaultModel;
            // The catalog may have refreshed since these files were selected.
            if (_modelManager != null && media.Any(item => item.Type is AudioType or VideoType
                && (model == null || !_modelManager.SupportsInput(model, item.Type))))
                throw new InvalidOperationException("Choose a model that supports the attached clips.");

            var info = model == null ? null : _modelManager?.FindModel(model);
            var limits = info?.InputLimits;
            var mode = request.VideoUnderstanding?.Execution ?? info?.VideoUnderstanding?.DefaultExecutionMode;
            var hostedLimit = mode == "server"
                ? info?.VideoUnderstanding?.MaxHostedVideoBytes : null;
            if (ChatMediaAttachment.CountIssue(limits, media.Select(item => item.Type)) is { } issue)
                throw new InvalidOperationException(issue);

            var hasClips = media.Any(item => item.Type is VideoType or AudioType);
            if (ChatMediaAttachment.InlineBudget(limits, hasClips) is int budget)
            {
                var uploads = await PrepareBatchAsync(media, limits, hostedLimit, budget, cancellationToken);

                // Validate the batch first, then stream one clip at a time outside the JSON budget.
                foreach (var (item, maximum) in uploads)
                    await UploadChatClipAsync(item, maximum, limits?.UploadPartBytes, progress, sessionVersion, cancellationToken);

                return;
            }

            var imageTasks = media
                .Where(item => string.IsNullOrWhiteSpace(item.MediaId))
                .Select(async item =>
                {
                    if (!string.IsNullOrEmpty(item.Url))
                    {
                        item.Url = await _imageFileService.ConvertImageToDataUrl(item.Url);
                    }
                });

            await Task.WhenAll(imageTasks);
        }

        private async Task<List<(MessageContentInputDto Item, long Maximum)>> PrepareBatchAsync(
            MessageContentInputDto[] media, ModelInputLimits? limits, long? hostedLimit, int budget, CancellationToken cancellationToken)
        {
            var remaining = budget;
            var uploads = new List<(MessageContentInputDto Item, long Maximum)>();
            foreach (var item in media.Where(item => string.IsNullOrWhiteSpace(item.MediaId)))
            {
                if (string.IsNullOrEmpty(item.Url)) throw new InvalidOperationException("Missing attachment.");

                var maximum = await ValidateClipAsync(item, limits, hostedLimit, budget);
                if (maximum is > 0)
                {
                    var limit = item.Type == VideoType && hostedLimit is > 0
                        ? Math.Min(maximum.Value, hostedLimit.Value) : maximum.Value;
                    uploads.Add((item, limit));
                    continue;
                }

                item.Url = await _imageFileService.ConvertImageToDataUrl(item.Url, remaining / 4 * 3, cancellationToken);
                remaining -= item.Url.Length;
                if (remaining < 0) throw new InvalidOperationException(ChatMediaAttachment.SizeMessage(budget));
            }

            return uploads;
        }

        private async Task<long?> ValidateClipAsync(MessageContentInputDto item, ModelInputLimits? limits, long? hostedLimit, int budget)
        {
            var maximum = item.Type switch
            {
                VideoType => limits?.MaxVideoUploadBytes,
                AudioType when ChatMediaAttachment.SupportsAudioUploads(limits) => limits?.MaxAudioUploadBytes,
                _ => null,
            };
            if (maximum is > 0 || item.Type == AudioType && limits?.MaxAudioDurationSeconds is > 0)
            {
                var details = await _imageFileService.GetChatFileDetailsAsync(item.Url!);
                if (ChatMediaAttachment.FileIssue(limits, budget, [details]) is { } fileIssue)
                    throw new InvalidOperationException(fileIssue);

                if (hostedLimit is > 0 && details.VideoBytes > hostedLimit)
                    throw new InvalidOperationException(ChatMediaAttachment.HostedSizeMessage(hostedLimit.Value));
            }

            return maximum;
        }

        private async Task<CreateRunResponseDto> CreateRunAsync(DefaultChatRequest chatRequest, bool providerStreamingEnabled, CancellationToken cancellationToken)
        {
            var sessionVersion = _sessionVersion;
            var requestBody = BuildCreateRunRequest(chatRequest, providerStreamingEnabled);
            using var upload = CancellationTokenSource.CreateLinkedTokenSource(chatRequest.UploadCancellation, cancellationToken);
            void CancelOnLogout(object? sender, LogoutRequestedEvent args) => upload.Cancel();

            _eventAggregator.LogoutRequested += CancelOnLogout;
            try
            {
                EnsureCurrentSession(sessionVersion);
                await PrepareAttachmentsAsync(requestBody, chatRequest.UploadProgress, sessionVersion, upload.Token);
                if (chatRequest.OnUploadsFinished != null) await chatRequest.OnUploadsFinished();
                await ConfirmCodeToolsAsync(chatRequest, requestBody);
                upload.Token.ThrowIfCancellationRequested();
            }
            finally
            {
                _eventAggregator.LogoutRequested -= CancelOnLogout;
            }

            EnsureCurrentSession(sessionVersion);
            var run = await _runsClient.CreateRunAsync(requestBody, cancellationToken);

            if (run == null || string.IsNullOrWhiteSpace(run.RunId))
            {
                throw new InvalidOperationException("Run creation returned an invalid payload.");
            }

            chatRequest.RunAccepted = true;
            if (chatRequest.OnRunAccepted != null) await chatRequest.OnRunAccepted();
            return run;
        }

        private static async Task ConfirmCodeToolsAsync(DefaultChatRequest request, CreateRunRequestDto body)
        {
            if (request.ConfirmCodeToolsAsync == null || body.Tools == null) return;

            // Attachments may take minutes. Only withdraw Code permissions from the original selection.
            var confirmed = await request.ConfirmCodeToolsAsync();
            var tools = body.Tools.Where(tool => !request.CodeTools.Contains(tool.Name, StringComparer.Ordinal)
                || confirmed.Contains(tool.Name, StringComparer.Ordinal)).ToArray();
            body.Tools = tools.Length == 0 ? null : tools;
        }

        private async Task<RunDto> PollRunUntilTerminalAsync(string runId, CancellationToken cancellationToken)
        {
            while (true)
            {
                var run = await GetRunAsync(runId, cancellationToken);
                PublishRunMetadata(run);

                if (string.Equals(run.Status, CompletedStatus, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(run.Status, FailedStatus, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(run.Status, CancelledStatus, StringComparison.OrdinalIgnoreCase)
                    || IsWaitingForApproval(run)
                    || RunPauseDto.IsPaused(run.Status, run.StatusDetail))
                {
                    return run;
                }

                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }

        private async Task<RunDto> GetRunAsync(string runId, CancellationToken cancellationToken)
        {
            return await _runsClient.GetRunAsync(runId, cancellationToken);
        }

        private async Task<RunResultResponseDto> GetRunResultAsync(string runId, CancellationToken cancellationToken)
        {
            return await _runsClient.GetRunResultAsync(runId, cancellationToken);
        }

        private async Task<RunRecoveryResponseDto> GetRunRecoveryAsync(string runId, CancellationToken cancellationToken)
        {
            var recovery = await _runsClient.GetRunRecoveryAsync(runId, cancellationToken);
            if (recovery.PendingApproval is { } pending)
            {
                var submission = GetApprovalSubmissionState(runId, pending.ApprovalRequestId);
                if (submission is RunApprovalSubmissionState.Approved or RunApprovalSubmissionState.Rejected)
                    pending.Status = submission == RunApprovalSubmissionState.Approved ? "approved" : "rejected";
            }
            return recovery;
        }

        private async Task<RunResultResponseDto?> GetRunResultWithRetryAsync(string runId, CancellationToken cancellationToken)
        {
            for (var attempt = 0; attempt <= ResultLookupRetryDelaysMs.Length; attempt++)
            {
                try
                {
                    var result = await GetRunResultAsync(runId, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    return result;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch when (attempt < ResultLookupRetryDelaysMs.Length)
                {
                    await Task.Delay(ResultLookupRetryDelaysMs[attempt], cancellationToken);
                }
            }

            return null;
        }

        private async Task<RunRecoveryResponseDto?> TryGetRunRecoveryAsync(string runId, CancellationToken cancellationToken)
        {
            try
            {
                return await GetRunRecoveryAsync(runId, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (IsTransientRunReadError(ex))
            {
                _loggerService.Warn($"Run recovery temporarily unavailable ({ex.GetType().Name}).");
                return null;
            }
        }

        private static bool IsTransientRunReadError(Exception error) => error switch
        {
            GaiaApiException api => api.Retryable != false && api.StatusCode is
                HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or
                HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or
                HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout,
            IOException or HttpRequestException or OperationCanceledException => true,
            _ => false,
        };

        private async Task<StreamRunState> StreamRunWithRecoveryAsync(
            string runId,
            string chatId,
            CancellationToken cancellationToken,
            StreamRunState? initialState = null)
        {
            var state = initialState ?? new StreamRunState { RunId = runId, SessionVersion = _sessionVersion };

            for (var attempt = 1; attempt <= MaxSseRecoveryAttempts; attempt++)
            {
                EnsureCurrentSession(state.SessionVersion);
                try
                {
                    await StreamRunEventsAsync(runId, chatId, state, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (IsTransientRunReadError(ex))
                {
                    _loggerService.Warn($"Run event stream interrupted ({ex.GetType().Name}); recovering server state.");
                }

                EnsureCurrentRecoveryRun(chatId, runId, state.SessionVersion, cancellationToken);

                if (state.Pause != null || !string.IsNullOrWhiteSpace(state.TerminalEvent))
                {
                    return state;
                }

                if (state.PendingApproval != null)
                {
                    return state;
                }

                state.IsReconnecting = true;
                PublishRunMetadata(new RunDto { Id = runId, ConversationId = chatId, Status = RunningStatus }, isReconnecting: true);

                var recovery = await TryGetRunRecoveryAsync(runId, cancellationToken);
                EnsureCurrentRecoveryRun(chatId, runId, state.SessionVersion, cancellationToken);
                if (recovery != null && ApplyStreamRecoverySnapshot(chatId, state, recovery, runId))
                    return state;

                if (attempt < MaxSseRecoveryAttempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(750 * attempt), cancellationToken);
                }
            }

            return await PollStreamRecoveryAsync(runId, chatId, state, cancellationToken);
        }

        private async Task<StreamRunState> PollStreamRecoveryAsync(string runId, string chatId, StreamRunState state, CancellationToken cancellationToken)
        {
            while (true)
            {
                EnsureCurrentRecoveryRun(chatId, runId, state.SessionVersion, cancellationToken);
                var recovery = await GetRunRecoveryAsync(runId, cancellationToken);
                EnsureCurrentRecoveryRun(chatId, runId, state.SessionVersion, cancellationToken);
                if (ApplyStreamRecoverySnapshot(chatId, state, recovery, runId)) return state;
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }

        private bool ApplyStreamRecoverySnapshot(string chatId, StreamRunState state, RunRecoveryResponseDto recovery, string runId)
        {
            ValidateRecovery(recovery, runId, chatId);
            if (recovery.LatestSequence < state.LastSequence) return false;
            ApplyRecoverySnapshot(chatId, state, recovery, runId);
            if (state.Pause != null || state.PendingApproval != null) return true;
            if (!IsTerminalRunStatus(recovery.Status)) return false;
            state.TerminalEvent = MapRunStatusToTerminalEvent(recovery.Status) ?? ErrorType;
            state.ErrorMessage = recovery.ErrorMessage ?? recovery.StatusDetail ?? state.ErrorMessage;
            return true;
        }

        private void EnsureCurrentRecoveryRun(string chatId, string runId, int sessionVersion, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureCurrentSession(sessionVersion);
            if (_activeRunsByConversation.TryGetValue(chatId, out var activeRunId) && activeRunId != runId)
                throw new OperationCanceledException("The active Run changed.");
        }

        private async Task StreamRunEventsAsync(string runId, string chatId, StreamRunState streamState, CancellationToken cancellationToken)
        {
            await foreach (var rawEvent in _runsClient.StreamRunEventBlocksAsync(runId, streamState.LastSequence, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var shouldStop = HandleStreamEvent(rawEvent, runId, chatId, streamState);
                if (shouldStop)
                {
                    break;
                }
            }
        }

        private bool HandleStreamEvent(string rawEvent, string runId, string chatId, StreamRunState streamState)
        {
            EnsureCurrentSession(streamState.SessionVersion);
            if (_activeRunsByConversation.TryGetValue(chatId, out var activeRunId) && activeRunId != runId) return true;
            var (currentEvent, currentSequence, dataLines) = ParseStreamFrame(rawEvent);
            if (string.IsNullOrWhiteSpace(currentEvent))
            {
                return false;
            }

            if (currentSequence.HasValue && streamState.LastSequence.HasValue && currentSequence <= streamState.LastSequence)
            {
                return false;
            }

            using var document = dataLines.Count > 0 ? JsonDocument.Parse(string.Join("\n", dataLines)) : null;
            var root = document?.RootElement;
            if (root.HasValue
                && ((TryGetStringProperty(root.Value, "runId", out var eventRunId) && eventRunId != runId)
                    || (TryGetStringProperty(root.Value, "conversationId", out var eventChatId) && eventChatId != chatId)))
                return false;

            if (currentSequence.HasValue) streamState.LastSequence = currentSequence.Value;
            PublishStreamStatus(currentEvent, root, runId, chatId, streamState);

            if (currentEvent.StartsWith("message.", StringComparison.Ordinal))
            {
                if (root.HasValue)
                    PublishMessageEvent(currentEvent, root.Value, runId, chatId, streamState, currentSequence);
                return false;
            }

            return HandleRunTransition(currentEvent, root, runId, chatId, streamState);
        }

        private static (string? Event, int? Sequence, List<string> Data) ParseStreamFrame(string rawEvent)
        {
            string? currentEvent = null;
            int? currentSequence = null;
            var dataLines = new List<string>();

            foreach (var line in rawEvent.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("id:", StringComparison.Ordinal))
                {
                    var idValue = line["id:".Length..].Trim();
                    if (int.TryParse(idValue, out var parsedSequence))
                    {
                        currentSequence = parsedSequence;
                    }

                    continue;
                }

                if (line.StartsWith("event:", StringComparison.Ordinal))
                {
                    currentEvent = line["event:".Length..].Trim();
                    continue;
                }

                if (line.StartsWith("data:", StringComparison.Ordinal))
                {
                    dataLines.Add(line["data:".Length..].Trim());
                }
            }

            return (currentEvent, currentSequence, dataLines);
        }

        private void PublishStreamStatus(string currentEvent, JsonElement? root, string runId, string chatId, StreamRunState streamState)
        {
            if (currentEvent.StartsWith("subagent.", StringComparison.Ordinal))
                _eventAggregator.PublishMessageReceived(new MessageReceivedEvent { ChatId = chatId, Message = new ChatResponseDto { RunId = runId, SubagentActivityChanged = true } });
            if (streamState.IsReconnecting)
            {
                streamState.IsReconnecting = false;
                PublishRunMetadata(new RunDto { Id = runId, ConversationId = chatId, Status = RunningStatus }, isReconnecting: false);
            }

            if (currentEvent is CreatedEvent or "run.queued" or "run.started" or "run.running" or "run.status"
                or "run.cancel_requested" or CompletedEvent or FailedEvent or CancelledEvent or "approval.required" or ErrorType)
            {
                var status = StreamStatus(currentEvent, root);

                string? detail;
                if (currentEvent == "run.cancel_requested")
                    detail = "cancelling";
                else if (currentEvent == "approval.required")
                    detail = WaitingForApprovalStatus;
                else
                    detail = null;
                if (root.HasValue && TryGetStringProperty(root.Value, "statusDetail", out var statusDetail))
                {
                    detail = statusDetail;
                }

                PublishRunMetadata(new RunDto { Id = runId, ConversationId = chatId, Status = status, StatusDetail = detail });
            }
        }

        private void PublishMessageEvent(string currentEvent, JsonElement root, string runId, string chatId, StreamRunState streamState, int? currentSequence)
        {
            switch (currentEvent)
            {
                case "message.delta":
                case "message.intermediate.delta":
                case "message.reasoning_text.delta":
                    PublishStreamDelta(currentEvent, root, runId, chatId, streamState);
                    break;
                case "message.reasoning_text.done":
                    PublishReasoningResult(root, runId, chatId, currentSequence);
                    break;
                case "message.completed":
                    PublishCompletedMessage(root, chatId, streamState);
                    break;
                case "message.intermediate.completed" when root.TryGetProperty("message", out var intermediateMessageProperty):
                    var completedIntermediateText = ExtractIntermediateTextContent(intermediateMessageProperty);
                    streamState.IntermediateText = MergeAuthoritativeText(streamState.IntermediateText, completedIntermediateText ?? string.Empty);

                    PublishIntermediateMessageCompleted(chatId, intermediateMessageProperty, runId);
                    break;
                case "message.tool_invocation.updated" when root.TryGetProperty("toolInvocation", out var toolInvocationProperty):
                    var toolInvocation = JsonSerializer.Deserialize<MessageContentItem>(toolInvocationProperty.GetRawText(), JsonOptions);
                    if (toolInvocation != null)
                    {
                        PublishContentItems(chatId, new List<MessageContentItem> { toolInvocation }, runId, currentSequence);
                    }
                    break;
            }
        }

        private void PublishStreamDelta(string currentEvent, JsonElement root, string runId, string chatId, StreamRunState streamState)
        {
            if (!root.TryGetProperty("delta", out var deltaProperty)) return;
            var delta = deltaProperty.GetString();
            if (string.IsNullOrEmpty(delta)) return;

            TryGetStringProperty(root, ContentItemIdKey, out var contentItemId);
            switch (currentEvent)
            {
                case "message.delta":
                    streamState.AssistantText += delta;
                    PublishDelta(chatId, "text", delta, contentItemId, runId: runId);
                    break;
                case "message.intermediate.delta":
                    TryGetStringProperty(root, "text", out var authoritativeIntermediateText);
                    streamState.IntermediateText += delta;
                    if (_userSettingsService.Get<bool>(UserSettings.ShowIntermediateMessages)
                        || new MessageContentItem { Type = IntermediateTextType, ContentItemId = contentItemId }.IsSubagentProgressUpdate)
                    {
                        PublishDelta(chatId, IntermediateTextType, authoritativeIntermediateText ?? delta, contentItemId, replace: !string.IsNullOrEmpty(contentItemId), runId: runId);
                    }
                    break;
                case "message.reasoning_text.delta":
                    streamState.ReasoningText += delta;
                    PublishDelta(chatId, ReasoningTextType, delta, contentItemId, runId: runId);
                    break;
            }
        }

        private void PublishReasoningResult(JsonElement root, string runId, string chatId, int? currentSequence)
        {
            if (TryGetStringProperty(root, "text", out var reasoningText))
            {
                TryGetStringProperty(root, ContentItemIdKey, out var contentItemId);
                PublishContentItems(chatId, new List<MessageContentItem>
                {
                    new MessageContentItem
                    {
                        Type = ReasoningTextType,
                        ContentItemId = contentItemId,
                        Text = reasoningText,
                    }
                }, runId, currentSequence);
            }
        }

        private void PublishCompletedMessage(JsonElement root, string chatId, StreamRunState streamState)
        {
            if (root.TryGetProperty("message", out var messageProperty)
                && TryGetStringProperty(messageProperty, "id", out var messageId))
            {
                streamState.ResultMessageId = messageId;
                if ((messageProperty.TryGetProperty("webSources", out _) || messageProperty.TryGetProperty("conversationSources", out _)
                    || messageProperty.TryGetProperty("sequence", out _)) && messageProperty.TryGetProperty("content", out _)
                    && messageProperty.Deserialize<ChatMessageDto>(JsonOptions) is { } completed)
                {
                    PublishRecoveredContent(chatId, streamState, completed.Content, completed.WebSources,
                        completed.ConversationSources, completed.Id, completed.Sequence);
                }
            }
        }

        private bool HandleRunTransition(string currentEvent, JsonElement? root, string runId, string chatId, StreamRunState streamState)
        {
            if (string.Equals(currentEvent, "approval.required", StringComparison.Ordinal)
                && root.HasValue)
            {
                var pendingApproval = JsonSerializer.Deserialize<PendingRunApprovalDto>(root.Value.GetRawText(), JsonOptions);
                if (pendingApproval != null)
                {
                    streamState.PendingApproval = pendingApproval;
                    PublishApprovalRequired(chatId, streamState, pendingApproval, runId);
                    return true;
                }
            }

            if (currentEvent is "run.waiting_for_budget" or "run.recovery_required")
            {
                PublishPause(chatId, streamState, new() { RunId = runId,
                    StatusDetail = currentEvent == "run.waiting_for_budget" ? "waiting_for_budget" : "waiting_for_recovery" });
                return true;
            }

            return HandleTerminalEvent(currentEvent, root, streamState);
        }

        private static bool HandleTerminalEvent(string currentEvent, JsonElement? root, StreamRunState streamState)
        {
            if (string.Equals(currentEvent, CancelledEvent, StringComparison.Ordinal))
            {
                streamState.TerminalEvent = currentEvent;
                streamState.ErrorMessage = ExtractRunErrorMessage(root);
                streamState.ErrorCode = "operation_cancelled";
                streamState.ErrorRetryable = false;
                return true;
            }

            if (string.Equals(currentEvent, FailedEvent, StringComparison.Ordinal)
                || string.Equals(currentEvent, ErrorType, StringComparison.Ordinal))
            {
                streamState.TerminalEvent = currentEvent;
                streamState.ErrorMessage = ExtractRunErrorMessage(root) ?? "The run failed.";
                if (root.HasValue)
                {
                    TryGetStringProperty(root.Value, "code", out var errorCode);
                    streamState.ErrorCode = errorCode;
                    streamState.ErrorRetryable = TryGetBooleanProperty(root.Value, "retryable");
                }
                return true;
            }

            if (string.Equals(currentEvent, CompletedEvent, StringComparison.Ordinal))
            {
                streamState.TerminalEvent = currentEvent;
                if (root.HasValue && TryGetStringProperty(root.Value, "resultMessageId", out var resultMessageId))
                {
                    streamState.ResultMessageId = resultMessageId;
                }

                return true;
            }

            return false;
        }

        private static string StreamStatus(string currentEvent, JsonElement? root)
        {
            var status = currentEvent switch
            {
                CompletedEvent => CompletedStatus,
                FailedEvent or ErrorType => FailedStatus,
                CancelledEvent => CancelledStatus,
                CreatedEvent or "run.queued" => "queued",
                _ => RunningStatus,
            };
            if ((currentEvent is CreatedEvent or "run.queued" or "run.started" or "run.running" or "run.status")
                && root.HasValue && TryGetStringProperty(root.Value, "status", out var persistedStatus)
                && persistedStatus is "queued" or RunningStatus or CompletedStatus or FailedStatus or CancelledStatus)
            {
                status = persistedStatus;
            }

            return status;
        }

        private void ApplyRecoverySnapshot(string chatId, StreamRunState state, RunRecoveryResponseDto recovery, string runId)
        {
            EnsureCurrentSession(state.SessionVersion);
            ValidateRecovery(recovery, runId, chatId);
            PublishRunMetadata(new RunDto { Id = runId, ConversationId = chatId, Status = recovery.Status,
                StatusDetail = recovery.StatusDetail, ResultMessageId = recovery.ResultMessageId }, state.IsReconnecting, recovery);
            state.LastSequence = Math.Max(state.LastSequence ?? 0, recovery.LatestSequence);
            state.ResultMessageId = recovery.ResultMessageId ?? state.ResultMessageId;

            var orderedContentItems = recovery.PartialMessage?.ContentItems ?? new List<MessageContentItem>();
            var recoveredText = ExtractTextContent(orderedContentItems) ?? string.Empty;
            var recoveredIntermediateText = ExtractIntermediateTextContent(orderedContentItems) ?? string.Empty;
            var recoveredReasoningText = ExtractReasoningTextContent(orderedContentItems) ?? string.Empty;
            var visibleRecoveredDisplayItems = orderedContentItems
                .Where(ShouldPublishRecoveredDisplayItem)
                .ToList();

            var recovered = recovery.PartialMessage is { MessageId: { } messageId } partial &&
                (recovery.ResultMessageId is null || messageId == recovery.ResultMessageId) ? partial : null;
            if (visibleRecoveredDisplayItems.Count > 0 || recovered?.WebSources != null || recovered?.ConversationSources != null)
            {
                PublishContentItems(chatId, visibleRecoveredDisplayItems, runId, recovery.LatestSequence,
                    recovered?.WebSources, recovered?.ConversationSources, recovered?.MessageId);
            }

            state.AssistantText = MergeAuthoritativeText(state.AssistantText, recoveredText);
            state.IntermediateText = MergeAuthoritativeText(state.IntermediateText, recoveredIntermediateText);
            state.ReasoningText = MergeAuthoritativeText(state.ReasoningText, recoveredReasoningText);
            state.ErrorMessage = recovery.ErrorMessage ?? recovery.StatusDetail ?? state.ErrorMessage;
            state.ErrorCode = recovery.ErrorCode ?? state.ErrorCode;
            state.ErrorRetryable = recovery.ErrorRetryable ?? state.ErrorRetryable;

            if (RunPauseDto.IsPaused(recovery.Status, recovery.StatusDetail))
                PublishPause(chatId, state, new() { RunId = runId, StatusDetail = recovery.StatusDetail! });

            if (recovery.PendingApproval is { Status: PendingStatus })
            {
                state.PendingApproval = recovery.PendingApproval;
                PublishApprovalRequired(chatId, state, recovery.PendingApproval, runId);
            }
        }

        private void PublishPause(string chatId, StreamRunState state, RunPauseDto pause)
        {
            if (state.Pause?.StatusDetail == pause.StatusDetail) return;
            state.Pause = pause;
            _pausedRunIds.TryAdd(pause.RunId, 0);
            _eventAggregator.PublishMessageReceived(new MessageReceivedEvent { ChatId = chatId,
                Message = new ChatResponseDto { RunId = pause.RunId, LatestSequence = state.LastSequence, Pause = pause } });
        }

        private void PublishSettledRun(string chatId, string runId, string status, int sessionVersion)
        {
            EnsureCurrentSession(sessionVersion);
            if (!_pausedRunIds.TryRemove(runId, out _)) return;
            _eventAggregator.PublishMessageReceived(new MessageReceivedEvent { ChatId = chatId,
                Message = new ChatResponseDto { RunId = runId, SettledRunStatus = status } });
        }

        private bool ShouldPublishRecoveredDisplayItem(MessageContentItem item)
        {
            if (string.Equals(item.Type, IntermediateTextType, StringComparison.Ordinal))
            {
                return _userSettingsService.Get<bool>(UserSettings.ShowIntermediateMessages) || item.IsSubagentProgressUpdate;
            }

            return string.Equals(item.Type, ReasoningTextType, StringComparison.Ordinal)
                || string.Equals(item.Type, "text", StringComparison.Ordinal)
                || string.Equals(item.Type, "tool_invocation", StringComparison.Ordinal);
        }

        private void PublishRecoveredContent(string chatId, StreamRunState state, IReadOnlyCollection<MessageContentItem> content, MessageWebSourcesDto? sources = null,
            ConversationSource[]? conversationSources = null, string? messageId = null, long? persistedSequence = null)
        {
            EnsureCurrentSession(state.SessionVersion);
            var finalText = ExtractTextContent(content) ?? string.Empty;
            var finalIntermediateText = ExtractIntermediateTextContent(content) ?? string.Empty;
            var finalReasoningText = ExtractReasoningTextContent(content) ?? string.Empty;
            var visibleContent = content.Where(item =>
                !string.Equals(item.Type, IntermediateTextType, StringComparison.Ordinal)
                || _userSettingsService.Get<bool>(UserSettings.ShowIntermediateMessages) || item.IsSubagentProgressUpdate).ToList();

            if (visibleContent.Count > 0)
            {
                PublishAuthoritativeContent(chatId, visibleContent, state, sources, conversationSources, messageId, persistedSequence);
            }

            state.AssistantText = MergeAuthoritativeText(state.AssistantText, finalText);
            state.IntermediateText = MergeAuthoritativeText(state.IntermediateText, finalIntermediateText);
            state.ReasoningText = MergeAuthoritativeText(state.ReasoningText, finalReasoningText);
        }

        private void PublishRecoveredDelta(string chatId, string contentType, string currentText, string authoritativeText)
        {
            var delta = GetMissingDelta(currentText, authoritativeText);
            if (!string.IsNullOrEmpty(delta))
            {
                PublishDelta(chatId, contentType, delta);
            }
        }

        private static string GetMissingDelta(string currentText, string authoritativeText)
        {
            if (string.IsNullOrEmpty(authoritativeText))
            {
                return string.Empty;
            }

            if (string.IsNullOrEmpty(currentText))
            {
                return authoritativeText;
            }

            return authoritativeText.StartsWith(currentText, StringComparison.Ordinal)
                ? authoritativeText[currentText.Length..]
                : authoritativeText;
        }

        private static string MergeAuthoritativeText(string currentText, string authoritativeText)
        {
            if (string.IsNullOrEmpty(authoritativeText))
            {
                return currentText;
            }

            if (string.IsNullOrEmpty(currentText))
            {
                return authoritativeText;
            }

            if (authoritativeText.StartsWith(currentText, StringComparison.Ordinal))
            {
                return authoritativeText;
            }

            if (currentText.StartsWith(authoritativeText, StringComparison.Ordinal))
            {
                return currentText;
            }

            return authoritativeText;
        }

        private static bool IsTerminalRunStatus(string status)
        {
            return string.Equals(status, CompletedStatus, StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, FailedStatus, StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, CancelledStatus, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsWaitingForApproval(RunDto run)
        {
            return string.Equals(run.Status, RunningStatus, StringComparison.OrdinalIgnoreCase)
                && string.Equals(run.StatusDetail, WaitingForApprovalStatus, StringComparison.OrdinalIgnoreCase);
        }

        private static string? MapRunStatusToTerminalEvent(string? status)
        {
            if (string.Equals(status, CompletedStatus, StringComparison.OrdinalIgnoreCase))
            {
                return CompletedEvent;
            }

            if (string.Equals(status, CancelledStatus, StringComparison.OrdinalIgnoreCase))
            {
                return CancelledEvent;
            }

            if (string.Equals(status, FailedStatus, StringComparison.OrdinalIgnoreCase))
            {
                return FailedEvent;
            }

            return null;
        }

        private static string? ExtractTextContent(IEnumerable<MessageContentItem> content)
        {
            return string.Concat(content
                .Where(item => string.Equals(item.Type, "text", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(item.Text))
                .Select(item => item.Text));
        }

        private static string? ExtractIntermediateTextContent(IEnumerable<MessageContentItem> content)
        {
            return string.Concat(content
                .Where(item => string.Equals(item.Type, IntermediateTextType, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(item.Text))
                .Select(item => item.Text));
        }

        private static string? ExtractIntermediateTextContent(JsonElement messageProperty)
        {
            if (!messageProperty.TryGetProperty("content", out var contentProperty))
            {
                return null;
            }

            var content = JsonSerializer.Deserialize<List<MessageContentItem>>(contentProperty.GetRawText(), JsonOptions);
            return content == null ? null : ExtractIntermediateTextContent(content);
        }

        private static string? ExtractReasoningTextContent(IEnumerable<MessageContentItem> content)
        {
            return string.Concat(content
                .Where(item => string.Equals(item.Type, ReasoningTextType, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(item.Text))
                .Select(item => item.Text));
        }

        private static string? ExtractRunErrorMessage(JsonElement? root)
        {
            if (!root.HasValue)
            {
                return null;
            }

            var element = root.Value;

            if (TryGetStringProperty(element, ErrorType, out var errorText))
            {
                return errorText;
            }

            if (TryGetStringProperty(element, "message", out var messageText))
            {
                return messageText;
            }

            if (TryGetStringProperty(element, "statusDetail", out var statusDetail))
            {
                return statusDetail;
            }

            if (element.TryGetProperty("run", out var runElement))
            {
                if (TryGetStringProperty(runElement, "errorMessage", out var runErrorMessage))
                {
                    return runErrorMessage;
                }

                if (TryGetStringProperty(runElement, "statusDetail", out var runStatusDetail))
                {
                    return runStatusDetail;
                }
            }

            return null;
        }

        private static bool TryGetStringProperty(JsonElement element, string propertyName, out string? value)
        {
            value = null;

            if (!element.TryGetProperty(propertyName, out var propertyValue))
            {
                return false;
            }

            value = propertyValue.ValueKind switch
            {
                JsonValueKind.String => propertyValue.GetString(),
                JsonValueKind.Number => propertyValue.ToString(),
                JsonValueKind.True => bool.TrueString,
                JsonValueKind.False => bool.FalseString,
                _ => propertyValue.ToString(),
            };

            return !string.IsNullOrWhiteSpace(value);
        }

        private static bool? TryGetBooleanProperty(JsonElement element, string propertyName)
        {
            if (!element.TryGetProperty(propertyName, out var value)
                || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return null;
            }

            return value.GetBoolean();
        }

        private void PublishDelta(string chatId, string contentType, string delta, string? contentItemId = null, bool replace = false, string? runId = null)
        {
            _eventAggregator.PublishMessageReceived(new MessageReceivedEvent
            {
                ChatId = chatId,
                Message = new ChatResponseDto
                {
                    Role = AssistantRole,
                    Content = new List<MessageContentItem>
                    {
                        new MessageContentItem
                        {
                            Type = contentType,
                            ContentItemId = contentItemId,
                            Text = delta,
                        }
                    },
                    IsIntermediateMessageComplete = replace,
                    RunId = runId,
                }
            });
        }

        private void PublishContentItems(string chatId, List<MessageContentItem> content, string? runId = null, int? sequence = null, MessageWebSourcesDto? sources = null,
            ConversationSource[]? conversationSources = null, string? messageId = null)
        {
            _eventAggregator.PublishMessageReceived(new MessageReceivedEvent
            {
                ChatId = chatId,
                Message = new ChatResponseDto
                {
                    Role = AssistantRole,
                    Content = content,
                    RunId = runId,
                    WebSources = sources,
                    ConversationSources = conversationSources,
                    MessageId = messageId,
                    LatestSequence = sequence,
                    IsIntermediateMessageComplete = true,
                }
            });
        }

        private void PublishAuthoritativeContent(string chatId, List<MessageContentItem> content, StreamRunState state, MessageWebSourcesDto? sources = null,
            ConversationSource[]? conversationSources = null, string? messageId = null, long? persistedSequence = null)
        {
            _eventAggregator.PublishMessageReceived(new MessageReceivedEvent
            {
                ChatId = chatId,
                Message = new ChatResponseDto
                {
                    Role = AssistantRole,
                    Content = content,
                    RunId = state.RunId,
                    LatestSequence = state.LastSequence,
                    IsIntermediateMessageComplete = true,
                    WebSources = sources,
                    ConversationSources = conversationSources,
                    MessageId = messageId,
                    Sequence = persistedSequence,
                    ReplaceContent = true,
                }
            });
        }

        private void PublishIntermediateMessageCompleted(string chatId, JsonElement messageProperty, string runId)
        {
            if (!messageProperty.TryGetProperty("content", out var contentProperty))
            {
                return;
            }

            var content = JsonSerializer.Deserialize<List<MessageContentItem>>(contentProperty.GetRawText(), JsonOptions);
            content = content?.Where(item => _userSettingsService.Get<bool>(UserSettings.ShowIntermediateMessages)
                || item.IsSubagentProgressUpdate).ToList();
            if (content == null || content.Count == 0)
            {
                return;
            }

            _eventAggregator.PublishMessageReceived(new MessageReceivedEvent
            {
                ChatId = chatId,
                Message = new ChatResponseDto
                {
                    Role = AssistantRole,
                    Content = content,
                    IsIntermediateMessageComplete = true,
                    RunId = runId,
                }
            });
        }

        private void PublishRunFailure(string chatId, string? runId, string? code, string? message, bool? retryable)
        {
            _eventAggregator.PublishMessageReceived(new MessageReceivedEvent
            {
                ChatId = chatId,
                Message = CreateFailureResponse(runId, code, message, retryable),
            });
        }

        private void PublishApprovalRequired(
            string chatId,
            StreamRunState streamState,
            PendingRunApprovalDto pendingApproval,
            string runId)
        {
            _eventAggregator.PublishMessageReceived(new MessageReceivedEvent
            {
                ChatId = chatId,
                Message = CreateApprovalResponse(runId, pendingApproval, streamState.LastSequence),
            });
        }

        private CreateRunRequestDto BuildCreateRunRequest(DefaultChatRequest chatRequest, bool providerStreamingEnabled)
        {
            string[] selectedTools = _userSettingsService
                .Get<string>(UserSettings.SelectedTools)
                ?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                ?? [];
            selectedTools = GaiaDesktop.Shared.Models.Chat.Interactive.InteractiveTools.RunNames(
                selectedTools, _userSettingsService.Get<bool>(UserSettings.ToolsEnabled), chatRequest);

            return new CreateRunRequestDto
            {
                ConversationId = chatRequest.ChatId,
                ImageEditSelection = chatRequest.ImageEditSelection,
                VideoUnderstanding = chatRequest.VideoUnderstanding,
                AudioUnderstanding = chatRequest.AudioUnderstanding,
                FastMode = chatRequest.FastMode && _modelManager?.FindModel(chatRequest.Model)?.SupportsFastMode == true,
                Content = chatRequest.Messages[^1].Content.Select(item => new MessageContentInputDto
                {
                    Type = item.Type,
                    ContentItemId = item.ContentItemId,
                    Text = item.Text,
                    Url = !string.IsNullOrWhiteSpace(item.MediaId) ? null : item.Type switch
                    {
                        "image" or VideoType or AudioType => item.DeliveryUri?.ToString(),
                        _ => item.Url
                    },
                    MediaId = item.MediaId,
                }).ToList(),
                Model = string.IsNullOrWhiteSpace(chatRequest.Model) ? null : chatRequest.Model,
                Instructions = null,
                Tools = selectedTools.Length > 0
                    ? selectedTools.Select(name => new ToolReference { Name = name }).ToArray()
                    : null,
                Settings = chatRequest.Settings.HasOverrides ? chatRequest.Settings : null,
                ProviderStreamingEnabled = providerStreamingEnabled,
                ComputerId = chatRequest.ComputerId,
                WorkspaceIds = chatRequest.WorkspaceIds,
            };
        }

        private static ChatResponseDto MapResultToChatResponse(RunResultResponseDto result)
        {
            if (result.Message == null)
            {
                return CreateFailureResponse(result.RunId, result.ErrorCode, result.ErrorMessage, result.ErrorRetryable);
            }

            return new ChatResponseDto
            {
                Role = result.Message.Role,
                RunId = result.RunId,
                Content = result.Message.Content,
                WebSources = result.Message.WebSources,
                ConversationSources = result.Message.ConversationSources,
                MessageId = result.Message.Id,
                Sequence = result.Message.Sequence,
            };
        }

        private static ChatResponseDto CreateFailureResponse(
            string? runId,
            string? code,
            string? message,
            bool? retryable)
        {
            return new ChatResponseDto
            {
                Role = "system",
                Content = new List<MessageContentItem>(),
                Failure = new RunFailureDto
                {
                    RunId = runId,
                    Code = string.IsNullOrWhiteSpace(code) ? "ai_execution_failed" : code,
                    Message = string.IsNullOrWhiteSpace(message) ? "The AI request could not be completed." : message,
                    Retryable = retryable ?? false,
                },
            };
        }

        private static ChatResponseDto CreateFailureResponse(string? runId, Exception error)
        {
            if (error is GaiaApiException apiError)
            {
                return CreateFailureResponse(runId, apiError.Code, apiError.Message, apiError.Retryable);
            }

            return CreateFailureResponse(runId, "ai_execution_failed", "The AI request could not be completed.", false);
        }

        private static ChatResponseDto CreateApprovalResponse(string runId, PendingRunApprovalDto pendingApproval, int? latestSequence)
        {
            return new ChatResponseDto
            {
                Role = AssistantRole,
                Content = new List<MessageContentItem>(),
                RunId = runId,
                PendingApproval = pendingApproval,
                LatestSequence = latestSequence,
            };
        }

        private void EnsureCurrentSession(int sessionVersion)
        {
            if (sessionVersion != _sessionVersion) throw new OperationCanceledException("The user session changed.");
        }

        private void RegisterActiveRun(string chatId, string runId, string status, string? triggerMessageId)
        {
            if (!string.IsNullOrWhiteSpace(chatId) && !string.IsNullOrWhiteSpace(runId))
            {
                _activeRunsByConversation[chatId] = runId;
                PublishRunMetadata(new RunDto { Id = runId, ConversationId = chatId, Status = status, TriggerMessageId = triggerMessageId }, isReconnecting: false);
            }
        }

        private void ClearActiveRun(string chatId, string runId)
        {
            if (_activeRunsByConversation.TryGetValue(chatId, out var currentRunId)
                && string.Equals(currentRunId, runId, StringComparison.Ordinal))
            {
                _activeRunsByConversation.TryRemove(chatId, out _);
            }
        }

        private void PublishRunMetadata(RunDto run, bool? isReconnecting = null, RunRecoveryResponseDto? recovery = null)
        {
            try
            {
                RunMetadataChanged?.Invoke(this, new(run, isReconnecting)
                {
                    IsRecoverySnapshot = recovery != null,
                    PendingApprovalId = recovery?.PendingApproval is { Status: PendingStatus } pending ? pending.ApprovalRequestId : null,
                });
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Optional run status update unavailable ({ex.GetType().Name}).");
            }
        }

        private sealed class StreamRunState
        {
            public bool IsReconnecting { get; set; }
            public string? RunId { get; init; }
            public int SessionVersion { get; init; }
            public int? LastSequence { get; set; }

            public string? ResultMessageId { get; set; }

            public string AssistantText { get; set; } = string.Empty;

            public string IntermediateText { get; set; } = string.Empty;

            public string ReasoningText { get; set; } = string.Empty;

            public string? TerminalEvent { get; set; }

            public string? ErrorMessage { get; set; }

            public string? ErrorCode { get; set; }

            public bool? ErrorRetryable { get; set; }

            public PendingRunApprovalDto? PendingApproval { get; set; }
            public RunPauseDto? Pause { get; set; }

        }
    }
}
