namespace Gaia.Sdk.Code;

/// <summary>Per-turn choices shared by managed, local and follow-up requests.</summary>
public sealed record CodeTurnOptions(string? Model = null, CodeReasoning Reasoning = default,
    bool AllowDebug = false, CodePermissions? Permissions = null)
{
    public IReadOnlyList<Guid> AttachmentIds { get; init; } = [];

    /// <summary>
    /// Head displayed when a person sends a follow-up from the main composer.
    /// This does not authorize publication. Omit for generated turns and handoffs.
    /// </summary>
    public string? GithubHead { get; init; }
}

/// <summary>Delegation, workspace policy and optional branch for a new task.</summary>
public sealed record CodeAgentOptions(string? Delegation, string? Workspace = null)
{
    public string? BranchName { get; init; }

    public CodeCheckoutOptions? Checkout { get; init; }
}
