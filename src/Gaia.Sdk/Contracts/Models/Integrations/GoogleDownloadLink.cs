using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Gaia.Sdk.Contracts.Models.Integrations;

public sealed partial record GoogleDownloadLink(string Id, string Label, string Provider = "google")
{
    public const int MaximumBytes = 10 * 1024 * 1024;
    private const string Prefix = "/integrations/google/downloads/";

    public static string? ParseId(string value)
    {
        if (!value.StartsWith(Prefix, StringComparison.Ordinal))
            return null;

        var id = value[Prefix.Length..];

        return id.Length == 32 && id.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-') ? id : null;
    }

    public static string? ParseMicrosoftId(string value)
    {
        const string prefix = "/integrations/microsoft/downloads/";

        return value.StartsWith(prefix, StringComparison.Ordinal) ? ParseId(Prefix + value[prefix.Length..]) : null;
    }

    public static IReadOnlyList<GoogleDownloadLink> ParseText(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("/downloads/", StringComparison.Ordinal))
            return [];

        var links = new List<GoogleDownloadLink>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        var references = MarkdownLinks().Matches(text)
            .Where(match => !IsEmbeddedInUrl(text, match.Index))
            .Select(match => match.Groups);

        foreach (var groups in references)
        {
            AddReference(groups["target"].Value, groups["label"].Value, links, seen);
        }

        foreach (var token in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            // Validate the whole token: never extract a relative path from a foreign URL.
            var target = token;

            if (target.Length > 1 && target[0] is '`' or '\'' or '"' && target[^1] == target[0])
                target = target[1..^1];

            AddReference(target, null, links, seen);
        }

        return links;
    }

    private static void AddReference(string target, string? label, List<GoogleDownloadLink> links, HashSet<string> seen)
    {
        var microsoft = ParseMicrosoftId(target);
        var id = microsoft ?? ParseId(target);
        var provider = microsoft == null ? "google" : "microsoft";

        if (id != null && seen.Add(provider + ":" + id))
            links.Add(new(id, label ?? (provider == "google" ? "Google file" : "Microsoft file"), provider));
    }

    private static bool IsEmbeddedInUrl(string text, int index)
    {
        var start = index;

        while (start > 0 && !char.IsWhiteSpace(text[start - 1]))
            start--;

        var prefix = text.AsSpan(start, index - start);

        return prefix.Contains("://", StringComparison.Ordinal) || prefix.StartsWith("//", StringComparison.Ordinal);
    }

    public static string SafeFileName(string? value)
    {
        var name = new string((value ?? "").Select(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-'
            ? character : '_').ToArray()).Trim('.', '_', '-');

        if (name.Length == 0)
            return "google-download.bin";

        if (IsReservedDeviceName(name))
            name = "download-" + name;

        if (name.Length > 120)
        {
            var extension = System.IO.Path.GetExtension(name);
            var supportedExtension = extension.Length is >= 2 and <= 12 && extension.Skip(1).All(char.IsAsciiLetterOrDigit);

            name = supportedExtension ? name[..(120 - extension.Length)] + extension : name[..120];
        }

        return name;
    }

    private static bool IsReservedDeviceName(string name)
    {
        var stem = name.Split('.')[0].ToUpperInvariant();

        return stem is "CON" or "PRN" or "AUX" or "NUL" ||
            stem.Length == 4 &&
            (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
            stem[3] is >= '1' and <= '9';
    }

    [GeneratedRegex(@"(?<!!)\[(?<label>[^\]\r\n]{1,160})\]\((?<target>[^()\s]+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownLinks();
}
