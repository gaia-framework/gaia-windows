using System.Text.Json;

namespace GaiaDesktop.Shared.Models.Integrations;

public static class IntegrationApprovalPolicy
{
    private const string ProviderAccountIdKey = "providerAccountId";

    public static bool RequiresFullPreview(string toolName) => MailTrackingReview.Supports(toolName) || toolName is "gmail_send" or "outlook_send"
        or "google_calendar_create" or "google_calendar_update" or "google_calendar_cancel" or "google_calendar_respond"
        or "microsoft_calendar_create" or "microsoft_calendar_update" or "microsoft_calendar_cancel" or "microsoft_calendar_respond";

    public static string? MailPreviewError(string toolName, JsonElement? preview)
    {
        if (toolName is not ("gmail_send" or "outlook_send"))
            return null;

        return preview is { ValueKind: JsonValueKind.Object } value && CompleteMailPreview(value)
            ? null
            : "The complete frozen email preview is missing or invalid. Reject this request and ask for a new preview before sending.";
    }

    private static bool CompleteMailPreview(JsonElement value)
    {
        return CompleteSender(value) && HasString(value, "digest")
            && value.GetProperty("digest").GetString() is { Length: 64 } digest
            && digest.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f')
            && HasString(value, "subject") && HasString(value, "body")
            && Addresses(value, "to", required: true) && Addresses(value, "cc") && Addresses(value, "bcc")
            && value.TryGetProperty("attachments", out var attachments) && attachments.ValueKind == JsonValueKind.Array
            && attachments.EnumerateArray().All(CompleteAttachment);
    }

    private static bool CompleteSender(JsonElement value)
        => HasText(value, ProviderAccountIdKey)
            && value.TryGetProperty("senderAccount", out var sender) && sender.ValueKind == JsonValueKind.Object
            && HasText(sender, "email") && HasText(sender, ProviderAccountIdKey)
            && sender.GetProperty(ProviderAccountIdKey).GetString() == value.GetProperty(ProviderAccountIdKey).GetString();

    private static bool Addresses(JsonElement value, string name, bool required = false)
        => value.TryGetProperty(name, out var addresses) && addresses.ValueKind == JsonValueKind.Array
            && (!required || addresses.GetArrayLength() > 0)
            && addresses.EnumerateArray().All(address => address.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(address.GetString()));

    private static bool CompleteAttachment(JsonElement value)
        => value.ValueKind == JsonValueKind.Object && HasText(value, "downloadId") && HasText(value, "name")
            && HasText(value, "mimeType") && HasText(value, "sha256")
            && value.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Number
            && size.TryGetInt64(out var bytes) && bytes >= 0;

    private static bool HasString(JsonElement value, string name)
        => value.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String;

    private static bool HasText(JsonElement value, string name)
        => HasString(value, name) && !string.IsNullOrWhiteSpace(value.GetProperty(name).GetString());
}
