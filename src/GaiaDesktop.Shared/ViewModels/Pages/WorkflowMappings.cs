using Gaia.Sdk.Workflows;
using System.Text.Json.Nodes;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed record WorkflowValueSource(string NodeId, JsonObject? Schema);

public static class WorkflowMappings
{
    public static IReadOnlyList<WorkflowValueSource> PriorOutputs(JsonObject graph, string anchor, IReadOnlyList<WorkflowFunction> functions)
    {
        var nodes = (graph["nodes"] as JsonArray ?? []).OfType<JsonObject>().Where(n => n["id"] is not null)
            .DistinctBy(n => n["id"]!.ToString()).ToDictionary(n => n["id"]!.ToString());
        if (!nodes.ContainsKey(anchor)) return [];
        var ancestors = nodes.Keys.ToDictionary(id => id, _ => new HashSet<string>());
        var incoming = (graph["edges"] as JsonArray ?? []).OfType<JsonObject>().ToLookup(e => e["to"]?.ToString(), e => e["from"]?.ToString());
        var positions = WorkflowDiagramLayout.Arrange(graph);
        foreach (var id in nodes.Keys.OrderBy(id => positions[id].X))
        {
            var previous = incoming[id].OfType<string>().Where(nodes.ContainsKey).Distinct().ToList();
            if (previous.Count == 0) continue;
            var guaranteed = previous.Select(p => ancestors[p].Append(p).ToHashSet()).ToList();
            ancestors[id].UnionWith(guaranteed[0]);
            foreach (var candidate in guaranteed.Skip(1)) ancestors[id].IntersectWith(candidate);
        }
        return ancestors[anchor].Order().Select(id =>
        {
            var node = nodes[id];
            var registered = node["function"]?["name"]?.ToString();
            return new WorkflowValueSource(id, node["resultSchema"] as JsonObject ?? functions.FirstOrDefault(f => f.Name == registered)?.OutputSchema);
        }).ToList();
    }

    public static IReadOnlyList<string> FieldPaths(JsonObject? schema)
    {
        var paths = new List<string>();
        AddProperties(schema, "", 0, paths);
        return paths;
    }

    private static void AddProperties(JsonObject? schema, string parent, int depth, List<string> paths)
    {
        if (depth >= 8 || schema?["properties"] is not JsonObject fields) return;
        foreach (var (name, field) in fields.OrderBy(field => field.Key))
        {
            var path = parent.Length > 0 ? parent + "." + name : name;
            paths.Add(path);
            AddProperties(field as JsonObject, path, depth + 1, paths);
        }
    }
}
