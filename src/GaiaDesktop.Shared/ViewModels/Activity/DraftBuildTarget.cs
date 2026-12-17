namespace GaiaDesktop.Shared.ViewModels.Activity;

/// <summary>Accept a suggestion only for an unambiguous commit in the currently reviewed draft.</summary>
internal static class DraftBuildTarget
{
    public static bool Matches(IEnumerable<string> lines, string repository, string commit, string check)
    {
        var found = false;
        foreach (var line in lines)
        {
            var label = StepLabel(line);
            if (label == check)
                return false;

            var fields = label.Split(' ');
            if (fields.Length < 4 || fields[1].Split('#')[0] != repository)
                continue;

            var pin = fields switch
            {
                ["build", _, _, ..] or ["sync", _, _, _] or ["dependency", _, _, _, _] => fields[2],
                ["published", _, _, _] or ["merged" or "provenance", _, _, _, _] => fields[^1],
                _ => null
            };
            if (pin == null)
                continue;

            if (pin != commit)
                return false;

            found = true;
        }

        return found;
    }

    private static string StepLabel(string line)
    {
        var start = line.IndexOf(": ", StringComparison.Ordinal);
        return start > 6 && line.StartsWith("after ", StringComparison.Ordinal) ? line[(start + 2)..] : line;
    }
}
