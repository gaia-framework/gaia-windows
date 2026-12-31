using System.Text.Json;

namespace Gaia.Sdk.Code;

public sealed record CodeBrowserActivity(string Target, string Controller, string Title, int Count);

public sealed record CodeBrowserTarget(string Id, string Label, string Kind, string[]? Origins = null,
    string? Hint = null)
{
    internal bool Valid => !string.IsNullOrWhiteSpace(Id) && !string.IsNullOrWhiteSpace(Label) &&
        Kind is "workspace" or "private" or "chrome" or "computer";

    public bool AllowsAddress(string? address)
    {
        if (Kind is "chrome" or "computer") return address == null;
        if (string.IsNullOrWhiteSpace(address) || address.Any(char.IsControl)) return false;

        if (Kind == "workspace")
            return CodeDebugRequest.ValidPath(address) &&
                Path.GetExtension(address).ToLowerInvariant() is ".html" or ".htm" or
                    ".js" or ".jsx" or ".ts" or ".tsx" or ".mjs" or ".mts" or ".cjs" or ".cts" or
                    ".mjsx" or ".mtsx" or ".cjsx" or ".ctsx";

        return Kind == "private" && address.Length <= 2048 && Uri.TryCreate(address, UriKind.Absolute, out var url) &&
            url.Scheme == "https" && url.UserInfo.Length == 0 &&
            Origins?.Any(value => Uri.TryCreate(value, UriKind.Absolute, out var origin) &&
                origin.GetLeftPart(UriPartial.Authority) == url.GetLeftPart(UriPartial.Authority)) == true;
    }
}

public sealed record CodeBrowserTab(string Id, string Title, bool Active);

public sealed record CodeBrowserEvent(string Id, string Title, DateTimeOffset At, string Actor);

public sealed record CodeBrowserSession(
    string Id, long Version, string TargetId, string Kind, string Label, string Controller, string Address,
    int Width, int Height, string[] Actions, CodeBrowserTab[] Tabs, CodeBrowserEvent[] Events, bool AgentAllowed,
    string? Jpeg = null)
{
    internal CodeBrowserSession Checked(CodeBrowserSession? previous = null)
    {
        if (string.IsNullOrWhiteSpace(Id) || Version < 0 || string.IsNullOrWhiteSpace(TargetId) ||
            Kind is not ("workspace" or "private" or "chrome" or "computer") ||
            Controller is not ("human" or "agent") || Width <= 0 || Height <= 0 ||
            Actions == null || Tabs == null || Events == null ||
            Tabs.Any(tab => tab == null || string.IsNullOrWhiteSpace(tab.Id)) ||
            Events.Any(entry => entry == null || string.IsNullOrWhiteSpace(entry.Id)) ||
            previous != null && (previous.Id != Id || previous.TargetId != TargetId ||
                previous.Kind != Kind || previous.Version > Version))
            throw new JsonException("Invalid browser session response.");

        return this;
    }

    public bool Allows(string operation) => operation == "read" ||
        Actions.Contains(operation, StringComparer.Ordinal) && operation switch
        {
            "close" => true,
            "takeover" => Controller == "agent",
            "release" => Controller == "human" && AgentAllowed,
            _ => Controller == "human"
        };
}

public sealed record CodeBrowserCatalog(CodeBrowserTarget[] Targets, CodeBrowserSession? Session = null);
