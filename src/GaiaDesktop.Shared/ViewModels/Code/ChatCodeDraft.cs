using Gaia.Sdk.Contracts.Dto.Chat;
using System.Text.Json;

namespace GaiaDesktop.Shared.ViewModels.Code;

public sealed record ChatCodeDraft(string Id, string Prompt)
{
    public static ChatCodeDraft? Latest(string origin, IReadOnlyList<ChatMessageViewModel> messages)
    {
        for (var index = messages.Count - 1; index >= 0; index--)
        {
            var row = messages[index];
            if (row.IsUser) break;
            if (row.Role != "assistant" || row.ConversationId != origin) continue;

            for (var i = row.Content.Count - 1; i >= 0; i--)
                if (Read(row.Content[i]) is { } draft) return draft;
        }

        return null;
    }

    public static bool Completed(MessageContentItem item) => item is
    {
        Type: "tool_invocation", ToolId: "gaiaCodeDelegation", FunctionName: "prepare_code_task", Status: "completed"
    };

    private static ChatCodeDraft? Read(MessageContentItem item)
    {
        if (!Completed(item) || item.DisplayResult is not { ValueKind: JsonValueKind.Object } result ||
            !result.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Object ||
            Field(value, "status") != "draft" || Field(value, "id") is not { Length: 64 } id ||
            !id.All(char.IsAsciiHexDigitLower) || Field(value, "task") is not { Length: <= 1500 } task ||
            string.IsNullOrWhiteSpace(task)) return null;

        return new(id, task);
    }

    private static string? Field(JsonElement value, string name) =>
        value.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
}
