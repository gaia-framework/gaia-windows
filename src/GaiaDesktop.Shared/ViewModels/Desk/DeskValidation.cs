using Gaia.Sdk.Integrations.Desk;
using System.Net.Mail;

namespace GaiaDesktop.Shared.ViewModels.Desk;

internal static class DeskValidation
{
    internal static string? Error(DeskInput input)
    {
        if (input.Provider == "local")
        {
            if (!DeskAccount.Private.Supports(input.Kind) || input.ProviderAccountId != null)
                return "Choose a connected account for this action.";
        }
        else if (input.Provider is not ("google" or "microsoft") || Missing(input.ProviderAccountId))
        {
            return "Choose an account with the required permissions in Integrations.";
        }

        if (Missing(input.Title) || input.Title.Length > 200 || UnsafeLabel(input.Title))
            return "Enter a title of at most 200 characters without control characters.";

        if (input.Body?.Length > 32000)
            return "Use up to 32,000 characters.";

        if (input.Ids?.Length > 10)
            return "Select up to 10 items.";

        if (input.ResourceId != null && (Missing(input.ResourceId) || Missing(input.Version)))
            return "Find the source again to use its latest version.";

        if (input.Ids != null && (input.Ids.Any(Missing) || input.Ids.Distinct().Count() != input.Ids.Length))
            return "Select distinct sources.";

        return ActionError(input);
    }

    private static string? ActionError(DeskInput input) => input.Kind switch
    {
        "contact" when input.Provider != "local" && input.Alias != null => "Nicknames can only be stored in GAIA.",
        "contact" when Missing(input.Email) && Missing(input.Phone) => "Enter an email or phone number.",
        "contact" when input.Email != null && InvalidAddress(input.Email) => "Use a complete email address.",
        "draft" or "send" => MailError(input),
        "document" when Missing(input.Body) => "Enter the document content.",
        "document" when input.Format == "googleDoc" && input.Provider != "google" => "Select Google Drive for Google Docs.",
        "document" when input.Format is not (null or "text" or "markdown" or "docx" or "googleDoc") => "Choose a supported format.",
        "edit" when input.Provider != "google" || Missing(input.Body) => "Choose a Google Doc and enter replacement text.",
        "rename" or "move" or "copy" or "edit" when Missing(input.ResourceId) => "Find and select a file.",
        "move" or "copy" when Missing(input.DestinationId) => "Choose a destination folder.",
        "compare" when input.Ids is not { Length: 2 } => "Select two files to compare.",
        "summary" or "organize" when input.Ids is not { Length: > 0 } => "Select at least one message.",
        "organize" => OrganizeError(input),
        _ => null
    };

    private static string? MailError(DeskInput input)
    {
        if (input.Kind == "send" && (input.To is not { Length: > 0 } || Missing(input.Body)))
            return "Add a recipient and message.";

        if (input.To?.Length > 25 || input.Cc?.Length > 25 || input.Bcc?.Length > 25)
            return "Use up to 25 addresses in each field.";

        if (input.AttachmentId != null && !Guid.TryParseExact(input.AttachmentId, "D", out _))
            return "Choose a valid private document or remove the attachment.";

        if (input.Provider == "microsoft" && input.ResourceId != null &&
            (input.To is not { Length: 1 } || input.Cc?.Length > 0 || input.Bcc?.Length > 0 || input.AttachmentId != null))
            return "Keep only the original sender and remove attachments for a threaded Outlook reply.";

        if (input.RecipientSources?.Any(row => Missing(row.Id) || Missing(row.Version) || InvalidAddress(row.Email)
            || input.To?.Contains(row.Email) != true
            || (row.Provider == "local" ? row.ProviderAccountId != null
                : row.Provider is not ("google" or "microsoft") || Missing(row.ProviderAccountId))) == true)
            return "Choose the contact again and verify the current To address.";

        var addresses = (input.To ?? []).Concat(input.Cc ?? []).Concat(input.Bcc ?? []).ToArray();

        if (addresses.Any(InvalidAddress))
            return "Enter complete email addresses separated by commas.";

        return addresses.Distinct(StringComparer.OrdinalIgnoreCase).Count() == addresses.Length
            ? null : "Remove duplicate recipients, including hidden recipients.";
    }

    private static string? OrganizeError(DeskInput input) => input.Action switch
    {
        "archive" or "read" or "unread" => null,
        "label" or "unlabel" when input.Provider == "google" && !Missing(input.DestinationId) => null,
        "move" when input.Provider == "microsoft" && !Missing(input.DestinationId) => null,
        _ => "Choose an action and its destination."
    };

    private static bool Missing(string? value) => string.IsNullOrWhiteSpace(value);

    private static bool UnsafeLabel(string value) => value.Any(c => char.IsControl(c)
        || c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069');

    internal static bool InvalidAddress(string value) => Missing(value) || value.Length > 254 || UnsafeLabel(value)
        || !MailAddress.TryCreate(value, out var address) || address.Address != value;
}
