using System.Text.Json.Nodes;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public static class WorkflowStepGroups
{
    private const string GroupsKey = "groups";

    public const int MaxGroups = 64;

    public static IReadOnlyList<JsonObject> Read(JsonObject definition) =>
        (definition[GroupsKey] as JsonArray ?? []).OfType<JsonObject>().ToArray();

    public static HashSet<string> Members(JsonObject group) =>
        (group["nodeIds"] as JsonArray ?? []).OfType<JsonValue>().Select(id => id.ToString()).ToHashSet();

    public static HashSet<string> Occupied(JsonObject definition, string? exceptId) =>
        Read(definition).Where(group => group["id"]?.ToString() != exceptId).SelectMany(Members).ToHashSet();

    public static bool Save(JsonObject definition, string? id, string label, IReadOnlySet<string> members)
    {
        label = label.Trim();
        if (label.Length is 0 or > 160) return false;

        var groups = Read(definition);
        var existing = groups.FirstOrDefault(group => group["id"]?.ToString() == id);
        if (id is null ? groups.Count >= MaxGroups : existing is null) return false;
        if (Occupied(definition, id).Overlaps(members)) return false;

        var ordered = (definition["nodes"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(node => node["id"]?.ToString()).OfType<string>().Where(members.Contains).Distinct().ToArray();
        if (ordered.Length != members.Count) return false;

        var group = existing ?? new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["collapsed"] = false };
        group["label"] = label;
        group["nodeIds"] = new JsonArray(ordered.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        if (existing is null)
        {
            definition[GroupsKey] ??= new JsonArray();
            definition[GroupsKey]!.AsArray().Add(group);
        }
        return true;
    }

    public static bool Remove(JsonObject definition, string id)
    {
        var group = Read(definition).FirstOrDefault(item => item["id"]?.ToString() == id);
        return group is not null && definition[GroupsKey]!.AsArray().Remove(group);
    }
}
