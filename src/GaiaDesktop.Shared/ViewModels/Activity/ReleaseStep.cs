using System.Text.RegularExpressions;
using Gaia.Sdk.Activity;

namespace GaiaDesktop.Shared.ViewModels.Activity;

/// <summary>Builds editable plan lines. Only a server-returned plan can be approved.</summary>
public sealed record ReleaseField(string Label, string Hint, string Pattern)
{
    public static ReleaseField Repository { get; } = new("GitHub repository", "owner/repo",
        @"[A-Za-z0-9_-]{1,100}/[A-Za-z0-9_][A-Za-z0-9_.-]{0,99}");
    public static ReleaseField Commit { get; } = new("Commit or merge step", "40-character SHA or @1", "[a-f0-9]{40}");
    public static ReleaseField Tag { get; } = new("Git tag", "v1.2.3", "[A-Za-z0-9_][A-Za-z0-9_.-]{0,79}");
    public static ReleaseField Draft { get; } = new("Draft ID or draft step", "123456 or @3", "[1-9][0-9]{0,14}");

    public IEnumerable<string> References(string[] steps, IReadOnlyDictionary<ReleaseField, string> values)
    {
        var repo = values.GetValueOrDefault(Repository);
        var expected = $"draft-release {repo} {values.GetValueOrDefault(Tag)} {values.GetValueOrDefault(Commit)}";
        for (var index = 0; index < steps.Length; index++)
        {
            var step = steps[index];
            var pos = step.IndexOf(": ", StringComparison.Ordinal);
            if (step.StartsWith("after ", StringComparison.Ordinal) && pos >= 0)
                step = step[(pos + 2)..];

            if (this == Commit && step.StartsWith($"merge {repo}#", StringComparison.Ordinal) || this == Draft && expected == step)
                yield return $"@{index + 1}";
        }
    }

    internal bool Valid(string value, string[] steps, IReadOnlyDictionary<ReleaseField, string> values) =>
        !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl) &&
        (References(steps, values).Contains(value) ||
         Regex.IsMatch(value, @"\A" + Pattern + @"\z", RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100)));
}

public sealed record ReleaseStep(string Kind, string Title, params ReleaseField[] Fields)
{
    private static readonly ReleaseField Branch = new("Branch", "main", @"[A-Za-z0-9_][A-Za-z0-9_./-]*");

    private static readonly ReleaseStep[] All =
    [
        new("merge", "Merge pull request", new("Pull request number", "42", "[1-9][0-9]{0,8}"),
            new("PR head commit", "40-character SHA", "[a-f0-9]{40}"), Branch,
            new("Base commit", "40-character SHA", "[a-f0-9]{40}")),
        new("tag", "Create release tag", ReleaseField.Tag, ReleaseField.Commit),
        new("draft-release", "Create draft release", ReleaseField.Tag, ReleaseField.Commit),
        new("dispatch", "Run GitHub workflow", new("Workflow ID", "123456", "[1-9][0-9]{0,14}"), ReleaseField.Tag, ReleaseField.Commit),
        new("publish", "Publish release", ReleaseField.Draft, ReleaseField.Tag, ReleaseField.Commit),
        new("provenance", "Verify npm provenance",
            new("Exact npm package", "@org/name@1.2.3", @"(?:@[a-z0-9._-]+/)?[a-z0-9._-]+@[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9.-]+)?"),
            new("npm distribution tag", "latest", "[a-z][a-z0-9._-]{0,39}"), ReleaseField.Commit),
        new("build", "Check build", ReleaseField.Commit, new("Check name", "Build", ".+")),
        new("sync", "Check branch sync", ReleaseField.Commit, Branch),
        new("published", "Check published release", ReleaseField.Tag, ReleaseField.Commit)
    ];

    internal static string? Caption(string kind) => All.FirstOrDefault(step => step.Kind == kind)?.Title;

    public static IEnumerable<ReleaseStep> Available(DelegationCapabilities policy, bool writes) =>
        All.Where(step => ReleaseOperation.Find(step.Kind) is not { } action || writes && action.Allowed(policy));

    public IEnumerable<ReleaseField> Inputs => Fields.OrderBy(input => input == ReleaseField.Draft).Prepend(ReleaseField.Repository);

    private string ValidateReference(IReadOnlyDictionary<ReleaseField, string> values, string[] steps)
    {
        var commit = values.GetValueOrDefault(ReleaseField.Commit);
        var linked = commit?.StartsWith('@') == true;
        if (Kind is "tag" or "draft-release" && !linked)
            return "Choose an earlier merge step from this repository.";

        if (Kind == "publish" && linked != values[ReleaseField.Draft].StartsWith('@'))
            return "Use a draft step with a merge step, or a draft ID with a commit SHA.";

        if (!linked || Kind is not ("draft-release" or "dispatch" or "publish"))
            return "";

        var expected = $"tag {values[ReleaseField.Repository]} {values[ReleaseField.Tag]} {commit}";
        return steps.Any(step => step == expected || step.StartsWith("after ", StringComparison.Ordinal) &&
            step.EndsWith(": " + expected, StringComparison.Ordinal)) ? "" : "Add a matching release tag step first.";
    }

    public string? Build(IReadOnlyDictionary<ReleaseField, string> values, string[] previous, out string error)
    {
        foreach (var field in Inputs)
        {
            if (values.TryGetValue(field, out var value) && field.Valid(value, previous, values))
                continue;

            error = $"Check {field.Label.ToLowerInvariant()}. Expected {field.Hint}.";
            return null;
        }

        error = ValidateReference(values, previous);
        if (error.Length != 0)
            return null;

        var args = string.Join(" ", Fields.Select(field => values[field]));
        var line = $"{Kind} {values[ReleaseField.Repository]}{(Kind == "merge" ? "#" : " ")}{args}";
        if (line.Length > 240)
            error = "Shorten the step to 240 characters.";
        else if (previous.Contains(line))
            error = "This step is already in the plan.";
        else
            error = "";
        return error.Length == 0 ? line : null;
    }
}
