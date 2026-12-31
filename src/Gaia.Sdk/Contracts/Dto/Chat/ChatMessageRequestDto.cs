using Gaia.Sdk.Contracts.Models.Chat;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Gaia.Sdk.Contracts.Dto.Chat
{
    public sealed record ImageEditPreview(
        [property: JsonPropertyName("maskMediaId")] string MaskMediaId,
        [property: JsonPropertyName("maskUrl")] string? MaskUrl = null,
        [property: JsonPropertyName("maskUrlExpiresAt")] DateTimeOffset? MaskUrlExpiresAt = null);

    public class MessageContentItem : INotifyPropertyChanged
    {
        private const string CancelledStatus = "cancelled";
        private const string CompletedStatus = "completed";
        private const string DeniedStatus = "denied";
        private const string ExecutingStatus = "executing";
        private const string FailedStatus = "failed";
        private const string RejectedStatus = "rejected";
        private const string RequiresApprovalStatus = "requires_approval";

        private ImageEditPreview? _editSelection;
        [JsonPropertyName("editSelection"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ImageEditPreview? EditSelection
        {
            get => _editSelection;
            set
            {
                if (_editSelection == value) return;
                _editSelection = value;
                OnPropertyChanged();
            }
        }

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public bool IsSubagentProgressUpdate => Type == "intermediate_text" && ContentItemId?.StartsWith("subagent_update_", StringComparison.Ordinal) == true;

        private MessageContentSpacing _contentSpacing = new();
        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public MessageContentSpacing ContentSpacing
        {
            get => _contentSpacing;
            internal set
            {
                if (_contentSpacing != value)
                {
                    _contentSpacing = value;
                    OnPropertyChanged();
                }
            }
        }

        private static readonly JsonSerializerOptions IndentedJsonOptions = new()
        {
            WriteIndented = true
        };
        private string? _text;
        private string? _url;
        private string? _mediaId;
        private DateTimeOffset? _urlExpiresAt;
        private string? _functionName;
        private string? _status;
        private JsonElement? _displayResult;
        private readonly System.Collections.ObjectModel.ObservableCollection<MessageContentItem> _toolImages = [];

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public System.Collections.ObjectModel.ObservableCollection<MessageContentItem> ToolImages => _toolImages;

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public bool HasToolImages => ToolImages.Count > 0;

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public bool IsImageToolRunning => Type == "tool_invocation"
            && FunctionName is "generate_image" or "edit_image" or "layerize_image"
            && Status is "running" or ExecutingStatus or "in_progress";

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public string ImageToolProgressLabel => FunctionName switch
        {
            "edit_image" => "Editing image…",
            "layerize_image" => "Preparing layers…",
            _ => "Creating image…",
        };

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public string ToolImageHeading => FunctionName switch
        {
            "edit_image" => ToolImages.Count == 1 ? "Edited image" : "Edited images",
            "layerize_image" => "Editable layers",
            _ => ToolImages.Count == 1 ? "Generated image" : "Generated images",
        };

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public string? LayerDocumentId { get; internal set; }

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public bool HasSavedImage => Type == "image" && !string.IsNullOrWhiteSpace(MediaId);

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public System.Collections.ObjectModel.ObservableCollection<MessageContentItem> ToolVideos { get; } = [];

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public bool HasToolVideos => ToolVideos.Count > 0;

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public bool IsVideoToolRunning => FunctionName == "generate_video" && Status is "running" or ExecutingStatus or "in_progress";

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public System.Collections.ObjectModel.ObservableCollection<MessageContentItem> ToolMusic { get; } = [];

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public bool HasToolMusic => ToolMusic.Count > 0;

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public bool IsMusicToolRunning => FunctionName == "generate_music" && Status is "running" or ExecutingStatus or "in_progress";

        private void ReconcileToolImages()
        {
            Reconcile(_toolImages, Gaia.Sdk.Contracts.Models.Image.ImageResultProjection.Read(FunctionName, Status, DisplayResult));
            Reconcile(ToolVideos, Gaia.Sdk.Contracts.Models.Image.ImageResultProjection.ReadVideos(FunctionName, Status, DisplayResult));
            Reconcile(ToolMusic, Gaia.Sdk.Contracts.Models.Image.ImageResultProjection.ReadMusic(FunctionName, Status, DisplayResult));
            OnPropertyChanged(nameof(HasToolMusic));
            OnPropertyChanged(nameof(IsMusicToolRunning));
            OnPropertyChanged(nameof(HasToolImages));
            OnPropertyChanged(nameof(HasToolVideos));
            OnPropertyChanged(nameof(ToolImageHeading));
            OnPropertyChanged(nameof(IsImageToolRunning));
            OnPropertyChanged(nameof(ImageToolProgressLabel));
            OnPropertyChanged(nameof(IsVideoToolRunning));
        }

        private static void Reconcile(System.Collections.ObjectModel.ObservableCollection<MessageContentItem> items, IReadOnlyList<MessageContentItem> incoming)
        {
            for (var index = 0; index < incoming.Count; index++)
            {
                var candidate = incoming[index];
                var current = items.FirstOrDefault(item =>
                    item.MediaId == candidate.MediaId && item.LayerDocumentId == candidate.LayerDocumentId);

                if (current == null)
                    items.Insert(index, candidate);
                else
                {
                    var oldIndex = items.IndexOf(current);

                    if (oldIndex != index)
                        items.Move(oldIndex, index);

                    current.Url = candidate.Url ?? current.Url;
                    current.UrlExpiresAt = candidate.UrlExpiresAt ?? current.UrlExpiresAt;
                    current.GenerationModel = candidate.GenerationModel ?? current.GenerationModel;
                    current.FileName = candidate.FileName ?? current.FileName;
                    current.MimeType = candidate.MimeType ?? current.MimeType;
                    current.FileSize = candidate.FileSize ?? current.FileSize;
                }
            }

            while (items.Count > incoming.Count)
                items.RemoveAt(items.Count - 1);
        }

        private string _type = string.Empty;
        [JsonPropertyName("type")]
        public string Type
        {
            get => _type;
            set
            {
                if (_type != value)
                {
                    _type = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsSubagentProgressUpdate));
                    OnPropertyChanged(nameof(DeskReviewId));
                }
            }
        }

        private string? _contentItemId;
        [JsonPropertyName("contentItemId")]
        public string? ContentItemId
        {
            get => _contentItemId;
            set
            {
                if (_contentItemId != value)
                {
                    _contentItemId = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsSubagentProgressUpdate));
                }
            }
        }

        [JsonPropertyName("text")]
        public string? Text
        {
            get => _text;

            set
            {
                if (_text != value)
                {
                    _text = value;
                    OnPropertyChanged();
                }
            }
        }

        [JsonPropertyName("url")]
        public string? Url
        {
            get => _url;

            set
            {
                if (_url == value)
                    return;

                _url = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DeliveryUri));
                OnPropertyChanged(nameof(ImageDeliveryUri));
                OnPropertyChanged(nameof(AudioUrl));
                OnPropertyChanged(nameof(VideoUrl));
            }
        }

        [JsonPropertyName("mediaId")]
        public string? MediaId
        {
            get => _mediaId;

            set
            {
                if (_mediaId == value)
                    return;

                _mediaId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSavedImage));
            }
        }

        [JsonPropertyName("fileName")]
        public string? FileName { get; set; }

        [JsonPropertyName("mimeType")]
        public string? MimeType { get; set; }

        [JsonPropertyName("fileSize")]
        public long? FileSize { get; set; }

        [JsonPropertyName("urlExpiresAt")]
        public DateTimeOffset? UrlExpiresAt
        {
            get => _urlExpiresAt;

            set
            {
                if (_urlExpiresAt == value)
                    return;

                _urlExpiresAt = value;
                OnPropertyChanged();
            }
        }

        [JsonPropertyName("toolInvocationId")]
        public string? ToolInvocationId { get; set; }

        [JsonPropertyName("toolId")]
        public string? ToolId { get; set; }

        [JsonPropertyName("generationModel"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? GenerationModel { get; set; }

        [JsonPropertyName("functionName")]
        public string? FunctionName
        {
            get => _functionName;

            set
            {
                if (_functionName == value)
                    return;

                _functionName = value;
                ReconcileToolImages();
                OnPropertyChanged(nameof(ToolDisplayName));
                OnPropertyChanged(nameof(DeskReviewId));
            }
        }

        [JsonPropertyName("status")]
        public string? Status
        {
            get => _status;

            set
            {
                if (_status == value)
                    return;

                _status = value;
                ReconcileToolImages();
            }
        }

        [JsonPropertyName("displayArguments")]
        public JsonElement? DisplayArguments { get; set; }

        [JsonPropertyName("displayResult")]
        public JsonElement? DisplayResult
        {
            get => _displayResult;

            set
            {
                if (Nullable.Equals(_displayResult, value))
                    return;

                _displayResult = value;
                ReconcileToolImages();
                OnPropertyChanged(nameof(DeskReviewId));
            }
        }

        [Newtonsoft.Json.JsonProperty("pendingApproval")]
        [JsonPropertyName("pendingApproval")]
        public PendingRunApprovalDto? PendingApproval { get; set; }

        [JsonIgnore]
        public bool IsComplete { get; set; }

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public string? DeskReviewId
        {
            get
            {
                if (Type != "tool_invocation" || FunctionName is not ("prepare_desk_item" or "prepare_desk_mail" or "prepare_desk_action")
                    || DisplayResult is not { ValueKind: JsonValueKind.Object } result)
                    return null;

                if (result.TryGetProperty("value", out var wrapped))
                    result = wrapped;

                if (result.ValueKind != JsonValueKind.Object || !IsDeskResult(result, FunctionName))
                    return null;

                var key = FunctionName == "prepare_desk_item" ? "reviewId" : "deskReviewId";
                if (!result.TryGetProperty(key, out var id) || id.ValueKind != JsonValueKind.String)
                    return null;

                return Guid.TryParseExact(id.GetString(), "D", out var review) ? review.ToString("D") : null;
            }
        }

        private static bool IsDeskResult(JsonElement result, string tool)
        {
            if (!result.TryGetProperty("status", out var state) || state.ValueKind != JsonValueKind.String)
                return false;

            var status = state.GetString();
            if (tool == "prepare_desk_item")
                return status == "pending";

            // Proposal inputs can be redacted. Only use the server's distinct result fields.
            return (status == "pending" || status == CompletedStatus && tool == "prepare_desk_action")
                && result.TryGetProperty("deskRevision", out var revision) && revision.ValueKind == JsonValueKind.Number
                && revision.TryGetInt32(out var number) && number > 0;
        }

        [JsonIgnore]
        public string ToolDisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(FunctionName))
                    return FunctionName switch
                    {
                        "prepare_code_task" => "Draft coding task",
                        "list_code_targets" => "Find approved repositories",
                        "list_code_tasks" => "Find tasks in this chat",
                        "get_code_task_status" => "Check task status",
                        "get_code_task_results" => "Read task results",
                        "start_code_task" => "Start coding task",
                        "continue_code_task" => "Continue coding task",
                        "stop_code_task" => "Stop coding task",
                        "start_code_task_automatic" => "Start coding task · Automatic",
                        "continue_code_task_automatic" => "Continue coding task · Automatic",
                        "stop_code_task_automatic" => "Stop coding task · Automatic",
                        _ => FunctionName
                    };

                return (!string.IsNullOrWhiteSpace(ToolId) ? ToolId : "Tool");
            }
        }

        private bool _approvalStatusUnavailable;

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public bool ApprovalStatusUnavailable
        {
            get => _approvalStatusUnavailable;

            set
            {
                if (_approvalStatusUnavailable != value)
                {
                    _approvalStatusUnavailable = value;
                    NotifyToolInvocationChanged();
                }
            }
        }

        private string? _terminalTaskStatus;

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public string? TerminalTaskStatus
        {
            get => _terminalTaskStatus;

            set
            {
                // A lagging history read cannot reactivate an authoritative terminal Run.
                if (_terminalTaskStatus != null || value is not (CompletedStatus or FailedStatus or CancelledStatus))
                    return;

                _terminalTaskStatus = value;
                NotifyToolInvocationChanged();
            }
        }

        public string GetToolStatusLabel(string? taskStatus)
        {
            if (taskStatus is CompletedStatus or FailedStatus or CancelledStatus && Status == RequiresApprovalStatus)
                return "Approval no longer active";

            if (taskStatus is CompletedStatus or FailedStatus or CancelledStatus && Status is not (CompletedStatus or FailedStatus or RejectedStatus or DeniedStatus or CancelledStatus))
                return $"Task {taskStatus} · last tool status: {RawToolStatusLabel}";

            return RawToolStatusLabel;
        }

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public string ToolStatusLabel => TerminalTaskStatus == null && ApprovalStatusUnavailable && Status == RequiresApprovalStatus ? "Approval status unavailable" : GetToolStatusLabel(TerminalTaskStatus);

        [JsonIgnore]
        private string RawToolStatusLabel => Status switch
        {
            RequiresApprovalStatus => "Needs approval",
            CompletedStatus => "Completed",
            CancelledStatus => "Cancelled",
            FailedStatus => "Failed",
            RejectedStatus => "Rejected",
            "approved" => "Approved",
            ExecutingStatus => "Running",
            DeniedStatus => "Denied",
            "started" => "Running",
            _ => "Running",
        };

        [JsonIgnore]
        public string ToolStatusBackground => Status switch
        {
            RequiresApprovalStatus => "#24F59E0B",
            CompletedStatus => "#2439A562",
            CancelledStatus => "#243B4252",
            FailedStatus => "#24EF4444",
            RejectedStatus => "#24EF4444",
            DeniedStatus => "#24EF4444",
            "approved" => "#243B82F6",
            _ => "#2238BDF8",
        };

        [JsonIgnore]
        public string ToolStatusForeground => Status switch
        {
            RequiresApprovalStatus => "#FFFCD34D",
            CompletedStatus => "#FF86EFAC",
            CancelledStatus => "#FFCBD5E1",
            FailedStatus => "#FFFCA5A5",
            RejectedStatus => "#FFFCA5A5",
            DeniedStatus => "#FFFCA5A5",
            "approved" => "#FF93C5FD",
            _ => "#FFBAE6FD",
        };

        [JsonIgnore]
        public bool HasToolDetails => DisplayArguments.HasValue || DisplayResult.HasValue;

        [JsonIgnore]
        public string DisplayArgumentsJson => FormatDisplayJson(DisplayArguments);

        [JsonIgnore]
        public string DisplayResultJson => FormatDisplayJson(DisplayResult);

        [JsonIgnore]
        public bool HasDisplayArguments => !string.IsNullOrWhiteSpace(DisplayArgumentsJson);

        [JsonIgnore]
        public bool HasDisplayResult => !string.IsNullOrWhiteSpace(DisplayResultJson);

        [JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public bool UsesSeparateApprovalCard { get; set; }

        [JsonIgnore]
        public bool HasPendingApprovalPending => !UsesSeparateApprovalCard && PendingApproval != null && Status == RequiresApprovalStatus && !string.IsNullOrWhiteSpace(PendingApproval.ApprovalRequestId) && string.Equals(PendingApproval.Status, "pending", StringComparison.OrdinalIgnoreCase);

        public void NotifyToolInvocationChanged()
        {
            ReconcileToolImages();
            OnPropertyChanged(string.Empty);
        }

        [JsonIgnore]
        public Uri? DeliveryUri
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Url))
                {
                    return null;
                }

                if (Uri.TryCreate(Url, UriKind.Absolute, out var absoluteUri))
                {
                    return absoluteUri;
                }

                return new Uri($"ms-appdata:///local/{Url.Replace('\\', '/')}");
            }
        }

        [JsonIgnore]
        public Uri? ImageDeliveryUri => Type == "image" ? DeliveryUri : null;

        [JsonIgnore]
        public string? AudioUrl => Type == "audio" ? Url : null;

        [JsonIgnore]
        public string? VideoUrl => Type == "video" ? Url : null;

        [JsonIgnore]
        public string FileDownloadLabel => string.IsNullOrWhiteSpace(FileName) ? "Download file" : $"Download {FileName}";

        private static string FormatDisplayJson(JsonElement? displayValue)
        {
            if (!displayValue.HasValue || displayValue.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                return string.Empty;
            }

            var value = displayValue.Value;

            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("value", out var nestedValue))
            {
                value = nestedValue;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return FormatJsonString(value.GetString());
            }

            return JsonSerializer.Serialize(value, IndentedJsonOptions);
        }

        private static string FormatJsonString(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var trimmedValue = value.Trim();

            if (!trimmedValue.StartsWith('{') && !trimmedValue.StartsWith('['))
            {
                return value;
            }

            try
            {
                using var document = JsonDocument.Parse(trimmedValue);

                return JsonSerializer.Serialize(document.RootElement, IndentedJsonOptions);
            }
            catch (JsonException)
            {
                return value;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public sealed class MessageContentInputDto
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("contentItemId")]
        public string? ContentItemId { get; set; }

        [JsonPropertyName("text")]
        public string? Text { get; set; }

        [JsonPropertyName("url")]
        public string? Url { get; set; }

        [JsonPropertyName("mediaId")]
        public string? MediaId { get; set; }
    }

    public class ToolReference
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
    }
}
