using Gaia.Sdk.Activity;
using System.Text;

namespace GaiaDesktop.Shared.ViewModels.Activity;

public sealed record ReleaseOperation(string Verb, string Title, string Target, string Effect)
{
    public static IReadOnlyList<ReleaseOperation> Known { get; } =
    [
        new("branch", "Create branch", "org/repo SHA release/1.2.3", "Creates a branch at the specified commit."),
        new("apply-patch", "Apply dependency patch", "org/repo PREPARED_ASSIGNMENT_UUID STEP_NUMBER gaia/topic",
            "Writes the reviewed files to a new branch. Inspect the patch before approving."),
        new("draft-pr", "Open draft PR", "org/repo headBranch baseBranch", "Creates a draft visible to repository readers."),
        new("merge", "Merge pull request", "org/repo#42 HEAD_SHA main BASE_SHA", "Changes the target branch and may trigger builds."),
        new("tag", "Create release tag", "org/repo v1.2.3 @1",
            "Creates a tag at the verified merge commit. This can trigger publication or deployment."),
        new("draft-release", "Create draft release", "org/repo v1.2.3 @1",
            "Creates a GitHub release draft for the tag. Publishing requires a separate listed step."),
        new("publish", "Publish release", "org/repo DRAFT_RELEASE_ID TAG SHA", "Makes the draft visible to repository readers."),
        new("dispatch", "Run GitHub workflow", "org/repo WORKFLOW_ID TAG SHA",
            "Runs workflow defaults at the specified tag. This may publish artifacts or deploy."),
        new("rerun", "Retry workflow", "org/repo RUN_ID ATTEMPT SHA", "A repeat run may repeat external changes.")
    ];

    public static ReleaseOperation Provenance { get; } = new("provenance", "Verify npm provenance",
        "org/repo @org/name@1.2.3 latest @1", "Checks the public npm release against the repository and commit.");

    public const string Warning =
        "GAIA can make each change below once without asking again. A release may become public immediately. " +
        "Pause or freeze changes to require approval for remaining actions.";

    public bool Allowed(DelegationCapabilities policy) =>
        policy is { Enabled: true, Mode: "execute", Frozen: false } &&
        (Verb == "draft-pr" ? policy.Drafts : policy.ReleaseActions.Contains(Verb));

    public static ReleaseOperation? Find(string verb) => Known.FirstOrDefault(operation => operation.Verb == verb);

    internal static bool ReadablePatch(DelegationStep step) =>
        (step.Kind == "apply-patch" || step is { Kind: "patch", Status: "verified" }) &&
        !string.IsNullOrWhiteSpace(step.Patch) && Encoding.UTF8.GetByteCount(step.Patch) <= 128 * 1024;
}
