using Gaia.Sdk.Contracts.Models.Integrations;
using Gaia.Sdk.Integrations.Desk;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public sealed record DeskOperation(string Kind, string Label, string Action, string Hint)
{
    public static IReadOnlyList<DeskOperation> All { get; } =
    [
        new("contact", "Contact", "Save contact", "Create a contact or edit one in GAIA or Google. Private details stay in GAIA."),
        new("draft", "Email draft", "Save draft", "Save privately or create a draft in the selected mailbox. Sending a separate copy leaves the draft in place."),
        new("send", "Send email", "Send email", "This sends an email from the selected account. Check the recipients before sending."),
        new("summary", "Summarize messages", "Summarize messages", "Search and select the messages to summarize. No replies will be sent."),
        new("organize", "Organize mail", "Apply mail changes", "Only the selected messages will change. New mail is excluded."),
        new("document", "New document", "Create document", "Create a new copy. Choose GAIA to download it or attach it to an email later."),
        new("edit", "Edit Google Doc", "Replace document text", "Enter the full text for a single-tab Google Doc. Only the changed range is replaced. Its formatting may change."),
        new("compare", "Compare files", "Compare files", "Select two private documents or two Google Docs. Only their text is compared."),
        new("folder", "New folder", "Create folder", "Create a folder under the selected parent. Check who can access that location."),
        new("rename", "Rename file", "Rename file", "Choose a private OneDrive file. Keep the original file extension."),
        new("copy", "Copy file", "Copy file", "Choose a private file and a private destination folder in the same drive."),
        new("move", "Move file", "Move file", "Choose another private folder in the same OneDrive. Rename the file separately.")
    ];

    public static DeskOperation? Find(string kind) => All.FirstOrDefault(op => op.Kind == kind);

    public DeskSection Section => Kind switch
    {
        "contact" => DeskSection.People,
        "send" or "draft" or "summary" or "organize" => DeskSection.Mail,
        _ => DeskSection.Files
    };

    public bool IsMail => Kind is "draft" or "send";

    public bool IsContact => Kind == "contact";

    public bool IsDocument => Kind == "document";

    public bool IsOrganize => Kind == "organize";

    public bool HasBody => IsMail || Kind is "document" or "edit";

    public bool HasDestination => Kind is "document" or "folder" or "copy" or "move";

    public bool Multiple => Kind is "organize" or "summary" or "compare";

    public bool HasResource => IsContact || IsMail || Kind is "edit" or "rename" or "move" or "copy";

    public string TitleLabel => Kind switch
    {
        "contact" => "Full name",
        "send" or "draft" => "Subject",
        "summary" or "organize" or "compare" => "Review title",
        "rename" => "New name",
        "folder" => "Folder name",
        _ => "File name"
    };

    public string? Source => Kind switch
    {
        "contact" => "contacts",
        "send" or "draft" or "summary" or "organize" => "mail",
        "document" or "folder" => null,
        _ => "files"
    };

    public string ActionLabel(DeskInput input) => input switch
    {
        { Provider: "local", Kind: "draft" } => "Keep draft in GAIA",
        { Provider: "local" } => "Save in GAIA",
        { Kind: "draft", Provider: "google" } => "Save to Gmail drafts",
        { Kind: "draft", Provider: "microsoft" } => "Save to Outlook drafts",
        { Kind: "document", Provider: "google" } => "Save to Google Drive",
        { Kind: "document", Provider: "microsoft" } => "Save to OneDrive",
        { Kind: "organize" } when input.Ids != null => $"{MailAction(input.Action)} ({input.Ids.Length})",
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
        "files" => Has("drive.read", "onedrive.read"),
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
                || Provider == "microsoft" && Has("drive.write", "onedrive.write") && CanSearch("files"),
            "compare" => Provider == "google" && CanSearch("files"),
            "edit" => Provider == "google" && CanSearch("files") && Capabilities.Contains("drive.write"),
            "rename" or "move" => Provider == "microsoft" && CanSearch("files") && Capabilities.Contains("onedrive.write"),
            "copy" => CanSearch("files") && Has("drive.write", "onedrive.write"),
            _ => false
        };
    }

    private bool Has(string google, string microsoft) => Capabilities.Contains(Provider == "google" ? google : microsoft);
}

public sealed record DeskChoice(string Value, string Label);
