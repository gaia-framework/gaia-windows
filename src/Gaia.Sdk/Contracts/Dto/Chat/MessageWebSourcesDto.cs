using Newtonsoft.Json;
using System.Text.Json.Serialization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Gaia.Sdk.Contracts.Dto.Chat;

public sealed class MessageWebSourcesDto
{
    private const string ExtractedPageKind = "extracted_page";

    [JsonProperty("version")]
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonProperty("entries")]
    [JsonPropertyName("entries")]
    public List<MessageWebSourceDto> Entries { get; set; } = new();

    public MessageWebSourcesDto Clone() => new()
    {
        Version = Version,
        Entries = Entries?.Where(entry => entry != null).Select(entry => entry.Clone()).ToList() ?? new(),
    };

    public IReadOnlyList<MessageWebSourceDto> GetDisplayEntries()
    {
        if (Version != 1 || Entries == null) return Array.Empty<MessageWebSourceDto>();

        // Group only the presentation. Captures and their source references remain intact in Entries.
        var pages = new Dictionary<string, List<MessageWebSourceDto>>(StringComparer.Ordinal);
        var orderedPages = new List<List<MessageWebSourceDto>>();

        foreach (var entry in Entries)
        {
            if (entry?.SafeUri is not { } uri
                || entry.ObservedKind is not ("search_result" or ExtractedPageKind)) continue;

            var pageUrl = PageUrlKey(entry.Url, uri);

            if (!pages.TryGetValue(pageUrl, out var group))
            {
                pages[pageUrl] = group = new();
                orderedPages.Add(group);
            }

            group.Add(entry);
        }

        return orderedPages.Select(SummarizePage).OrderByDescending(entry => entry.CitedInAnswer).ToList();
    }

    private static readonly char[] PathDelimiters = ['/', '?', '#'];

    private static string PageUrlKey(string originalUrl, Uri uri)
    {
        // Uri canonicalizes escaped unreserved characters. Keep the original path/query
        // spelling and use Uri only for the normalized scheme, host and port.
        var authorityStart = originalUrl.IndexOf("://", StringComparison.Ordinal) + 3;
        var pathStart = originalUrl.IndexOfAny(PathDelimiters, authorityStart);
        var fragmentStart = originalUrl.IndexOf('#', authorityStart);
        string pathAndQuery;
        if (pathStart < 0)
            pathAndQuery = string.Empty;
        else
            pathAndQuery = originalUrl.Substring(pathStart, (fragmentStart < 0 ? originalUrl.Length : fragmentStart) - pathStart);

        if (pathAndQuery.Length == 0 || pathAndQuery[0] == '?') pathAndQuery = "/" + pathAndQuery;

        return uri.GetLeftPart(UriPartial.Authority) + pathAndQuery;
    }

    private static MessageWebSourceDto SummarizePage(List<MessageWebSourceDto> group)
    {
        var opened = group.FirstOrDefault(entry => entry.ObservedKind == ExtractedPageKind);
        var display = (opened ?? group[0]).Clone();
        display.Title = group.Where(entry => entry.ObservedKind == ExtractedPageKind).Select(DescriptiveTitle).FirstOrDefault(title => title != null)
            ?? group.Select(DescriptiveTitle).FirstOrDefault(title => title != null)
            ?? display.SafeUri!.Host;
        display.FaviconUrl = group.Where(entry => entry.ObservedKind == ExtractedPageKind).Select(entry => entry.SafeFaviconUri?.AbsoluteUri).FirstOrDefault(uri => uri != null)
            ?? group.Select(entry => entry.SafeFaviconUri?.AbsoluteUri).FirstOrDefault(uri => uri != null);
        display.CitedInAnswer = group.Any(entry => entry.CitedInAnswer);

        return display;
    }

    private static string? DescriptiveTitle(MessageWebSourceDto entry)
    {
        var title = entry.Title?.Trim();
        var uri = entry.SafeUri!;

        if (string.IsNullOrEmpty(title)
            || string.Equals(title, uri.Host, StringComparison.OrdinalIgnoreCase)
            || string.Equals(title, uri.Authority, StringComparison.OrdinalIgnoreCase)
            || (Uri.TryCreate(title, UriKind.Absolute, out var titleUri)
                && (titleUri.Scheme == Uri.UriSchemeHttps || titleUri.Scheme == Uri.UriSchemeHttp))) return null;

        return title;
    }
}

public sealed class MessageWebSourceDto
{
    [JsonProperty("sourceRef"), JsonPropertyName("sourceRef")]
    public string SourceRef { get; set; } = string.Empty;

    [JsonProperty("toolInvocationId"), JsonPropertyName("toolInvocationId")]
    public string ToolInvocationId { get; set; } = string.Empty;

    [JsonProperty("url"), JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonProperty("title"), JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonProperty("faviconUrl", NullValueHandling = NullValueHandling.Ignore)]
    [JsonPropertyName("faviconUrl"), System.Text.Json.Serialization.JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FaviconUrl { get; set; }

    [JsonProperty("observedKind"), JsonPropertyName("observedKind")]
    public string ObservedKind { get; set; } = string.Empty;

    [JsonProperty("observedAt"), JsonPropertyName("observedAt")]
    public string ObservedAt { get; set; } = string.Empty;

    [JsonProperty("citedInAnswer"), JsonPropertyName("citedInAnswer")]
    public bool CitedInAnswer { get; set; }

    [Newtonsoft.Json.JsonIgnore, System.Text.Json.Serialization.JsonIgnore]
    public Uri? SafeUri => !string.IsNullOrWhiteSpace(Url)
        && Url.Length <= 2048
        && !Url.Any(character => character <= 32 || character == 127)
        && Uri.TryCreate(Url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && string.IsNullOrEmpty(uri.UserInfo)
        && !uri.IsLoopback
            ? uri
            : null;

    public MessageWebSourceDto Clone() => (MessageWebSourceDto)MemberwiseClone();

    [Newtonsoft.Json.JsonIgnore, System.Text.Json.Serialization.JsonIgnore]
    public Uri? SafeFaviconUri => WebSourceIconUrl.Parse(FaviconUrl);
}

/// <summary>Validation for recorded remote icons, independent of page navigation.</summary>
public static class WebSourceIconUrl
{
    private static readonly Regex SensitiveKey = new(@"(?:^(?:sig|key)$|token|secret|password|signature|credential|api[-_]?key|authorization|x-amz-|x-goog-)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public static Uri? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048
            || value.Any(character => character <= 32 || character == 127 || character == '\\')
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.Port != 443 || uri.IsLoopback) return null;

        var host = uri.IdnHost.TrimEnd('.');

        if (IPAddress.TryParse(host.Trim('[', ']'), out var address))
        {
            if (!IsPublicAddress(address)) return null;
        }
        else if (!host.Contains('.') || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".home", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".test", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase)) return null;

        foreach (var parameter in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var key = Uri.UnescapeDataString(parameter.Split('=', 2)[0].Replace('+', ' '));

            if (SensitiveKey.IsMatch(key)) return null;
        }

        return new UriBuilder(uri) { Fragment = string.Empty, Port = -1 }.Uri;
    }

    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();

        if (IPAddress.IsLoopback(address)) return false;

        var bytes = address.GetAddressBytes();
        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => IsPublicIPv4(bytes),
            AddressFamily.InterNetworkV6 => IsPublicIPv6(bytes),
            _ => false
        };
    }

    private static bool IsPublicIPv4(byte[] bytes)
    {
        return bytes[0] switch
        {
            0 or 10 or 127 or >= 224 => false,
            100 => bytes[1] is < 64 or > 127,
            169 => bytes[1] != 254,
            172 => bytes[1] is < 16 or > 31,
            192 => bytes[1] is not (0 or 2 or 168),
            198 => bytes[1] is not (18 or 19) && !(bytes[1] == 51 && bytes[2] == 100),
            203 => !(bytes[1] == 0 && bytes[2] == 113),
            _ => true
        };
    }

    // Restrict IPv6 to global unicast, excluding transition and documentation ranges.
    private static bool IsPublicIPv6(byte[] bytes) =>
        (bytes[0] & 0xe0) == 0x20
        && !(bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] < 0x20)
        && !(bytes[0] == 0x20 && bytes[1] == 0x02);
}
