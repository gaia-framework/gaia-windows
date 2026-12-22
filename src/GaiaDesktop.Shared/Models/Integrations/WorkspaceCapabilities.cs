namespace GaiaDesktop.Shared.Models.Integrations;

public static class WorkspaceCapabilities
{
    public static bool Supports(string provider, string id) => provider switch
    {
        "google" => Shared(id) || id is "gmail.read" or "gmail.send" or "drive.read"
            or "gmail.drafts" or "gmail.organize" or "drive.create" or "drive.write",
        "microsoft" => Shared(id) || id is "outlook.read" or "outlook.send" or "onedrive.read"
            or "outlook.drafts" or "outlook.organize" or "onedrive.create" or "onedrive.write",
        _ => false
    };

    public static bool RequiresV2(string id) => id is "contacts.read" or "contacts.write" or "gmail.drafts"
        or "gmail.organize" or "drive.create" or "drive.write" or "outlook.drafts" or "outlook.organize"
        or "onedrive.create" or "onedrive.write";

    private static bool Shared(string id) => id is "contacts.read" or "contacts.write" or "calendar.read" or "calendar.write";
}
