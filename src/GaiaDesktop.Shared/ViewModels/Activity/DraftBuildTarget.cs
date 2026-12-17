namespace GaiaDesktop.Shared.ViewModels.Activity;

/// <summary>Accept a suggestion only for an unambiguous commit in the currently reviewed draft.</summary>
internal static class DraftBuildTarget
{
    public static bool Matches(string[] lines, string repository, string commit, string check)
    {
        var found = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var label = StepLabel(lines[i], i);
            if (label == check)
                return false;

            var fields = label.Split(' ');
            if (fields.Length < 4 || !MatchesRepository(fields[0], fields[1], repository))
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

    private static bool MatchesRepository(string kind, string target, string repository)
    {
        if (kind != "merged")
            return target == repository;

        return target.Split('#') is [var repo, var number] && repo == repository &&
            number.Length is > 0 and <= 9 && number[0] != '0' && number.All(char.IsAsciiDigit);
    }

    private static string StepLabel(string line, int previousCount)
    {
        var start = line.IndexOf(": ", StringComparison.Ordinal);
        if (start <= 6 || !line.StartsWith("after ", StringComparison.Ordinal) ||
            !ActivityPlanEditor.ValidDependencies(line[6..start], previousCount))
            return line;

        return line[(start + 2)..];
    }
}
