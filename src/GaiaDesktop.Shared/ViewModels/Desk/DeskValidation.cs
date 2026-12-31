using Gaia.Sdk.Integrations.Desk;
using GaiaDesktop.Shared.Models.Integrations;
using System.Globalization;

namespace GaiaDesktop.Shared.ViewModels.Desk;

internal static class DeskValidation
{
    private const string DocumentKind = "document";
    private const string GoogleProvider = "google";
    private const string LocalProvider = "local";
    private const string MicrosoftProvider = "microsoft";

    internal const int TitleLimit = 200;

    // Preparation and approval must report the same first error.
    internal static string? Error(DeskInput input) =>
        AccountError(input) ?? ContentError(input) ?? DocumentError(input) ?? SourceError(input) ?? ActionError(input);

    private static string? AccountError(DeskInput input)
    {
        if (input.Provider == LocalProvider)
        {
            if (!DeskAccount.Private.Supports(input.Kind) || input.ProviderAccountId != null)
                return "Choose a connected account for this action.";
        }
        else if (input.Provider is not (GoogleProvider or MicrosoftProvider) || Missing(input.ProviderAccountId))
        {
            return "Choose an account with the required permissions in Integrations.";
        }

        return null;
    }

    private static string? ContentError(DeskInput input)
    {
        if (Missing(input.Title) || input.Title.Length > TitleLimit || UnsafeLabel(input.Title))
        {
            var label = DeskOperation.Find(input.Kind)?.TitleLabel ?? "Title";
            return Missing(input.Title)
                ? $"{label} is required."
                : $"{label} must be at most {TitleLimit} characters without control characters.";
        }

        if (input.Body?.Length > 32000)
            return "Use up to 32,000 characters.";

        if (input.Kind != "contact" && (input.OtherEmails != null || input.Relationship != null || input.ImportantDate != null))
            return "Contact details require a contact review.";

        return null;
    }

    private static string? DocumentError(DeskInput input)
    {
        if (input.SourceDocumentId != null && (input.Kind != DocumentKind || !Guid.TryParseExact(input.SourceDocumentId, "D", out _)))
            return "Choose a private document to copy.";

        if (input.ReplySubject == null && input.ReplyBody == null)
            return null;

        if (input.Kind != DocumentKind || input.Provider != LocalProvider)
            return "Save the email suggestion with a private document only.";

        if (Missing(input.ReplySubject) || Missing(input.ReplyBody))
            return "Include both a subject and message or clear the suggested email.";

        if (input.ReplySubject is { } subject && (subject.Length > TitleLimit || UnsafeLabel(subject))
            || input.ReplyBody?.Length > 32000)
            return "Check the suggested email subject and message length.";

        return null;
    }

    private static string? SourceError(DeskInput input)
    {
        if (input.Ids?.Length > 10)
            return "Select up to 10 items.";

        if (input.ResourceId != null && (Missing(input.ResourceId) || Missing(input.Version)))
            return "Find the source again to use its latest version.";

        if (input.Ids != null && (input.Ids.Any(Missing) || input.Ids.Distinct().Count() != input.Ids.Length))
            return "Select distinct sources.";

        return null;
    }

    private static string? ActionError(DeskInput input) => input.Kind switch
    {
        "contact" => ContactError(input),
        "draft" or "send" => MailError(input),
        DocumentKind when Missing(input.Body) => "Enter the document content.",
        DocumentKind when input.Format == "googleDoc" && input.Provider != GoogleProvider => "Select Google Drive for Google Docs.",
        DocumentKind when input.Format is not (null or "text" or "markdown" or "docx" or "googleDoc") => "Choose a supported format.",
        "edit" when input.Provider != GoogleProvider || Missing(input.Body) => "Choose a Google Doc and enter replacement text.",
        "rename" or "move" or "copy" or "edit" when Missing(input.ResourceId) => "Find and select a file.",
        "move" or "copy" when Missing(input.DestinationId) => "Choose a destination folder.",
        "compare" when input.Ids is not { Length: 2 } => "Select two files to compare.",
        "summary" or "organize" when input.Ids is not { Length: > 0 } => "Select at least one message.",
        "organize" => OrganizeError(input),
        _ => null
    };

    private static string? ContactError(DeskInput input)
    {
        if (input.Provider != LocalProvider && (input.Alias != null || input.Relationship != null
            || input.ImportantDate != null || input.RecipientSources != null))
            return "Nicknames, relationships, important dates and contact links stay in GAIA.";

        if (Missing(input.Email) && Missing(input.Phone))
            return "Enter an email or phone number.";

        if (input.ImportantDate != null && !DateOnly.TryParseExact(input.ImportantDate,
            "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return "Enter a valid date in YYYY-MM-DD format.";

        return ContactDetailsError(input) ?? LinkedContactError(input);
    }

    private static string? ContactDetailsError(DeskInput input)
    {
        if (input.OtherEmails is { Length: > 9 } || input.OtherEmails?.Length > 0 && Missing(input.Email))
            return "Enter a primary address and up to nine additional addresses.";

        if (input.Provider == MicrosoftProvider && input.OtherEmails?.Length > 2)
            return "Outlook supports up to three addresses per contact, including the primary address.";

        if (new[] { input.Phone, input.Alias, input.Relationship }.Any(text => text != null && (text.Length > 200 || UnsafeLabel(text))))
            return "Use up to 200 characters without control characters for each contact field.";

        var emails = (input.OtherEmails ?? []).AsEnumerable();
        if (input.Email != null)
            emails = emails.Prepend(input.Email);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (emails.Any(address => InvalidAddress(address) || !seen.Add(address)))
            return "Use complete, distinct email addresses.";

        return null;
    }

    private static string? LinkedContactError(DeskInput input)
    {
        if (input.RecipientSources != null && (input.RecipientSources is not [var source]
            || source.Provider is not (GoogleProvider or MicrosoftProvider) || Missing(source.ProviderAccountId)
            || Missing(source.Id) || Missing(source.Version) || source.Email != input.Email || Missing(input.Alias)
            || input.OtherEmails != null))
            return "Enter a nickname and keep the linked email address or remove the link.";

        return null;
    }

    private static string? MailError(DeskInput input)
    {
        if (input.Kind == "send" && (input.To is not { Length: > 0 } || Missing(input.Body)))
            return "Add a recipient and message.";

        if (input.To?.Length > 25 || input.Cc?.Length > 25 || input.Bcc?.Length > 25)
            return "Use up to 25 addresses in each field.";

        if (input.RecipientSources?.Length > 25)
            return "Use up to 25 linked contact addresses across To, Cc and Bcc.";

        if (input.AttachmentId != null && !Guid.TryParseExact(input.AttachmentId, "D", out _))
            return "Choose a valid private document or remove the attachment.";

        return ReplyError(input) ?? RecipientError(input);
    }

    private static string? ReplyError(DeskInput input)
    {
        if (input.ResourceId == null)
            return null;

        if (input.Provider == LocalProvider || input.To is not { Length: > 0 })
            return "Choose a mailbox and the original sender for a reply.";

        if (input.Provider == MicrosoftProvider &&
            (input.To is not { Length: 1 } || input.Cc?.Length > 0 || input.Bcc?.Length > 0))
            return "Keep only the original sender for a threaded Outlook reply.";

        return null;
    }

    private static string? RecipientError(DeskInput input)
    {
        var addresses = (input.To ?? []).Concat(input.Cc ?? []).Concat(input.Bcc ?? []).ToArray();

        if (input.RecipientSources?.Any(row => Missing(row.Id) || Missing(row.Version) || InvalidAddress(row.Email)
            || !addresses.Contains(row.Email)
            || (row.Provider == LocalProvider ? row.ProviderAccountId != null
                : row.Provider is not (GoogleProvider or MicrosoftProvider) || Missing(row.ProviderAccountId))) == true)
            return "Choose the contact again and verify its address in To, Cc or Bcc.";

        if (addresses.Any(InvalidAddress))
            return "Enter complete email addresses separated by commas.";

        return addresses.Distinct(StringComparer.OrdinalIgnoreCase).Count() == addresses.Length
            ? null : "Remove duplicate recipients, including hidden recipients.";
    }

    private static string? OrganizeError(DeskInput input) => input.Action switch
    {
        "archive" or "read" or "unread" => null,
        "label" or "unlabel" when input.Provider == GoogleProvider && !Missing(input.DestinationId) => null,
        "move" when input.Provider == MicrosoftProvider && !Missing(input.DestinationId) => null,
        _ => "Choose an action and its destination."
    };

    private static bool Missing(string? value) => string.IsNullOrWhiteSpace(value);

    private static bool UnsafeLabel(string value) => value.Any(c => char.IsControl(c)
        || c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069');

    internal static bool InvalidAddress(string value) => !DeskEmailAddress.IsValid(value);
}
