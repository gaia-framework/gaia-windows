using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Integrations.Desk;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public sealed partial class DeskEditor : ObservableObject
{
    private const string FolderKind = "folder";
    private const string GoogleProvider = "google";
    private const string LocalProvider = "local";
    private const string MicrosoftProvider = "microsoft";

    private readonly DeskItem? original;
    private readonly DeskInput? documentSource;
    private readonly DeskReview[] reviews;
    private readonly string? unavailableAccountId;
    private readonly string? previousAttachmentId;
    private readonly List<DeskAccount> allAccounts = [];
    private readonly ObservableCollection<DeskAccount> choices = [];
    private readonly List<DeskRecipientSource> recipientSources = [];

    public DeskEditor(
        DeskOperation operation, DeskAccount[] accounts, DeskReview[] reviews,
        DeskItem? edit = null, bool asSend = false)
        : this(operation, accounts, reviews, asSend ? null : edit, edit?.Input)
    {
    }

    internal static DeskEditor NewCopy(DeskAccount[] accounts, DeskReview[] reviews, DeskInput input)
        => new(DeskOperation.Find(input.Kind)!, accounts, reviews, null, input);

    private DeskEditor(
        DeskOperation operation, DeskAccount[] accounts, DeskReview[] reviews,
        DeskItem? edit, DeskInput? input)
    {
        Operation = operation;
        original = edit;
        this.reviews = reviews;
        documentSource = input?.SourceDocumentId == null ? null : input;
        AddAccounts(accounts);
        Account = input != null ? Accounts.FirstOrDefault(choice =>
            choice.Provider == input.Provider && choice.Id == input.ProviderAccountId)
            : Accounts.FirstOrDefault(choice => choice == DeskAccount.Private);
        if (Account == null)
            unavailableAccountId = input?.ProviderAccountId;
        previousAttachmentId = input?.AttachmentId;
        Title = input?.Title ?? (operation.Multiple ? operation.Label : string.Empty);
        Body = input?.Body ?? string.Empty;
        To = Addresses(input?.To);
        recipientSources.AddRange(input?.RecipientSources ?? []);
        Cc = Addresses(input?.Cc);
        Bcc = Addresses(input?.Bcc);
        Alias = input?.Alias ?? string.Empty;
        Email = input?.Email ?? string.Empty;
        OtherEmails = Addresses(input?.OtherEmails);
        Relationship = input?.Relationship ?? string.Empty;
        ImportantDate = input?.ImportantDate ?? string.Empty;
        Phone = input?.Phone ?? string.Empty;
        ReplySubject = input?.ReplySubject ?? string.Empty;
        ReplyBody = input?.ReplyBody ?? string.Empty;
        Format = Formats.FirstOrDefault(option => option.Value == input?.Format) ?? Formats[0];
        Action = Actions.FirstOrDefault(option => option.Value == input?.Action) ?? Actions[0];
        Attachments = reviews.Where(review => review.CanExport && Guid.TryParseExact(review.Item.Id, "D", out _))
            .Select(review => new DeskChoice(review.Item.Id, $"{review.Title} · {review.Item.CreatedAt.LocalDateTime:g}"))
            .Prepend(new("", "No attachment")).ToArray();
        Attachment = previousAttachmentId == null
            ? Attachments[0]
            : Attachments.Skip(1).FirstOrDefault(choice => choice.Value == previousAttachmentId);

        if (input is null)
            return;

        if (input.ResourceId != null)
            Resource = operation.IsMail
                ? new DeskEntry(input.ResourceId, input.Title, input.ResourceId, input.To?.FirstOrDefault(), input.Version)
                : new DeskEntry(input.ResourceId, "Previously selected", input.ResourceId, Version: input.Version);

        if (Account == null)
            return;

        Selected = (input.Ids ?? []).Select(id => new DeskEntry(id, "Previously selected", id)).ToArray();
        Destination = input.DestinationId ?? string.Empty;
    }

    public DeskOperation Operation { get; }

    public IReadOnlyList<DeskAccount> Accounts => choices;

    internal void AddAccounts(DeskAccount[] accounts)
    {
        foreach (var candidate in accounts)
        {
            allAccounts.Add(candidate);
            if (candidate.Supports(Operation.Kind)
                && (documentSource == null || (candidate.Provider == LocalProvider) == (documentSource.Provider == LocalProvider)))
                choices.Add(candidate);
        }

        OnPropertyChanged(nameof(NoAccounts));
        OnPropertyChanged(nameof(CanLinkContact));
    }

    public IReadOnlyList<DeskAccount> PeopleSources => allAccounts
        .Where(account => account == DeskAccount.Private || account.CanSearch("contacts")).ToArray();

    public IReadOnlyList<DeskChoice> Attachments { get; }

    private static readonly DeskChoice[] FileFormats =
    [
        new("text", "Plain text"),
        new("markdown", "Markdown"),
        new("docx", "Word document (.docx)")
    ];

    private static readonly DeskChoice[] GoogleFormats = [.. FileFormats, new("googleDoc", "Google Docs")];

    private static readonly DeskChoice[] MailActions =
    [
        new("archive", "Archive"),
        new("read", "Mark as read"),
        new("unread", "Mark as unread")
    ];

    private static readonly DeskChoice[] GmailActions = [.. MailActions, new("label", "Apply label"), new("unlabel", "Remove label")];

    private static readonly DeskChoice[] OutlookActions = [.. MailActions, new("move", "Move to folder")];

    public IReadOnlyList<DeskChoice> Formats => Account?.Provider == GoogleProvider ? GoogleFormats : FileFormats;

    public IReadOnlyList<DeskChoice> Actions => Account?.Provider == GoogleProvider ? GmailActions : OutlookActions;

    public string DestinationLabel => Action?.Value is "label" or "unlabel" ? "Choose Gmail label" : "Choose Outlook folder";

    public bool ShowAlias => Operation.IsContact && Account == DeskAccount.Private;

    public bool CanLinkContact => ShowAlias && !HasResource && PeopleSources.Any(source => source != DeskAccount.Private);

    public bool Linked => ShowAlias && recipientSources.Count != 0;

    public bool CanAddEmails => !Linked;

    public bool CanRemoveLink => Linked && !HasResource;

    public string LinkedAddress => Linked ? $"Linked to {recipientSources[0].Provider} · {recipientSources[0].Email}" : "";

    public bool IsCloudCopy => documentSource != null && documentSource.Provider != LocalProvider;

    public bool CanChooseFormat => Operation.IsDocument && !IsCloudCopy;

    public string Heading
    {
        get
        {
            if (IsCloudCopy)
                return "Save a cloud copy";

            if (documentSource != null)
                return "Revise a private copy";

            return Operation.Label;
        }
    }

    public bool HasReply => Operation.IsDocument && (!string.IsNullOrEmpty(ReplySubject) || !string.IsNullOrEmpty(ReplyBody));

    public string AccountReference
    {
        get
        {
            if (Account?.Id != null)
                return $"Account ID · {Account.Id}";

            if (Account == null && unavailableAccountId != null)
                return $"The previous account ({unavailableAccountId}) is unavailable for this action. Choose another account.";

            return "";
        }
    }

    public string AccountHint => Account?.Provider switch
    {
        MicrosoftProvider when Operation.IsMail => "Threaded Outlook replies go only to the original sender. Start a new message to add others.",
        MicrosoftProvider when Operation.IsContact => "Use up to three addresses. Edit existing contacts in Outlook.",
        MicrosoftProvider when RequiresOneDriveFolder => "Choose a private destination folder. Saving to GAIA’s app folder requires OneDrive creation access.",
        MicrosoftProvider when (Operation.IsDocument || Operation.Kind == FolderKind) && !CanPickFolder
            => "This will be saved in GAIA’s app folder in OneDrive.",
        MicrosoftProvider when Operation.IsDocument || Operation.Kind == FolderKind
            => "Leave the destination empty to use GAIA’s app folder, or select a private folder with OneDrive write access.",
        _ => ""
    };

    public bool NeedsDestination => Operation.IsOrganize && Action?.Value is "move" or "label" or "unlabel";

    public bool CanPickFolder => Operation.HasDestination && (Account?.CanSearch("files") ?? false)
        && (Account.Provider == GoogleProvider || Account.Capabilities.Contains("onedrive.write"));

    private bool RequiresOneDriveFolder => Account?.Provider == MicrosoftProvider && Operation.Kind is "document" or FolderKind
        && !Account.Capabilities.Contains("onedrive.create");

    internal string? PreparationError(DeskInput input)
    {
        if (RequiresOneDriveFolder && !HasDestination)
            return "Choose a private destination folder in OneDrive.";

        if (HasResource && (Operation.IsMail || Operation.IsContact) && Account != null && !CanPickSource)
            return "Restore read access to the original source in Integrations or remove the source.";

        if (MissingAttachment)
            return "Choose the attachment again or explicitly select No attachment.";

        if (IsCloudCopy && (input.Title != documentSource!.Title || input.Body != documentSource.Body
            || input.Format != (documentSource.Format ?? "text")))
            return "The copy must match the original document. Create a private revision to make changes.";

        if (ReplySourceError(input) is { } error)
            return error;

        if (Operation.IsOrganize && Selected.Any(entry => !CanUseMessage(entry)))
            return "Remove drafts or messages that already have this status before continuing.";

        return DeskValidation.Error(input);
    }

    private string? ReplySourceError(DeskInput input)
    {
        if (!Operation.IsMail || Resource is not { } source)
            return null;

        if (!SameRecipient(source.Email, input.To?.FirstOrDefault()))
            return "Keep the original sender first or remove the reply source.";

        if (ReplySubjectText(input.Title) != ReplySubjectText(source.Title))
            return "Keep the original subject or remove the reply source.";

        return null;
    }

    private static string ReplySubjectText(string title) => title.StartsWith("Re:", StringComparison.OrdinalIgnoreCase)
        ? title[3..].TrimStart() : title;

    internal bool CanUseMessage(DeskEntry entry)
    {
        if (Operation.IsMail)
            return entry.MailState != "draft" && entry.CanReply != false;

        return !Operation.IsOrganize || entry.MailState != "draft"
            && !(entry.MailState is "read" or "unread" && entry.MailState == Action?.Value);
    }

    public bool CanPickSource => ShowAlias || Operation.Kind == "compare" && Account == DeskAccount.Private
        || Operation.Source != null && (Account?.CanSearch(Operation.Source) ?? false)
        && (Account.Provider == GoogleProvider || !Operation.IsContact);

    public string FindLabel => Operation.IsMail ? "Reply to a message" : Operation.Source switch
    {
        "mail" => "Choose messages",
        "contacts" => "Update an existing contact",
        _ => "Choose files"
    };

    public bool HasResource => Resource != null;

    public bool HasDestination => Destination.Length > 0;

    public bool NoAccounts => Accounts.Count == 0;

    public bool HasSelection => Selected.Count > 0;

    public bool MissingAttachment => Operation.IsMail && (Attachment == null || !Attachments.Contains(Attachment));

    public string AttachmentReference
    {
        get
        {
            if (MissingAttachment)
            {
                var id = Attachment?.Value ?? previousAttachmentId;
                return $"Document unavailable{(id == null ? "" : $" ({id})")}. Choose a document or select No attachment.";
            }

            return Attachment?.Value is { Length: > 0 } documentId ? $"Document ID · {documentId}" : "";
        }
    }

    public string Message
    {
        get
        {
            if (original != null && original.Input.Kind != Operation.Kind)
                return Operation.Kind == "draft"
                    ? "Choose where to save the draft. Preparing this revision replaces the send request. Nothing will be sent."
                    : "Choose a sending account. Preparing this revision replaces the draft request. Review it again before sending.";

            if (original != null)
                return "Editing this review replaces the previous version. It still needs your approval.";

            if (IsCloudCopy)
                return "Choose a destination for an unchanged copy. Your private document stays in GAIA.";

            return documentSource != null
                ? "Save your changes as a new private document. The original stays in GAIA."
                : Operation.Hint;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPickSource), nameof(CanPickFolder), nameof(ShowAlias), nameof(AccountHint), nameof(AccountReference))]
    [NotifyPropertyChangedFor(nameof(CanLinkContact), nameof(Linked), nameof(LinkedAddress), nameof(CanAddEmails), nameof(CanRemoveLink))]
    private DeskAccount? account;

    [ObservableProperty]
    private string title = string.Empty;

    [ObservableProperty]
    private string body = string.Empty;

    [ObservableProperty]
    private string to = string.Empty;

    [ObservableProperty]
    private string cc = string.Empty;

    [ObservableProperty]
    private string bcc = string.Empty;

    [ObservableProperty]
    private string alias = string.Empty;

    [ObservableProperty]
    private string email = string.Empty;

    [ObservableProperty]
    private string otherEmails = string.Empty;

    [ObservableProperty]
    private string relationship = string.Empty;

    [ObservableProperty]
    private string importantDate = string.Empty;

    [ObservableProperty]
    private string replySubject = string.Empty;

    [ObservableProperty]
    private string replyBody = string.Empty;

    [ObservableProperty]
    private string phone = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDestination))]
    private string destination = string.Empty;

    [ObservableProperty]
    private string destinationTitle = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MissingAttachment), nameof(AttachmentReference))]
    private DeskChoice? attachment;

    [ObservableProperty]
    private DeskChoice? format;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsDestination), nameof(DestinationLabel))]
    private DeskChoice? action;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResource), nameof(CanLinkContact), nameof(CanRemoveLink))]
    private DeskEntry? resource;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private IReadOnlyList<DeskEntry> selected = [];

    partial void OnAccountChanging(DeskAccount? oldValue, DeskAccount? newValue)
    {
        if (!Operation.IsMail || Resource != null)
            return;

        // A private draft does not have a sender yet. Keep its verified contacts on first selection.
        if (oldValue == DeskAccount.Private || oldValue == null && unavailableAccountId == null)
            return;

        if (oldValue != null && oldValue.Provider == newValue?.Provider && oldValue.Id == newValue?.Id)
            return;

        var previous = recipientSources.Where(row => row.Provider != LocalProvider).Select(row => RecipientKey(row.Email)).ToHashSet(StringComparer.Ordinal);
        if (previous.Count == 0)
            return;

        string KeepOtherAddresses(string field) => string.Join(", ", (Split(field) ?? [])
            .Where(email => !previous.Contains(RecipientKey(email))));

        recipientSources.RemoveAll(row => row.Provider != LocalProvider);
        To = KeepOtherAddresses(To);
        Cc = KeepOtherAddresses(Cc);
        Bcc = KeepOtherAddresses(Bcc);
    }

    partial void OnAccountChanged(DeskAccount? value)
    {
        if (Operation.IsContact)
        {
            if (recipientSources.Count > 0 || Resource != null)
                SetContact(null);

            Unlink();
        }

        ClearResource();
        ClearDestination();
        Selected = [];

        // WinUI clears a two-way selection when the combo box receives a new list.
        // Publish the choices before selecting the new account’s defaults.
        OnPropertyChanged(nameof(Formats));
        OnPropertyChanged(nameof(Actions));
        Format = Formats.FirstOrDefault(option => IsCloudCopy && option.Value == documentSource?.Format) ?? Formats[0];
        Action = Actions[0];
    }

    partial void OnActionChanged(DeskChoice? value) => ClearDestination();

    [RelayCommand]
    private void ClearResource()
    {
        if (Operation.IsMail && Resource != null)
            SetReplyRecipient(null);

        if (Operation.IsContact && Resource != null)
            Unlink();

        Resource = null;
    }

    private void SetReplyRecipient(string? sender)
    {
        // A new copy has no previous review from which the server can restore the sender's contact.
        recipientSources.RemoveAll(source => !SameRecipient(source.Email, sender));
        To = sender == null ? string.Empty : VerifiedSpelling(sender);
        Cc = string.Empty;
        Bcc = string.Empty;
    }

    [RelayCommand]
    private void ClearDestination()
    {
        Destination = string.Empty;
        DestinationTitle = string.Empty;
    }

    [RelayCommand]
    private void Remove(DeskEntry entry) => Selected = Selected.Where(row => row.Id != entry.Id).ToArray();

    [RelayCommand]
    private void Unlink()
    {
        recipientSources.Clear();
        NotifyLinkChanged();
    }

    private void NotifyLinkChanged()
    {
        OnPropertyChanged(nameof(Linked));
        OnPropertyChanged(nameof(LinkedAddress));
        OnPropertyChanged(nameof(CanAddEmails));
        OnPropertyChanged(nameof(CanRemoveLink));
    }

    private void SelectContact(DeskEntry entry)
    {
        SetContact(entry);
        recipientSources.Clear();
        if (ShowAlias)
        {
            var saved = reviews.Select(review => review.Item).FirstOrDefault(item => item.Id == entry.Id
                && item.Digest == entry.Version && item.Status == "completed"
                && item.Input is { Provider: LocalProvider, Kind: "contact" });
            if (saved?.Input.RecipientSources is [var linked] && entry.Email == linked.Email)
                recipientSources.Add(linked);
        }

        NotifyLinkChanged();
    }

    private void SetContact(DeskEntry? entry)
    {
        Title = entry?.Title ?? "";
        Email = entry?.Email ?? "";
        OtherEmails = Addresses(entry?.OtherEmails);
        Phone = entry?.Phone ?? "";
        Alias = entry?.Alias ?? "";
        Relationship = entry?.Relationship ?? "";
        ImportantDate = entry?.ImportantDate ?? "";
    }

    internal void Select(string target, DeskEntry entry, DeskAccount? source = null)
    {
        switch (target)
        {
            case "link" when CanLinkContact && source?.Id != null && entry is { Email: not null, Version: not null }:
                SetContact(new DeskEntry(entry.Id, entry.Title, "", entry.Email));
                recipientSources.Clear();
                recipientSources.Add(new(source.Provider, entry.Id, entry.Version, entry.Email, source.Id));
                NotifyLinkChanged();
                break;
            case "people":
                if (entry.Email == null || entry.Version == null || source == null)
                    return;

                SelectRecipient(new(source.Provider, entry.Id, entry.Version, entry.Email, source.Id));
                break;
            case "mailFolder":
            case FolderKind:
                Destination = entry.Id;
                DestinationTitle = entry.Title;
                break;
            case "source" when Operation.Multiple:
                if (Selected.All(row => row.Id != entry.Id))
                    Selected = [.. Selected, entry];
                break;
            case "source":
                SelectSource(entry);
                break;
        }
    }

    private void SelectSource(DeskEntry entry)
    {
        Resource = entry;
        Title = entry.Title;

        if (Operation.IsContact)
            SelectContact(entry);

        if (Operation.IsMail)
        {
            SetReplyRecipient(entry.Email != null && !DeskValidation.InvalidAddress(entry.Email) ? entry.Email : null);
            const string prefix = "Re: ";
            if (entry.Title.Length + prefix.Length <= DeskValidation.TitleLimit && ReplySubjectText(entry.Title) == entry.Title)
                Title = prefix + entry.Title;
        }
    }

    private void SelectRecipient(DeskRecipientSource contact)
    {
        var key = RecipientKey(contact.Email);
        recipientSources.RemoveAll(row => RecipientKey(row.Email) == key);
        recipientSources.Add(contact);

        // Refresh in place. Never move a hidden recipient to To or reorder a reply's sender.
        if (RefreshAddress(To) is { } refreshedTo)
            To = refreshedTo;
        else if (RefreshAddress(Cc) is { } refreshedCc)
            Cc = refreshedCc;
        else if (RefreshAddress(Bcc) is { } refreshedBcc)
            Bcc = refreshedBcc;
        else
            To = Addresses([.. Split(To) ?? [], contact.Email]);

        string? RefreshAddress(string field)
        {
            var addresses = Split(field) ?? [];
            var index = Array.FindIndex(addresses, address => RecipientKey(address) == key);
            if (index < 0)
                return null;

            addresses[index] = contact.Email;
            return Addresses(addresses);
        }
    }

    // Preserve the selected spelling for provider verification. Only the domain is case insensitive.
    private static bool SameRecipient(string? original, string? selected)
        => original != null && selected != null && RecipientKey(original) == RecipientKey(selected);

    private static string RecipientKey(string address)
    {
        var separator = address.LastIndexOf('@');

        return separator < 0 ? address : address[..separator] + address[separator..].ToLowerInvariant();
    }

    private string VerifiedSpelling(string address)
    {
        var key = RecipientKey(address);

        return recipientSources.Find(source => RecipientKey(source.Email) == key)?.Email ?? address;
    }

    private string[]? Recipients(string field) => Operation.IsMail
        ? Split(field)?.Select(VerifiedSpelling).ToArray() : null;

    public DeskInput Build()
    {
        var toRecipients = Recipients(To);
        var ccRecipients = Recipients(Cc);
        var bccRecipients = Recipients(Bcc);
        var selectedSources = SelectedRecipientSources(toRecipients, ccRecipients, bccRecipients);

        var currentAccount = Account != null && Accounts.Contains(Account) ? Account : null;

        return new DeskInput(Operation.Kind, currentAccount?.Provider ?? "", IsCloudCopy ? Title : Title.Trim())
        {
            ProviderAccountId = currentAccount?.Id,
            Body = Operation.HasBody ? Body : null,
            Email = ContactField(Email),
            OtherEmails = Operation.IsContact ? Split(OtherEmails) : null,
            ImportantDate = PrivateContactField(ImportantDate),
            Relationship = PrivateContactField(Relationship),
            Alias = PrivateContactField(Alias),
            Phone = ContactField(Phone),
            To = toRecipients,
            RecipientSources = selectedSources,
            Cc = ccRecipients,
            Bcc = bccRecipients,
            AttachmentId = Operation.IsMail && !MissingAttachment ? Optional(Attachment?.Value) : null,
            SourceDocumentId = documentSource?.SourceDocumentId,
            ReplyBody = HasReply ? Optional(ReplyBody) : null,
            ReplySubject = HasReply ? Optional(ReplySubject) : null,
            ResourceId = Resource?.Id,
            Version = Resource?.Version,
            Format = Operation.IsDocument ? Format?.Value : null,
            Action = Operation.IsOrganize ? Action?.Value : null,
            DestinationId = HasDestination || NeedsDestination ? Optional(Destination) : null,
            Ids = Operation.Multiple ? Selected.Select(row => row.Id).ToArray() : null,
            Id = original?.Id,
            Revision = original?.Revision
        };
    }

    private DeskRecipientSource[]? SelectedRecipientSources(string[]? to, string[]? cc, string[]? bcc)
    {
        var recipients = (to ?? []).Concat(cc ?? []).Concat(bcc ?? []).ToHashSet(StringComparer.Ordinal);
        var sources = recipientSources.Where(source => Linked || recipients.Contains(source.Email)).ToArray();
        return sources.Length == 0 ? null : sources;
    }

    private string? ContactField(string value) => Operation.IsContact ? Optional(value) : null;

    private string? PrivateContactField(string value) => ShowAlias ? Optional(value) : null;

    private static string? Optional(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string Addresses(string[]? values) => string.Join(", ", values ?? []);

    private static string[]? Split(string text) => Optional(text)?.Split([',', ';'],
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
