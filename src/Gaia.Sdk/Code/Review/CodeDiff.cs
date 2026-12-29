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
            if (string.IsNullOrEmpty(parts[index])) continue;

            var file = new FilePatch(parts[index], index == 0, metadata);
            var selectable = file.CanSelect(review, index, parts.Length);
            files.Add(file.ReadFile(selectable, parts.Length == 1));
        }

        foreach (var file in metadata)
            files.Add(new(file.Path, file.Path, file.Status, 0, 0, []));

        return [.. files];
    }

    private sealed class FilePatch
    {
        private readonly List<CodeChange> remaining;
        private readonly List<CodeDiffLine> parsed = [];
        private readonly string[] lines;
        private readonly string header;
        private readonly bool hasHeader;
        private readonly bool hasInvalidText;
        private CodeChange? metadata;
        private bool added;
        private bool deleted;
        private bool inHunk;
        private long before;
        private long after;

        public FilePatch(string raw, bool first, List<CodeChange> remaining)
        {
            this.remaining = remaining;
            lines = raw.Split('\n');
            header = first ? lines[0] : "diff --git " + lines[0];
            hasHeader = header.StartsWith("diff --git ", StringComparison.Ordinal);
            hasInvalidText = raw.Contains('\uFFFD') || raw.Contains('\0');
            metadata = remaining.FirstOrDefault(item => header.EndsWith(" b/" + item.Path, StringComparison.Ordinal));
        }

        // Only expose hunk actions for unambiguous, complete in-place edits.
        public bool CanSelect(CodeReview? review, int index, int count)
        {
            if (!hasHeader || hasInvalidText ||
                review is not { Truncated: false, Base.Length: > 0, Revision.Length: > 0, Files: { } changes } ||
                count != changes.Length || changes[index] is not { Status: "M", Previous: null } change)
                return false;

            return header == $"diff --git a/{change.Path} b/{change.Path}"
                && lines.Contains("--- a/" + change.Path) && lines.Contains("+++ b/" + change.Path)
                && !lines.Any(IsUnsupportedHeader);
        }

        private static bool IsUnsupportedHeader(string line) =>
            line.StartsWith("old mode ", StringComparison.Ordinal) ||
            line.StartsWith("new mode ", StringComparison.Ordinal) ||
            line.StartsWith("rename ", StringComparison.Ordinal) ||
            line.StartsWith("Binary ", StringComparison.Ordinal);

        public CodeDiffFile ReadFile(bool selectable, bool singleFile)
        {
            for (int i = hasHeader ? 1 : 0; i < lines.Length; i++)
                ReadLine(lines[i], selectable);

            if (metadata == null && singleFile && remaining.Count == 1)
                metadata = remaining[0];

            if (metadata != null) remaining.Remove(metadata);

            var label = metadata?.Previous is { } previous ? $"{previous} → {metadata.Path}" : metadata?.Path ?? header;
            added |= metadata?.Status is "A" or "added";
            deleted |= metadata?.Status is "D" or "deleted";

            return new(metadata?.Path ?? "", label, metadata?.Status ?? "",
                parsed.Count(line => line.Marker == "+"), parsed.Count(line => line.Marker == "-"), [.. parsed], Gutters());
        }

        private void ReadLine(string line, bool selectable)
        {
            if (line.Length == 0) return;

            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                StartHunk(line, selectable);
                return;
            }

            if (!inHunk)
            {
                ReadHeader(line);
                return;
            }

            string? left = line[0] is '-' or ' ' ? (before++).ToString(CultureInfo.InvariantCulture) : null;
            string? right = line[0] is '+' or ' ' ? (after++).ToString(CultureInfo.InvariantCulture) : null;
            parsed.Add(new(left, right, line[..1], line[1..]));
        }

        private void StartHunk(string line, bool selectable)
        {
            var hit = Hunk().Match(line);
            inHunk = hit.Success
                && long.TryParse(hit.Groups["old"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out before)
                && long.TryParse(hit.Groups["new"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out after);

            if (inHunk && metadata == null)
            {
                added |= before == 0 && after == 1 && hit.Groups["before"].Value == "0";
                deleted |= after == 0 && before == 1 && hit.Groups["after"].Value == "0";
            }

            parsed.Add(new(null, null, "", line) { HunkRange = inHunk && selectable ? hit.Value : null });
        }

        private void ReadHeader(string line)
        {
            added |= line == "--- /dev/null" || line.StartsWith("new file mode ", StringComparison.Ordinal);
            deleted |= line == "+++ /dev/null" || line.StartsWith("deleted file mode ", StringComparison.Ordinal);
            if (line.StartsWith("+++ b/", StringComparison.Ordinal))
                metadata ??= remaining.FirstOrDefault(item => line[6..] == item.Path);

            if (!line.StartsWith("--- ", StringComparison.Ordinal) && !line.StartsWith("+++ ", StringComparison.Ordinal)
                && !line.StartsWith("index ", StringComparison.Ordinal))
                parsed.Add(new(null, null, "", line));
        }

        private CodeGutters Gutters()
        {
            if (added && !deleted && !parsed.Any(line => line.Before != null)) return CodeGutters.After;
            if (deleted && !added && !parsed.Any(line => line.After != null)) return CodeGutters.Before;

            return CodeGutters.Both;
        }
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
