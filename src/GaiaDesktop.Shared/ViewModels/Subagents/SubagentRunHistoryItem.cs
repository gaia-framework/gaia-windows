using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed record SubagentParentTask(string Title, string Status);

/// <summary>Assignment presentation comes from this Run, never the worker's latest assignment.</summary>
public sealed record SubagentRunHistoryItem
{
    private const string CancelledStatus = "cancelled";
    private const string CompletedStatus = "completed";
    private const string FailedStatus = "failed";

    public bool IsFocused { get; private init; }
    public string FocusNotice => IsFocused ? "From selected message" : "";
    public string Id { get; }
    public string? InstructionMessageId { get; private init; }
    public string Status { get; }
    public string? Error { get; }
    public string? ParentRunId { get; }
    public string ParentTitle { get; }
    public string ParentStatus { get; }
    public string ParentSummary => ParentStatus.Length > 0 ? $"Parent task: {ParentStatus}" : "Parent task status is not included in the loaded history.";
    public string Assignment { get; }
    public string Result { get; }
    public string Outcome
    {
        get
        {
            if (Result.Length > 0)
                return Result;

            if (!string.IsNullOrWhiteSpace(Error))
                return Error;

            return Status switch {
                    CompletedStatus => "Result content unavailable.", FailedStatus => "No final result was saved.",
                    CancelledStatus => "Stopped before a final result was saved.", "queued" or "queued_subagent" or "queued_backpressure" => "Waiting to start.",
                    _ => "Result will appear when the work finishes.",
                };
        }
    }
    public string ResultNotice
    {
        get
        {
            if (Result.Length > 0)
                return "Result";

            if (StatusLabel is "Working" or "Queued" or "Waiting" or "Needs approval")
                return "This assignment has not finished.";

            return "No result is included in the loaded history.";
        }
    }
    public string StatusLabel => Status switch
    {
        CompletedStatus => "Completed", CancelledStatus => "Stopped", FailedStatus => "Needs attention",
        "queued" or "queued_subagent" => "Queued", "waiting_for_approval" => "Needs approval",
        "waiting_for_subagents" => "Waiting", "cancelling" => "Stopping", "running" => "Working", _ => Status,
    };
    public DateTimeOffset? CreatedAt { get; private init; }
    public string CreatedText => CreatedAt?.LocalDateTime.ToString("g", System.Globalization.CultureInfo.CurrentCulture) ?? "";
    public string DurationText { get; private init; } = "";
    public string DisplayStatus => DisplayLabel(Status);
    public static string DisplayLabel(string status) => status switch {
        CompletedStatus => "Completed", FailedStatus => "Failed", CancelledStatus => "Cancelled", "running" => "Running", "queued" or "queued_subagent" or "queued_backpressure" => "Queued",
        "cancelling" => "Cancelling", "waiting_for_approval" => "Waiting for approval", "waiting_for_subagents" => "Waiting for subagents",
        "waiting_for_workspace" => "Preparing workspace", "waiting_for_voice_context" => "Waiting for your response", "waiting_for_recovery" => "Paused for recovery", "waiting_for_budget" => "Paused for budget", _ => "Unknown",
    };
    public string Tone => Status switch { CompletedStatus => "success", FailedStatus => "danger", "waiting_for_approval" or "waiting_for_voice_context" or "waiting_for_recovery" or "waiting_for_budget" or "cancelling" => "warning", "running" or "waiting_for_workspace" or "waiting_for_subagents" => "info", _ => "neutral" };
    public string StatusSummary => $"Assignment: {StatusLabel}";

    public SubagentRunHistoryItem(string id, string status, string? error, string? parentRunId = null)
        : this(id, status, error, parentRunId, "Parent task outside the loaded history", "",
            "Assignment text is not included in the loaded history.", "") { }

    private SubagentRunHistoryItem(string id, string status, string? error, string? parentRunId,
        string parentTitle, string parentStatus, string assignment, string result)
    {
        Id = id;
        Status = status;
        Error = error;
        ParentRunId = parentRunId;
        ParentTitle = parentTitle;
        ParentStatus = parentStatus;
        Assignment = assignment;
        Result = result;
    }

    public static SubagentRunHistoryItem Create(RunDto run, IReadOnlyList<ChatMessage> messages,
        IReadOnlyDictionary<string, SubagentParentTask> parents, string? focusedParentRunId = null)
    {
        var assignment = MessageSummary(messages, run.ConversationId, run.TriggerMessageId, "user",
            "Assignment includes media. View it in Worker activity.");
        var parent = run.ParentRunId != null ? parents.GetValueOrDefault(run.ParentRunId) : null;
        var status = run.Status is CompletedStatus or CancelledStatus or FailedStatus ? run.Status : run.StatusDetail ?? run.Status;
        return new(run.Id, status, run.ErrorMessage, run.ParentRunId,
            parent?.Title ?? "Parent task outside the loaded history", parent?.Status ?? "",
            assignment.Length > 0 ? assignment : "Assignment text is not included in the loaded history.",
            MessageSummary(messages, run.ConversationId, run.ResultMessageId, "assistant",
                "Result includes media. View it in Worker activity."))
        {
            InstructionMessageId = run.TriggerMessageId,
            IsFocused = focusedParentRunId != null && run.ParentRunId == focusedParentRunId,
            CreatedAt = run.CreatedTimestamp,
            DurationText = SubagentChatHistory.Duration(run) is { } duration ? "Run duration " + duration : ""
        };
    }

    private static string MessageSummary(IReadOnlyList<ChatMessage> messages, string conversationId,
        string? messageId, string role, string mediaNotice)
    {
        if (string.IsNullOrWhiteSpace(messageId))
            return "";

        var message = messages.FirstOrDefault(message => message.Id == messageId &&
            message.ConversationId == conversationId && message.Role == role);
        if (message == null)
            return "";

        var text = string.Join("\n\n", message.Content.Where(item => item.Type == "text")
            .Select(item => item.Text).Where(text => !string.IsNullOrWhiteSpace(text)));
        if (text.Length > 0)
            return text;

        return message.Content.Any(item => item.Type is "image" or "audio" or "video" or "document" or "file")
            ? mediaNotice : "";
    }
}
