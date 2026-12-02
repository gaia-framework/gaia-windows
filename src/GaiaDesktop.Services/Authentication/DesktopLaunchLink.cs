namespace GaiaDesktop.Services.Authentication;

internal static class DesktopLaunchLink
{
    public static string Render(string? scheme)
    {
        if (string.IsNullOrEmpty(scheme) || !Uri.CheckSchemeName(scheme) ||
            !(scheme == "gaiadesktop" || scheme.StartsWith("gaiadesktop-", StringComparison.Ordinal)))
            return string.Empty;

        return $"<a href=\"{scheme}://open\">Open GAIA</a>";
    }
}
