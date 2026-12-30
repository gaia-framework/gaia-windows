using Gaia.Sdk.Code;

namespace GaiaDesktop.Shared.ViewModels.Code;

/// <summary>A single decision tied to a reviewed snapshot, independent of later page refreshes.</summary>
public sealed record CodePublication(CodeSession Session, string Action, string? BaseBranch)
{
    public (string Title, string Label) Decision => Action switch
    {
        "commit" => ("Commit changes?", "Commit"),
        "push" => ("Push the reviewed commit?", "Push"),
        "draft" => ("Open a draft pull request?", "Open draft"),
        "ready" => ("Mark the draft ready for review?", "Mark ready"),
        "merge" => ("Merge the pull request on GitHub?", "Merge PR"),
        _ => throw new InvalidOperationException("Unknown publication action.")
    };

    public string? InputLabel => Action switch
    {
        "commit" => "Commit message",
        "draft" => "Pull request title",
        "merge" => $"Type {Session.Branch} to confirm",
        _ => null
    };

    public string Details
    {
        get
        {
            if (Action == "commit")
                return "Commit all reviewed files in this workspace. Pushing requires separate approval.";

            var details = $"Destination  {Session.Destination}\nCommit  {Session.CommitSha}";
            if (Session.Github == true && BaseBranch != null) details += $"\nBase branch  {BaseBranch}";
            if (Session.PullRequest != null) details += $"\nPull request  {Session.PullRequest}";
            if (Action == "merge") details += "\n\nThis updates the pull request’s base branch.";
            return details;
        }
    }

    public bool CanConfirm(string? input) => Action switch
    {
        "merge" => !string.IsNullOrWhiteSpace(input) && input == Session.Branch,
        "commit" or "draft" => !string.IsNullOrWhiteSpace(input),
        "ready" or "push" => input == null,
        _ => false
    };
}
