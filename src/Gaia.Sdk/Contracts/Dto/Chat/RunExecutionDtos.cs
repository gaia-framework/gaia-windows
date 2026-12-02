using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Dto.Chat;

public sealed class RunExecutionSettingsDto
{
    public int? Version { get; set; }
    public bool? Durable { get; set; }
    public long? MaxToolCallRounds { get; set; }
    public long? MaxDurationMs { get; set; }
    public string? DeadlineAt { get; set; }
    public JsonElement? Context { get; set; }
    public Dictionary<string, long?>? Budget { get; set; }
}

public sealed class RunExecutionStatusDto
{
    public string RunId { get; set; } = "";
    public RunExecutionSettingsDto? Settings { get; set; }
    public long ConsumedToolRounds { get; set; }
    public long Compactions { get; set; }
    public bool RecoveryRequired { get; set; }
    public bool BudgetRequired { get; set; }
    public long? PolicyRevision { get; set; }
    public List<string> UncertainToolCallIds { get; set; } = [];
    public JsonElement? SharedBudget { get; set; }
}

public sealed class RunPolicyExtensionDto
{
    public string IdempotencyKey { get; set; } = "";
    public long ExpectedRevision { get; set; }
    // Dictionary entries preserve explicit null (unlimited) separately from omitted limit keys.
    public Dictionary<string, object?> Limits { get; set; } = [];
}

public sealed class RunPolicyRevisionDto
{
    public long Revision { get; set; }
    public RunExecutionSettingsDto Settings { get; set; } = new();
}

public sealed class RunPauseDto
{
    public string RunId { get; init; } = "";
    public string StatusDetail { get; init; } = "";
    public string Title => StatusDetail == "waiting_for_budget" ? "Run paused for budget" : "Run paused for recovery";
    public string Message => StatusDetail == "waiting_for_budget"
        ? "Saved work is retained. Review and extend the configured budget, then resume this Run. Reconnecting does not increase its budget."
        : "Saved work is retained. Review the saved execution state and unresolved action outcomes before resuming this Run.";
    public static bool IsPaused(string? status, string? detail) => status == "running" && detail is "waiting_for_budget" or "waiting_for_recovery";
}
