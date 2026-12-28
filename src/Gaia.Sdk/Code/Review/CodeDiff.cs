using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Gaia.Sdk.Code;

public enum CodeGutters { Both, Before, After }

public sealed record CodeDiffLine(string? Before, string? After, string Marker, string Text)
{
    public string? HunkRange { get; init; }
}

public sealed record CodeDiffFile(string Path, string Label, string Status, int Additions, int Deletions, CodeDiffLine[] Lines,
    CodeGutters Gutters = CodeGutters.Both)
{
    public string Added => $"+{Additions}";
    public string Removed => $"−{Deletions}";
}

/// <summary>Parses unified Git patches for consistent, numbered review across native clients.</summary>
public static partial class CodeDiff
{
    [GeneratedRegex(@"^@@ -(?<old>[0-9]+)(?:,(?<before>[0-9]+))? \+(?<new>[0-9]+)(?:,(?<after>[0-9]+))? @@",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Hunk();

    public static CodeDiffFile[] Parse(CodeReview? review)
    {
        var metadata = (review?.Files ?? []).OfType<CodeChange>().ToList();
        // Only LF delimits Git records. A Unicode separator inside a changed line
        // must never introduce a selectable header.
        var parts = (review?.Diff ?? "").Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split("\ndiff --git ", StringSplitOptions.None);
        var files = new List<CodeDiffFile>();
        for (int index = 0; index < parts.Length; index++)
        {
            var raw = parts[index];
            if (string.IsNullOrEmpty(raw)) continue;
            var lines = raw.Split('\n');
            var header = index == 0 ? lines[0] : "diff --git " + lines[0];
            var meta = metadata.FirstOrDefault(item => header.EndsWith(" b/" + item.Path, StringComparison.Ordinal));
            var start = header.StartsWith("diff --git ", StringComparison.Ordinal) ? 1 : 0;
            var parsed = new List<CodeDiffLine>();
            var selectable = review is { Truncated: false, Base.Length: > 0, Revision.Length: > 0, Files: { } changes }
                && parts.Length == changes.Length && changes[index] is { Status: "M", Previous: null } change
                && start == 1 && !raw.Contains('\uFFFD') && !raw.Contains('\0')
                && header == $"diff --git a/{change.Path} b/{change.Path}"
                && lines.Contains("--- a/" + change.Path) && lines.Contains("+++ b/" + change.Path)
                && !lines.Any(value => value.StartsWith("old mode ", StringComparison.Ordinal) ||
                    value.StartsWith("new mode ", StringComparison.Ordinal) || value.StartsWith("rename ", StringComparison.Ordinal) ||
                    value.StartsWith("Binary ", StringComparison.Ordinal));
            long old = 0, next = 0;
            bool hunk = false;
            bool addedFile = false;
            bool deletedFile = false;
            for (int i = start; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.StartsWith("@@", StringComparison.Ordinal))
                {
                    var hit = Hunk().Match(line);
                    hunk = hit.Success
                        && long.TryParse(hit.Groups["old"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out old)
                        && long.TryParse(hit.Groups["new"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out next);
                    if (hunk && meta == null)
                    {
                        addedFile |= old == 0 && next == 1 && hit.Groups["before"].Value == "0";
                        deletedFile |= next == 0 && old == 1 && hit.Groups["after"].Value == "0";
                    }
                    parsed.Add(new(null, null, "", line) { HunkRange = hunk && selectable ? hit.Value : null });
                    continue;
                }

                if (line.Length == 0) continue;
                if (!hunk)
                {
                    addedFile |= line == "--- /dev/null" || line.StartsWith("new file mode ", StringComparison.Ordinal);
                    deletedFile |= line == "+++ /dev/null" || line.StartsWith("deleted file mode ", StringComparison.Ordinal);
                    if (line.StartsWith("+++ b/", StringComparison.Ordinal))
                        meta ??= metadata.FirstOrDefault(item => line[6..] == item.Path);
                    if (!line.StartsWith("--- ", StringComparison.Ordinal) && !line.StartsWith("+++ ", StringComparison.Ordinal)
                        && !line.StartsWith("index ", StringComparison.Ordinal))
                        parsed.Add(new(null, null, "", line));
                    continue;
                }

                string? left = line[0] is '-' or ' ' ? (old++).ToString(CultureInfo.InvariantCulture) : null;
                string? right = line[0] is '+' or ' ' ? (next++).ToString(CultureInfo.InvariantCulture) : null;
                parsed.Add(new(left, right, line[..1], line[1..]));
            }

            meta ??= metadata.Count == 1 && parts.Length == 1 ? metadata[0] : null;
            if (meta != null) metadata.Remove(meta);
            var label = meta?.Previous is { } previous ? $"{previous} → {meta.Path}" : meta?.Path ?? header;
            addedFile |= meta?.Status is "A" or "added";
            deletedFile |= meta?.Status is "D" or "deleted";
            var gutters = addedFile && !deletedFile && !parsed.Any(line => line.Before != null) ? CodeGutters.After
                : deletedFile && !addedFile && !parsed.Any(line => line.After != null) ? CodeGutters.Before
                : CodeGutters.Both;
            files.Add(new(meta?.Path ?? "", label, meta?.Status ?? "",
                parsed.Count(line => line.Marker == "+"), parsed.Count(line => line.Marker == "-"), parsed.ToArray(), gutters));
        }

        foreach (var file in metadata)
            files.Add(new(file.Path, file.Path, file.Status, 0, 0, []));

        return [.. files];
    }

    public static string Format(CodeReview? review, string empty)
    {
        if (string.IsNullOrWhiteSpace(review?.Diff)) return empty;
        var result = new StringBuilder();
        foreach (var file in Parse(review))
        {
            if (result.Length > 0) result.AppendLine();
            result.AppendLine(file.Label);
            foreach (var line in file.Lines)
            {
                if (file.Gutters != CodeGutters.After) result.Append((line.Before ?? "").PadLeft(5)).Append(' ');
                if (file.Gutters != CodeGutters.Before) result.Append((line.After ?? "").PadLeft(5)).Append(' ');
                result.Append(line.Marker).AppendLine(line.Text);
            }
        }
        return result.ToString();
    }
}
