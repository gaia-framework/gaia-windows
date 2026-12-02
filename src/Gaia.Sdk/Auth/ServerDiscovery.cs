using System.Net;
using System.Text.Json;

namespace Gaia.Sdk.Auth;

public sealed record ServerProfile(string Website, string Issuer, string ApiBase);

public static class ServerDiscovery
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false,
    })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 65536,
    };

    public static async Task<ServerProfile> DiscoverAsync(string address, CancellationToken cancellationToken)
    {
        var input = address.Trim();
        var origin = Origin(input.Contains("://", StringComparison.Ordinal) ? input : "https://" + input);
        var profile = await FetchAsync(origin, Client, cancellationToken);
        if (origin != profile.Website && origin != profile.Issuer)
            throw new InvalidDataException("This website is not listed by the GAIA server.");

        return profile;
    }

    public static Task ConfirmAsync(ServerProfile reviewed, CancellationToken cancellationToken) =>
        ConfirmAsync(reviewed, Client, cancellationToken);

    internal static async Task ConfirmAsync(ServerProfile reviewed, HttpClient client, CancellationToken cancellationToken)
    {
        if (await FetchAsync(reviewed.Issuer, client, cancellationToken) != reviewed)
            throw new InvalidDataException("The account server returned different addresses. Review the website again.");
    }

    private static async Task<ServerProfile> FetchAsync(string origin, HttpClient client, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, origin + "/.well-known/oauth-authorization-server");
        request.Headers.Accept.ParseAdd("application/json");

        using var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new InvalidDataException("The website did not return GAIA connection settings.");

        using var metadata = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        return Parse(metadata.RootElement);
    }

    internal static ServerProfile Parse(JsonElement metadata)
    {
        if (!metadata.TryGetProperty("gaia_mobile", out var mobile)
            || mobile.GetProperty("version").GetInt32() != 1
            || !mobile.TryGetProperty("winui_login", out var capability)
            || capability.GetString() != "loopback_v1"
            || !metadata.GetProperty("code_challenge_methods_supported").EnumerateArray().Any(m => m.GetString() == "S256"))
            throw new InvalidDataException("Enable Windows app discovery on this GAIA server.");

        var issuerAddress = metadata.GetProperty("issuer").GetString()!;
        var websiteAddress = mobile.GetProperty("frontend_url").GetString()!;
        var website = Origin(websiteAddress);
        var api = mobile.GetProperty("api_base_url").GetString()!;
        var profile = new ServerProfile(website, issuerAddress, api);
        if (websiteAddress.TrimEnd('/') != website || !IsValidProfile(profile)
            || metadata.GetProperty("authorization_endpoint").GetString() != api + "/oauth/authorize"
            || metadata.GetProperty("token_endpoint").GetString() != api + "/oauth/token"
            || metadata.GetProperty("revocation_endpoint").GetString() != api + "/oauth/revoke")
            throw new InvalidDataException("The GAIA server returned inconsistent addresses.");

        return profile;
    }

    public static bool IsValidProfile(ServerProfile? profile)
    {
        if (profile is not { Website: { Length: > 0 }, Issuer: { Length: > 0 }, ApiBase: { Length: > 0 } })
            return false;

        try
        {
            var prefix = profile.Issuer + "/";
            return Origin(profile.Website) == profile.Website
                && Origin(profile.Issuer) == profile.Issuer
                && Origin(profile.ApiBase) == profile.Issuer
                && (profile.ApiBase == profile.Issuer || (profile.ApiBase.StartsWith(prefix, StringComparison.Ordinal)
                    && profile.ApiBase[prefix.Length..].Split('/').All(IsPathSegment)));
        }
        catch (InvalidDataException) { return false; }
    }

    private static bool IsPathSegment(string value) => value.Length > 0 && value is not "." and not ".."
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~');

    private static string Origin(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl) || value.IndexOfAny(['\\', '?', '#', '@']) >= 0
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidDataException("Enter the HTTPS address you use to open GAIA.");

        return uri.GetLeftPart(UriPartial.Authority);
    }
}
