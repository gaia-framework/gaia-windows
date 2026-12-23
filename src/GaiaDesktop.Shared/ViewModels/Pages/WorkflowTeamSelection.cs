using System.Text.Json.Nodes;
using Gaia.Sdk.Contracts.Dto.Subagents;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed record WorkflowTeamSelection(string Id, int Revision, string Label)
{
    public static WorkflowTeamSelection None { get; } = new("", 0, "Single agent");

    public static IReadOnlyList<WorkflowTeamSelection> Options(TeamCapabilities? capabilities, string? projectId)
    {
        if (capabilities is not { Enabled: true, CoordinationVersion: >= 1 }) return [];
        return [None, .. capabilities.Presets
            .Where(item => item.ProjectId == null || item.ProjectId == projectId)
            .Select(item => new WorkflowTeamSelection(item.Id, item.Revision, $"{item.Name} · Revision {item.Revision}"))];
    }

    public void Apply(JsonObject node)
    {
        if (node["kind"]?.ToString() != "agent") throw new ArgumentException("Choose an agent step.", nameof(node));
        if (Id.Length == 0)
        {
            node.Remove("teamId");
            node.Remove("teamRevision");
            return;
        }

        node["teamId"] = Id;
        node["teamRevision"] = Revision;
    }
}
