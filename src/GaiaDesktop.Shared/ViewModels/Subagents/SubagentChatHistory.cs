using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Services.Subagents;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed record SubagentChatEntry
{
    public ChatMessageViewModel Message { get; }
    public string Status { get; }
    public bool HasStatus => Status.Length > 0;
    public SubagentChatEntry(ChatMessageViewModel message, string status) { Message = message; Status = status; }
}

public static class SubagentChatHistory
{
    public static bool Belongs(ChatMessageViewModel message, RunDto run) =>
        message.ConversationId == run.ConversationId && (message.SourceRunId != null
            ? message.SourceRunId == run.Id
            : message.Role == "user" && message.Id == run.TriggerMessageId || message.Role == "assistant" && message.Id == run.ResultMessageId);

    public static IReadOnlyList<SubagentChatEntry> Entries(IEnumerable<ChatMessageViewModel> messages, IReadOnlyList<RunDto> runs, string? selectedRunId)
    {
        var selected = runs.FirstOrDefault(run => run.Id == selectedRunId);
        List<ChatMessageViewModel> scoped;
        if (selectedRunId == null)
            scoped = messages.ToList();
        else if (selected == null)
            scoped = [];
        else
            scoped = messages.Where(message => Belongs(message, selected)).ToList();
        var seen = new HashSet<string>();
        return scoped.Select(message => {
            var run = runs.FirstOrDefault(run => message.SourceRunId == run.Id || message.Id == run.ResultMessageId);
            var status = message.Role == "assistant" && run != null && seen.Add(run.Id) ? Summary(run) : "";
            return new SubagentChatEntry(message, status);
        }).ToList();
    }

    public static string Summary(RunDto run)
    {
        var label = SubagentRunHistoryItem.DisplayLabel(run.Status is "completed" or "failed" or "cancelled" ? run.Status : run.StatusDetail ?? run.Status);
        return Duration(run) is { } duration ? $"{label} · {duration}" : label;
    }

    public static string? Duration(RunDto run)
    {
        if (run.CreatedTimestamp is not { } start || run.CompletedTimestamp is not { } end || end < start) return null;
        var seconds = (long)(end - start).TotalSeconds;
        if (seconds < 60)
            return $"{seconds}s";

        if (seconds < 3600)
            return $"{seconds / 60}m {seconds % 60}s";

        return $"{seconds / 3600}h {seconds % 3600 / 60}m";
    }

    internal static List<ChatMessageDto> WithProgress(List<ChatMessageDto> messages, SubagentDetail detail)
    {
        var seen = new HashSet<string>();
        return messages.Select(message =>
        {
            if (message.Role != "assistant" || message.ConversationId != detail.Worker.ConversationId) return message;
            var content = new List<MessageContentItem>();
            foreach (var item in message.Content)
            {
                content.Add(item);
                var report = FindReport(item, message, detail);
                if (report == null || !seen.Add(report.Id)) continue;
                var id = "subagent-progress:" + report.Id;
                if (!messages.Any(row => row.Content.Any(part => part.ContentItemId == id))) content.Add(new() { Type = "text", Text = report.Message, ContentItemId = id });
            }
            return new ChatMessageDto { Id = message.Id, ConversationId = message.ConversationId, RunId = message.RunId, Role = message.Role, Content = content, Voice = message.Voice, Realtime = message.Realtime };
        }).ToList();
    }

    private static Gaia.Sdk.Contracts.Dto.Subagents.SubagentProgressReportDto? FindReport(MessageContentItem item, ChatMessageDto message, SubagentDetail detail)
    {
        if (item.Type != "tool_invocation" || item.FunctionName != "subagent_report" || item.Status != "completed" || item.PendingApproval != null
            || item.DisplayResult is not { ValueKind: JsonValueKind.Object } outer || !outer.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Object) return null;
        string? Text(string key) => value.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
        return detail.Worker.Reports?.FirstOrDefault(report => report.Id == Text("id") && report.SubagentId == detail.Worker.Id
            && report.SubagentId == Text("subagentId") && report.ChildRunId == Text("childRunId") && report.ParentRunId == Text("parentRunId")
            && (message.RunId == null || message.RunId == report.ChildRunId)
            && detail.Runs.Any(run => run.Id == report.ChildRunId && run.ParentRunId == report.ParentRunId && run.ConversationId == detail.Worker.ConversationId));
    }
}
