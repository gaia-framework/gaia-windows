using Gaia.Sdk.Code;

namespace GaiaDesktop.Shared.ViewModels.Code;

/// <summary>A single decision tied to a reviewed snapshot, independent of later page refreshes.</summary>
public sealed record CodePublication(CodeSession Session, string Action, string? BaseBranch)
{
    private const string Commit = "commit";
    private const string Merge = "merge";

    public (string Title, string Label) Decision => Action switch
    {
        Commit => ("Commit changes?", "Commit"),
        "push" => ("Push the reviewed commit?", "Push"),
        "draft" => ("Open a draft pull request?", "Open draft"),
        "ready" => ("Mark the draft ready for review?", "Mark ready"),
        Merge => ("Merge the pull request on GitHub?", "Merge PR"),
        _ => throw new InvalidOperationException("Unknown publication action.")
    };

    public string? InputLabel => Action switch
    {
        Commit => "Commit message",
        "draft" => "Pull request title",
        Merge => $"Type {Session.Branch} to confirm",
        _ => null
    };

    public string Details
    {
        get
        {
            if (Action == Commit)
                return "Commit all reviewed files in this workspace. Pushing requires separate approval.";

            var details = $"Destination  {Session.Destination}\nCommit  {Session.CommitSha}";
            if (Session.Github == true && (Session.BaseBranch ?? BaseBranch) is { } branch)
                details += $"\nBase branch  {branch}";
            if (Session.PullRequest != null) details += $"\nPull request  {Session.PullRequest}";
            if (Action == Merge) details += "\n\nThis updates the pull request’s base branch.";
            return details;
        }
    }

    public bool CanConfirm(string? input) => Action switch
    {
        Merge => !string.IsNullOrWhiteSpace(input) && input == Session.Branch,
        Commit or "draft" => !string.IsNullOrWhiteSpace(input),
        "ready" or "push" => input == null,
        _ => false
    };
}
