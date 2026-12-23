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

public sealed class WorkflowTeamBindings(WorkflowTemplatePreview preview, TeamCapabilities? capabilities)
{
    public JsonObject Bindings { get; } = new();

    public string? ProjectId { get; private set; }

    public IReadOnlyList<WorkflowTeamSelection> Choices { get; private set; } = Available(capabilities, null);

    private static WorkflowTeamSelection[] Available(TeamCapabilities? teams, string? projectId) =>
        WorkflowTeamSelection.Options(teams, projectId).Where(item => item.Id.Length > 0 && item.Revision > 0).ToArray();

    public void ChangeProject(string? id)
    {
        if (ProjectId == id) return;

        ProjectId = id;
        Choices = Available(capabilities, id);
        foreach (var field in preview.Fields)
        {
            if (field.TeamRevisionSlot == null) continue;

            Bindings.Remove(field.Id);
            Bindings.Remove(field.TeamRevisionSlot);
        }
    }

    public WorkflowTeamSelection? Selected(WorkflowTemplateField field) =>
        Choices.FirstOrDefault(team => team.Id == Bindings[field.Id]?.GetValue<string>() &&
            team.Revision == Bindings[field.TeamRevisionSlot!]?.GetValue<int>());

    public void Choose(WorkflowTemplateField field, WorkflowTeamSelection team)
    {
        if (field.TeamRevisionSlot == null || !Choices.Contains(team))
            throw new FormatException("Choose a saved team in the selected project.");

        Bindings[field.Id] = team.Id;
        Bindings[field.TeamRevisionSlot] = team.Revision;
    }
}
