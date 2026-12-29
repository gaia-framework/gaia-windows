using GaiaDesktop.Shared.Models.Integrations;
using GaiaDesktop.Shared.Models.Chat;
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.ViewModels
{
    public sealed class ToolApprovalMessageViewModel : ChatMessageViewModel
    {
        private Func<ToolApprovalMessageViewModel, string, Task>? _decisionHandler;
        private Action<string>? _copyJsonHandler;
        private string? _decisionInFlight;
        private string? _decisionStatusText;
        private AsyncRelayCommand? _approveCommand;
        private AsyncRelayCommand? _rejectCommand;
        private Func<ToolApprovalMessageViewModel, Task>? _recoveryHandler;
        private bool _needsRecovery;
        private bool _decisionResolved;
        private bool _isRecovering;
        private readonly JsonElement? _mailBatch;
        private MailScheduleSession? _mailSession;
        private bool _schedulesVerified;
        private bool _mailPreviewChanged;

        public ToolApprovalMessageViewModel(string runId, PendingRunApprovalDto approval, int? latestSequence)
        {
            RunId = runId;
            Approval = approval;
            _mailBatch = MailBatch(approval);
            LatestSequence = latestSequence;
            Role = "assistant";
            Content = new ObservableCollection<MessageContentItem>();
            var gatedCalls = approval.GatedToolCalls ?? [];
            GatedToolCalls = new ObservableCollection<ToolApprovalCallViewModel>(
                gatedCalls.Where(call => call != null).Select(call => ToolApprovalCallViewModel.FromGated(call, gatedCalls.Count > 1)));
            CompletedToolCalls = new ObservableCollection<ToolApprovalCallViewModel>(
                (approval.CompletedToolCalls ?? new List<RunApprovalCompletedToolCallDto>()).Where(call => call != null).Select(ToolApprovalCallViewModel.FromCompleted));
        }

        public string RunId { get; }

        public int? LatestSequence { get; }

        public PendingRunApprovalDto Approval { get; }

        public ObservableCollection<ToolApprovalCallViewModel> GatedToolCalls { get; }

        public ObservableCollection<ToolApprovalCallViewModel> CompletedToolCalls { get; }

        public bool HasCompletedToolCalls => CompletedToolCalls.Count > 0;

        public bool IsToolApprovalMessage => Approval != null;

        public bool IsDecisionInFlight => !string.IsNullOrEmpty(DecisionInFlight);

        public bool IsPending => !_decisionResolved && (string.IsNullOrWhiteSpace(Approval.Status)
            || string.Equals(Approval.Status, "pending", StringComparison.OrdinalIgnoreCase));

        public bool CanSubmitDecision => IsPending && !NeedsRecovery && !_isRecovering && !IsDecisionInFlight
            && _decisionHandler != null && _mailSession?.Current != false;

        public bool CanApproveDecision => CanSubmitDecision && ToolApprovalEnvelopePolicy.Error(Approval) == null
            && !_mailPreviewChanged && MatchesMailPreview(Approval)
            && !GatedToolCalls.Any(call => call.ApprovalError != null);

        // One click authorizes the entire checkpoint, including any accompanying tools.
        private static JsonElement? MailBatch(PendingRunApprovalDto approval)
        {
            if (approval.GatedToolCalls is not { } calls
                || !calls.Any(call => call != null && MailTrackingReview.Supports(call.ToolName)))
                return null;

            if (calls.Any(call => call == null || call.RequestedPayloadPreview?.ValueKind == JsonValueKind.Undefined
                || call.DisplayArguments?.Value.ValueKind == JsonValueKind.Undefined))
                return default(JsonElement);

            return JsonSerializer.SerializeToElement(new { approval.ApprovalRequestId, approval.CheckpointId, calls });
        }

        private bool MatchesMailPreview(PendingRunApprovalDto approval)
        {
            var current = MailBatch(approval);
            return _mailBatch == null ? current == null
                : _mailBatch is { ValueKind: JsonValueKind.Object } frozen
                && current is { ValueKind: JsonValueKind.Object } batch && JsonElement.DeepEquals(frozen, batch);
        }

        internal void CheckMailPreview(PendingRunApprovalDto approval)
        {
            if (_mailPreviewChanged || MatchesMailPreview(approval))
                return;

            _mailPreviewChanged = true;
            OnPropertyChanged(nameof(DecisionSummary));
            OnPropertyChanged(nameof(CanApproveDecision));
        }

        internal async Task VerifyMailSchedulesAsync(MailScheduleSession session, CancellationToken token)
        {
            if (!IsPending || _mailBatch == null || _schedulesVerified || ToolApprovalEnvelopePolicy.Error(Approval) != null)
                return;

            _mailSession ??= session;
            var verified = await _mailSession.VerifyAsync(Approval, token);
            if (verified == null || token.IsCancellationRequested || !IsPending || !verified.Current
                || _mailPreviewChanged || !MatchesMailPreview(Approval))
                return;

            _schedulesVerified = true;
            for (var i = 0; i < Approval.GatedToolCalls.Count; i++)
            {
                var call = Approval.GatedToolCalls[i];
                if (call.ToolName != "cancel_mail_tracking")
                    continue;

                var row = ToolApprovalCallViewModel.FromGated(call, GatedToolCalls.Count > 1, verified);
                if (_copyJsonHandler != null)
                    row.ConfigureCopyJson(_copyJsonHandler);

                GatedToolCalls[i] = row;
            }

            OnPropertyChanged(nameof(DecisionSummary));
            OnPropertyChanged(nameof(CanApproveDecision));
        }

        public bool ShowApprovalForm => IsPending && !NeedsRecovery;

        public override bool IsTimelineVisible => ShowApprovalForm || NeedsRecovery;

        public string RecoveryNoticeText
        {
            get
            {
                if (_isRecovering)
                    return "Recovering Run status...";

                if (IsPending)
                    return "Approval status unavailable.";

                return "Decision recorded. Run updates unavailable.";
            }
        }

        public bool NeedsRecovery
        {
            get => _needsRecovery;
            private set
            {
                SetProperty(ref _needsRecovery, value);
                OnPropertyChanged(nameof(CanSubmitDecision));
                OnPropertyChanged(nameof(CanApproveDecision));
                NotifyApprovalPresentationChanged();
            }
        }

        public string Heading => IsPending ? "Tool approval required" : "Tool approval decision recorded";
        public string DecisionSummary
        {
            get
            {
                if (IsPending)
                    return ToolApprovalEnvelopePolicy.Error(Approval)
                        ?? (_mailPreviewChanged ? "The mail schedule preview changed. Reject this request and ask for a new review." : null)
                        ?? GatedToolCalls.FirstOrDefault(call => call.ApprovalError != null)?.ApprovalError ?? "Awaiting your decision";

                return DecisionStatusText ?? "Decision recorded";
            }
        }
        public IAsyncRelayCommand RecoverCommand { get; private set; } = new AsyncRelayCommand(() => Task.CompletedTask);

        public string? DecisionInFlight
        {
            get => _decisionInFlight;
            private set
            {
                SetProperty(ref _decisionInFlight, value);
                OnPropertyChanged(nameof(IsDecisionInFlight));
                OnPropertyChanged(nameof(CanSubmitDecision));
                OnPropertyChanged(nameof(CanApproveDecision));
                OnPropertyChanged(nameof(ApproveButtonText));
                OnPropertyChanged(nameof(RejectButtonText));
            }
        }

        public string? DecisionStatusText
        {
            get => _decisionStatusText;
            private set => SetProperty(ref _decisionStatusText, value);
        }

        public string ApproveButtonText => string.Equals(DecisionInFlight, "approve", StringComparison.Ordinal)
            ? "Approving..."
            : "Approve";

        public string RejectButtonText => string.Equals(DecisionInFlight, "reject", StringComparison.Ordinal)
            ? "Rejecting..."
            : "Reject";

        public ICommand ApproveCommand => _approveCommand ??= new AsyncRelayCommand(
            () => ExecuteDecisionAsync("approve"));

        public ICommand RejectCommand => _rejectCommand ??= new AsyncRelayCommand(
            () => ExecuteDecisionAsync("reject"));

        public void ConfigureActions(Func<ToolApprovalMessageViewModel, string, Task> decisionHandler, Action<string> copyJsonHandler,
            Func<ToolApprovalMessageViewModel, Task>? recoveryHandler = null)
        {
            _decisionHandler = decisionHandler;
            _copyJsonHandler = copyJsonHandler;
            _recoveryHandler = recoveryHandler;
            RecoverCommand = new AsyncRelayCommand(() => _recoveryHandler?.Invoke(this) ?? Task.CompletedTask, () => !_isRecovering);

            foreach (var toolCall in GatedToolCalls.Concat(CompletedToolCalls))
            {
                toolCall.ConfigureCopyJson(copyJsonHandler);
            }

            OnPropertyChanged(nameof(CanSubmitDecision));
            OnPropertyChanged(nameof(CanApproveDecision));
        }

        public void MarkDecisionRecorded(string status)
        {
            if (string.IsNullOrWhiteSpace(status) || string.Equals(status, "pending", StringComparison.OrdinalIgnoreCase))
                return;

            if (!IsPending && (string.Equals(Approval.Status, "approved", StringComparison.OrdinalIgnoreCase)
                || string.Equals(Approval.Status, "rejected", StringComparison.OrdinalIgnoreCase)))
                return;

            Approval.Status = status.ToLowerInvariant();
            MarkDecisionResolved(status.Equals("approved", StringComparison.OrdinalIgnoreCase) ? "Approved" : "Rejected");
        }

        public void MarkDecisionResolved(string message = "Decision recorded")
        {
            _decisionResolved = true;
            NeedsRecovery = false;
            DecisionInFlight = null;
            DecisionStatusText = message;
            OnPropertyChanged(nameof(IsPending));
            OnPropertyChanged(nameof(CanSubmitDecision));
            OnPropertyChanged(nameof(CanApproveDecision));
            OnPropertyChanged(nameof(Heading));
            OnPropertyChanged(nameof(DecisionSummary));
        }

        public void MarkDecisionFailed(string message)
        {
            DecisionInFlight = null;
            DecisionStatusText = message;
        }

        public void MarkRecoveryRequired(string message)
        {
            NeedsRecovery = true;
            MarkDecisionFailed(message);
        }

        public void MarkPendingRecovered()
        {
            if (!IsPending)
                return;

            NeedsRecovery = false;
            MarkDecisionFailed("The server is still awaiting your decision. You can retry.");
        }

        public bool TryBeginRecovery()
        {
            if (_isRecovering)
                return false;

            _isRecovering = true;
            NotifyRecoveryChanged();

            return true;
        }

        public void EndRecovery()
        {
            _isRecovering = false;
            NotifyRecoveryChanged();
        }

        private void NotifyRecoveryChanged()
        {
            OnPropertyChanged(nameof(CanSubmitDecision));
            OnPropertyChanged(nameof(CanApproveDecision));
            OnPropertyChanged(nameof(RecoveryNoticeText));
            RecoverCommand.NotifyCanExecuteChanged();
        }

        private void NotifyApprovalPresentationChanged()
        {
            OnPropertyChanged(nameof(ShowApprovalForm));
            OnPropertyChanged(nameof(IsTimelineVisible));
            OnPropertyChanged(nameof(RecoveryNoticeText));
        }

        private async Task ExecuteDecisionAsync(string decision)
        {
            if (_decisionHandler == null || !CanSubmitDecision || (decision == "approve" && !CanApproveDecision))
            {
                return;
            }

            DecisionInFlight = decision;
            DecisionStatusText = null;
            await _decisionHandler(this, decision);
        }
    }

    public sealed class ToolApprovalCallViewModel
    {
        private const string FailedStatus = "failed";
        private const string SkippedStatus = "skipped";

        private static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };
        private Action<string>? _copyJsonHandler;
        private RelayCommand? _copyArgumentsCommand;

        private ToolApprovalCallViewModel(
            string providerCallId,
            string toolName,
            string summary,
            string? executionStatus,
            bool isExpandedByDefault,
            ToolApprovalArgumentsViewModel? arguments,
            string? resultPreviewTitle,
            string? resultPreviewJson)
        {
            ProviderCallId = providerCallId;
            ToolName = toolName;
            Summary = summary;
            ExecutionStatus = executionStatus;
            IsExpandedByDefault = isExpandedByDefault;
            Arguments = arguments;
            ResultPreviewTitle = resultPreviewTitle;
            ResultPreviewJson = resultPreviewJson;
        }

        public string ProviderCallId { get; }

        public string ToolName { get; }

        public string Summary { get; }

        public CalendarApprovalReview? CalendarReview { get; private init; }
        public bool HasCalendarReview => CalendarReview != null;
        public string? MailPreviewError { get; private init; }
        public bool HasMailPreviewError => MailPreviewError != null;
        public string? ApprovalError => CalendarReview?.Error ?? MailPreviewError;

        public string? ExecutionStatus { get; }

        public bool IsExpandedByDefault { get; }

        public ToolApprovalArgumentsViewModel? Arguments { get; }

        public string? ResultPreviewTitle { get; }

        public string? ResultPreviewJson { get; }

        public bool HasArguments => Arguments != null;

        public bool HasResultPreview => !string.IsNullOrWhiteSpace(ResultPreviewJson);

        public bool IsCompleted => !string.IsNullOrWhiteSpace(ExecutionStatus);

        public string StatusLabel => ExecutionStatus switch
        {
            "succeeded" => "Completed",
            FailedStatus => "Failed",
            SkippedStatus => "Skipped",
            _ => string.Empty,
        };

        public string StatusBackground => ExecutionStatus switch
        {
            "succeeded" => "#2439A562",
            FailedStatus => "#24EF4444",
            SkippedStatus => "#24F59E0B",
            _ => "#22FFFFFF",
        };

        public string StatusForeground => ExecutionStatus switch
        {
            "succeeded" => "#FF86EFAC",
            FailedStatus => "#FFFCA5A5",
            SkippedStatus => "#FFFCD34D",
            _ => "LightGray",
        };

        public string ArgumentCountText
        {
            get
            {
                if (Arguments == null || Arguments.ArgumentCount == 0)
                    return string.Empty;

                return $"{Arguments.ArgumentCount} arg{(Arguments.ArgumentCount == 1 ? string.Empty : "s")}";
            }
        }

        public ICommand CopyArgumentsCommand => _copyArgumentsCommand ??= new RelayCommand(() =>
        {
            if (Arguments != null)
            {
                _copyJsonHandler?.Invoke(Arguments.JsonDetails);
            }
        });

        public static ToolApprovalCallViewModel FromGated(RunApprovalGatedToolCallDto call, bool compactArguments)
            => FromGated(call, compactArguments, null);

        internal static ToolApprovalCallViewModel FromGated(
            RunApprovalGatedToolCallDto call, bool compactArguments, VerifiedMailSchedules? schedules)
        {
            var toolName = call.ToolName ?? string.Empty;
            var tracking = MailTrackingReview.Create(call, schedules);

            int? argumentLimit = compactArguments ? 5 : null;
            return new ToolApprovalCallViewModel(
                call.ProviderCallId,
                toolName,
                tracking?.Summary ?? call.Summary,
                null,
                IntegrationApprovalPolicy.RequiresFullPreview(toolName) || !compactArguments,
                IntegrationApprovalPolicy.RequiresFullPreview(toolName)
                    ? ToolApprovalArgumentsViewModel.FromExactValue(call.RequestedPayloadPreview, tracking)
                    : BuildArguments(call.DisplayArguments, call.RequestedPayloadPreview, argumentLimit),
                null,
                null)
            {
                CalendarReview = CalendarApprovalReview.Create(toolName, call.RequestedPayloadPreview),
                MailPreviewError = tracking?.Error ?? IntegrationApprovalPolicy.MailPreviewError(toolName, call.RequestedPayloadPreview),
            };
        }

        public static ToolApprovalCallViewModel FromCompleted(RunApprovalCompletedToolCallDto call)
        {
            var resultPreview = call.ErrorPreview ?? call.OutputPreview;

            return new ToolApprovalCallViewModel(
                call.ProviderCallId,
                call.ToolName,
                GetCompletedToolSummary(call.ExecutionStatus),
                call.ExecutionStatus,
                false,
                BuildArguments(call.DisplayArguments, call.RequestedPayloadPreview, 5),
                call.ErrorPreview.HasValue ? "Error preview" : "Result preview",
                resultPreview.HasValue ? FormatJson(resultPreview.Value) : null);
        }

        public void ConfigureCopyJson(Action<string> copyJsonHandler)
        {
            _copyJsonHandler = copyJsonHandler;
        }

        private static ToolApprovalArgumentsViewModel? BuildArguments(ToolArgumentDisplayDto? displayArguments, JsonElement? requestedPayloadPreview, int? maxVisibleRows)
        {
            if (displayArguments != null)
            {
                return ToolApprovalArgumentsViewModel.FromDisplay(displayArguments, maxVisibleRows);
            }

            if (requestedPayloadPreview.HasValue)
            {
                return ToolApprovalArgumentsViewModel.FromValue(requestedPayloadPreview.Value, maxVisibleRows);
            }

            return null;
        }

        private static string GetCompletedToolSummary(string status)
        {
            return status switch
            {
                FailedStatus => "This tool call failed before approval. The assistant will receive the stored error after your decision.",
                SkippedStatus => "This call was skipped and its terminal status is stored.",
                _ => "This tool call already completed. The assistant will use its stored result after your decision.",
            };
        }

        private static string FormatJson(JsonElement value)
        {
            return JsonSerializer.Serialize(value, IndentedJsonOptions);
        }
    }

    public sealed class ToolApprovalArgumentsViewModel
    {
        private static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };

        private ToolApprovalArgumentsViewModel(
            ObservableCollection<ToolApprovalArgumentRowViewModel> visibleRows,
            ObservableCollection<ToolApprovalArgumentRowViewModel> hiddenRows,
            int redactionCount,
            int collapsedCount,
            string jsonDetails,
            int argumentCount)
        {
            VisibleRows = visibleRows;
            HiddenRows = hiddenRows;
            RedactionCount = redactionCount;
            CollapsedCount = collapsedCount;
            JsonDetails = jsonDetails;
            ArgumentCount = argumentCount;
        }

        public ObservableCollection<ToolApprovalArgumentRowViewModel> VisibleRows { get; }

        public ObservableCollection<ToolApprovalArgumentRowViewModel> HiddenRows { get; }

        public int RedactionCount { get; }

        public int CollapsedCount { get; }

        public string JsonDetails { get; }

        public int ArgumentCount { get; }

        public bool HasRedactions => RedactionCount > 0;

        public bool HasCollapsed => CollapsedCount > 0;

        public bool HasHiddenRows => HiddenRows.Count > 0;

        public string RedactionBadgeText => $"{RedactionCount} redacted";

        public string CollapsedBadgeText => $"{CollapsedCount} collapsed";

        public string HiddenRowsText => $"Show {HiddenRows.Count} more";

        public static ToolApprovalArgumentsViewModel? FromExactValue(JsonElement? payload) => FromExactValue(payload, null);

        internal static ToolApprovalArgumentsViewModel? FromExactValue(JsonElement? payload, MailTrackingReview? tracking)
        {
            if (payload is not { ValueKind: JsonValueKind.Object } value || tracking?.Error != null)
                return null;

            var rows = tracking?.Fields.Select(field => new ToolApprovalArgumentRowViewModel(
                    field.Key, field.Label, field.Value, false, false))
                ?? value.EnumerateObject().Select(property => new ToolApprovalArgumentRowViewModel(
                    property.Name, property.Name,
                    property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString() ?? string.Empty : JsonSerializer.Serialize(property.Value, IndentedJsonOptions),
                    false, false));
            var visible = new ObservableCollection<ToolApprovalArgumentRowViewModel>(rows);

            return new ToolApprovalArgumentsViewModel(visible, [], 0, 0, JsonSerializer.Serialize(value, IndentedJsonOptions), visible.Count);
        }

        public static ToolApprovalArgumentsViewModel FromDisplay(ToolArgumentDisplayDto displayArguments, int? maxVisibleRows)
        {
            return FromValue(displayArguments.Value, maxVisibleRows, displayArguments.Redactions, displayArguments.Collapsed);
        }

        public static ToolApprovalArgumentsViewModel FromValue(JsonElement value, int? maxVisibleRows)
        {
            return FromValue(value, maxVisibleRows, new List<ToolArgumentRedactionDto>(), new List<ToolArgumentCollapsedFieldDto>());
        }

        private static ToolApprovalArgumentsViewModel FromValue(
            JsonElement value,
            int? maxVisibleRows,
            List<ToolArgumentRedactionDto> redactions,
            List<ToolArgumentCollapsedFieldDto> collapsed)
        {
            var rows = BuildRows(value, redactions, collapsed);
            var visibleRows = rows;
            var hiddenRows = new List<ToolApprovalArgumentRowViewModel>();

            if (maxVisibleRows.HasValue && rows.Count > maxVisibleRows.Value)
            {
                var visibleKeys = new HashSet<string>(rows.Take(maxVisibleRows.Value).Select(row => row.Key));

                foreach (var row in rows.Where(row => row.IsRedacted || row.IsCollapsed))
                {
                    visibleKeys.Add(row.Key);
                }

                visibleRows = rows.Where(row => visibleKeys.Contains(row.Key)).ToList();
                hiddenRows = rows.Where(row => !visibleKeys.Contains(row.Key)).ToList();
            }

            return new ToolApprovalArgumentsViewModel(
                new ObservableCollection<ToolApprovalArgumentRowViewModel>(visibleRows),
                new ObservableCollection<ToolApprovalArgumentRowViewModel>(hiddenRows),
                redactions.Count,
                collapsed.Count,
                JsonSerializer.Serialize(value, IndentedJsonOptions),
                rows.Count);
        }

        private static List<ToolApprovalArgumentRowViewModel> BuildRows(
            JsonElement value,
            IReadOnlyCollection<ToolArgumentRedactionDto> redactions,
            IReadOnlyCollection<ToolArgumentCollapsedFieldDto> collapsed)
        {
            if (value.ValueKind != JsonValueKind.Object)
            {
                return new List<ToolApprovalArgumentRowViewModel>
                {
                    BuildRow("value", value, redactions, collapsed),
                };
            }

            return value.EnumerateObject()
                .Select(property => BuildRow(property.Name, property.Value, redactions, collapsed))
                .ToList();
        }

        private static ToolApprovalArgumentRowViewModel BuildRow(
            string key,
            JsonElement value,
            IReadOnlyCollection<ToolArgumentRedactionDto> redactions,
            IReadOnlyCollection<ToolArgumentCollapsedFieldDto> collapsed)
        {
            var path = $"$.{key}";
            var collapsedField = collapsed.FirstOrDefault(field => string.Equals(field.Path, path, StringComparison.Ordinal));
            var isRedacted = redactions.Any(redaction => string.Equals(redaction.Path, path, StringComparison.Ordinal));

            return new ToolApprovalArgumentRowViewModel(
                key,
                collapsedField?.Label ?? key,
                FormatDisplayValue(value),
                isRedacted,
                collapsedField != null);
        }

        private static string FormatDisplayValue(JsonElement value)
        {
            return value.ValueKind switch
            {
                JsonValueKind.Null => "null",
                JsonValueKind.String => value.GetString() ?? string.Empty,
                JsonValueKind.Number => value.ToString(),
                JsonValueKind.True => bool.TrueString,
                JsonValueKind.False => bool.FalseString,
                JsonValueKind.Array => $"{value.GetArrayLength()} item{(value.GetArrayLength() == 1 ? string.Empty : "s")}",
                JsonValueKind.Object => $"{value.EnumerateObject().Count()} field{(value.EnumerateObject().Count() == 1 ? string.Empty : "s")}",
                _ => value.ToString(),
            };
        }
    }

    public sealed class ToolApprovalArgumentRowViewModel
    {
        public ToolApprovalArgumentRowViewModel(string key, string label, string displayValue, bool isRedacted, bool isCollapsed)
        {
            Key = key;
            Label = label;
            DisplayValue = displayValue;
            IsRedacted = isRedacted;
            IsCollapsed = isCollapsed;
        }

        public string Key { get; }

        public string Label { get; }

        public string DisplayValue { get; }

        public bool IsRedacted { get; }

        public bool IsCollapsed { get; }
    }
}
