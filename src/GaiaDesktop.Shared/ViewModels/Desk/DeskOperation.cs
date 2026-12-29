using Gaia.Sdk.Contracts.Models.Integrations;
using Gaia.Sdk.Integrations.Desk;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public sealed record DeskOperation(string Kind, string Label, string Action, string Hint)
{
    private const string ContactKind = "contact";
    private const string DocumentKind = "document";
    private const string DraftKind = "draft";
    private const string FolderKind = "folder";
    private const string OrganizeKind = "organize";
    private const string SummaryKind = "summary";

    public static IReadOnlyList<DeskOperation> All { get; } =
    [
        new(ContactKind, "Contact", "Save contact", "Create a contact or edit one in GAIA or Google. Private details stay in GAIA."),
        new(DraftKind, "Email draft", "Save draft", "Save privately or create a draft in the selected mailbox. Sending a separate copy leaves the draft in place."),
        new("send", "Send email", "Send email", "This sends an email from the selected account. Check the recipients before sending."),
        new(SummaryKind, "Summarize messages", "Summarize messages", "Search and select the messages to summarize. No replies will be sent."),
        new(OrganizeKind, "Organize mail", "Apply mail changes", "Only the selected messages will change. New mail is excluded."),
        new(DocumentKind, "New document", "Create document", "Create a new copy. Choose GAIA to download it or attach it to an email later."),
        new("edit", "Edit Google Doc", "Replace document text", "Enter the full text for a single-tab Google Doc. Only the changed range is replaced. Its formatting may change."),
        new("compare", "Compare files", "Compare files", "Select two private documents or two Google Docs. Only their text is compared."),
        new(FolderKind, "New folder", "Create folder", "Create a folder under the selected parent. Check who can access that location."),
        new("rename", "Rename file", "Rename file", "Choose a private OneDrive file. Keep the original file extension."),
        new("copy", "Copy file", "Copy file", "Choose a private file and a private destination folder in the same drive."),
        new("move", "Move file", "Move file", "Choose another private folder in the same OneDrive. Rename the file separately.")
    ];

    public static DeskOperation? Find(string kind) => All.FirstOrDefault(op => op.Kind == kind);

    public DeskSection Section => Kind switch
    {
        ContactKind => DeskSection.People,
        "send" or DraftKind or SummaryKind or OrganizeKind => DeskSection.Mail,
        _ => DeskSection.Files
    };

    public bool IsMail => Kind is DraftKind or "send";

    public bool IsContact => Kind == ContactKind;

    public bool IsDocument => Kind == DocumentKind;

    public bool IsOrganize => Kind == OrganizeKind;

    public bool HasBody => IsMail || Kind is DocumentKind or "edit";

    public bool HasDestination => Kind is DocumentKind or FolderKind or "copy" or "move";

    public bool Multiple => Kind is OrganizeKind or SummaryKind or "compare";

    public bool HasResource => IsContact || IsMail || Kind is "edit" or "rename" or "move" or "copy";

    public string TitleLabel => Kind switch
    {
        ContactKind => "Full name",
        "send" or DraftKind => "Subject",
        SummaryKind or OrganizeKind or "compare" => "Review title",
        "rename" => "New name",
        FolderKind => "Folder name",
        _ => "File name"
    };

    public string? Source => Kind switch
    {
        ContactKind => "contacts",
        "send" or DraftKind or SummaryKind or OrganizeKind => "mail",
        DocumentKind or FolderKind => null,
        _ => "files"
    };

    public string ActionLabel(DeskInput input) => input switch
    {
        { Provider: "local", Kind: DraftKind } => "Keep draft in GAIA",
        { Provider: "local" } => "Save in GAIA",
        { Kind: DraftKind, Provider: "google" } => "Save to Gmail drafts",
        { Kind: DraftKind, Provider: "microsoft" } => "Save to Outlook drafts",
        { Kind: DocumentKind, Provider: "google" } => "Save to Google Drive",
        { Kind: DocumentKind, Provider: "microsoft" } => "Save to OneDrive",
        { Kind: OrganizeKind } when input.Ids != null => $"{MailAction(input.Action)} ({input.Ids.Length})",
        _ => Action
    };

    internal static string MailAction(string? action) => action switch
    {
        "archive" => "Archive",
        "read" => "Mark as read",
        "unread" => "Mark as unread",
        "label" => "Apply label",
        "unlabel" => "Remove label",
        "move" => "Move messages",
        _ => "Organize mail"
    };
}

public sealed record DeskAccount(string Provider, string? Id, string Label, string[] Capabilities)
{
    private const string FilesScope = "files";

    internal static readonly DeskAccount Private = new("local", null, "Private · GAIA", []);

    public static DeskAccount From(string provider, GoogleIntegrationAccount account)
    {
        var name = provider == "google" ? "Google" : "Microsoft";
        var email = account.Email ?? account.ProviderAccountUsername;
        var title = string.IsNullOrWhiteSpace(email) ? account.ProviderAccountId : email;
        return new(provider, account.ProviderAccountId, $"{name} · {title}",
            account.EnabledCapabilities.Intersect(account.GrantedCapabilities).ToArray());
    }

    public bool CanSearch(string source) => source switch
    {
        "mail" or "destinations" => Has("gmail.read", "outlook.read"),
        "contacts" => Capabilities.Contains("contacts.read"),
        FilesScope => Has("drive.read", "onedrive.read"),
        _ => false
    };

    public bool Supports(string kind)
    {
        if (Provider == "local")
            return kind is "contact" or "draft" or "document" or "compare";

        return kind switch
        {
            "contact" => Capabilities.Contains("contacts.write"),
            "draft" => Has("gmail.drafts", "outlook.drafts"),
            "send" => Has("gmail.send", "outlook.send"),
            "summary" => CanSearch("mail"),
            "organize" => CanSearch("mail") && Has("gmail.organize", "outlook.organize"),
            "document" or "folder" => Has("drive.create", "onedrive.create")
                || Provider == "microsoft" && Has("drive.write", "onedrive.write") && CanSearch(FilesScope),
            "compare" => Provider == "google" && CanSearch(FilesScope),
            "edit" => Provider == "google" && CanSearch(FilesScope) && Capabilities.Contains("drive.write"),
            "rename" or "move" => Provider == "microsoft" && CanSearch(FilesScope) && Capabilities.Contains("onedrive.write"),
            "copy" => CanSearch(FilesScope) && Has("drive.write", "onedrive.write"),
            _ => false
        };
    }

    private bool Has(string google, string microsoft) => Capabilities.Contains(Provider == "google" ? google : microsoft);
}

public sealed record DeskChoice(string Value, string Label);
