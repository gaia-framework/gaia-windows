namespace GaiaDesktop.Shared.Models.Integrations;

/// <summary>Only the registered integration endpoints may wake integration refresh.</summary>
public static class IntegrationCallback
{
    public const string RedirectUri = "gaia://oauth-callback";
    private static readonly Uri RedirectEndpoint = new(RedirectUri);

    public static bool IsIntegrationEndpoint(Uri uri) => uri.IsAbsoluteUri
        && string.Equals(uri.Scheme, RedirectEndpoint.Scheme, StringComparison.OrdinalIgnoreCase)
        && uri.Host is "oauth-callback" or "installation-callback"
        && uri.AbsolutePath is "" or "/" && uri.IsDefaultPort
        && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Fragment);

    public static bool HasGoogleFields(Uri uri) => uri.Query.TrimStart('?').Split('&')
        .Any(field => Uri.UnescapeDataString(field.Split('=', 2)[0]).StartsWith("integration", StringComparison.OrdinalIgnoreCase));

    public static bool TryGetGoogleTransaction(Uri uri, out string transactionId)
        => TryGetProviderTransaction(uri, "google", out transactionId);

    public static bool TryGetProviderTransaction(Uri uri, string expectedProvider, out string transactionId)
    {
        transactionId = string.Empty;

        if (!IsIntegrationEndpoint(uri) || uri.Host != "oauth-callback")
            return false;

        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var field in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = field.Split('=', 2);

            if (pair.Length != 2 || !values.TryAdd(Uri.UnescapeDataString(pair[0]), Uri.UnescapeDataString(pair[1])))
                return false;
        }

        if (!values.TryGetValue("integrationProvider", out var provider) || provider != expectedProvider || expectedProvider is not ("google" or "microsoft")
            || !values.TryGetValue("integrationStatus", out var status) || status is not ("connected" or "failed" or "pending")
            || !values.TryGetValue("integrationTxnId", out var id) || string.IsNullOrWhiteSpace(id) || id.Length > 256)
            return false;

        transactionId = id;

        return true;
    }
}
