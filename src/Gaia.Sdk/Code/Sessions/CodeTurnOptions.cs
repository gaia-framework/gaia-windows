namespace Gaia.Sdk.Code;

/// <summary>Per-turn choices shared by managed, local and follow-up requests.</summary>
public sealed record CodeTurnOptions(string? Model = null, CodeReasoning Reasoning = default,
    bool AllowDebug = false, CodePermissions? Permissions = null)
{
    public IReadOnlyList<Guid> AttachmentIds { get; init; } = [];
}

/// <summary>Delegation and workspace policy are set only when starting a new task.</summary>
public sealed record CodeAgentOptions(string? Delegation, string? Workspace = null);
