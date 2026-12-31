using System.Text.Json.Nodes;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed record WorkflowGraphNode(string Id, string Name, string Kind, double X, double Y, string[] Outcomes);

public sealed record WorkflowGraphProjection(IReadOnlyList<WorkflowGraphNode> Nodes, IReadOnlyList<WorkflowConnection> Edges)
{
    public static WorkflowGraphProjection Read(JsonObject graph)
    {
        var nodes = new List<WorkflowGraphNode>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var layout = graph["layout"] as JsonObject;
        var arranged = WorkflowDiagramLayout.Arrange(graph);
        foreach (var node in (graph["nodes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var id = node["id"]?.ToString();
            if (string.IsNullOrEmpty(id) || !ids.Add(id)) continue;

            var position = layout?[id] as JsonObject;
            var kind = node["kind"]?.ToString();
            if (string.IsNullOrWhiteSpace(kind)) kind = "Unknown";
            var fallback = arranged[id];
            nodes.Add(new(id, NodeTitle(node, kind), kind,
                Coordinate(position?["x"], fallback.X),
                Coordinate(position?["y"], fallback.Y),
                WorkflowDraftEditor.Outcomes(node)));
        }

        var edges = new List<WorkflowConnection>();
        foreach (var edge in (graph["edges"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var from = edge["from"]?.ToString();
            var to = edge["to"]?.ToString();
            if (from is null || to is null || !ids.Contains(from) || !ids.Contains(to)) continue;
            edges.Add(new(edge["id"]?.ToString() ?? "", from, edge["outcome"]?.ToString() ?? "", to));
        }

        return new(nodes, edges);
    }

    private static string NodeTitle(JsonObject node, string kind)
    {
        var title = node["label"]?.ToString();
        if (string.IsNullOrWhiteSpace(title)) title = kind switch
        {
            "tool" => (node["function"] as JsonObject)?["name"]?.ToString(),
            "decision" => node["prompt"]?.ToString(),
            "device" => node["action"]?.ToString(),
            "notification" => (node["title"] as JsonObject)?["literal"]?.ToString(),
            "output" => "Return output",
            "condition" => "Check condition",
            _ => null
        };

        return string.IsNullOrWhiteSpace(title) ? char.ToUpperInvariant(kind[0]) + kind[1..] : title;
    }

    private static double Coordinate(JsonNode? value, double fallback) =>
        value is JsonValue scalar && scalar.TryGetValue<double>(out var point) && double.IsFinite(point) ? point : fallback;

    public static bool Move(JsonObject graph, string id, double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) return false;
        var node = Read(graph).Nodes.FirstOrDefault(candidate => candidate.Id == id);
        if (node is null) return false;

        if (WorkflowDiagramLayout.SameCoordinate(node.X, x) && WorkflowDiagramLayout.SameCoordinate(node.Y, y)) return false;
        if (graph["layout"] is not JsonObject layout)
        {
            layout = new JsonObject();
            graph["layout"] = layout;
        }

        if (layout[id] is not JsonObject) layout[id] = new JsonObject();
        layout[id]!["x"] = x;
        layout[id]!["y"] = y;
        return true;
    }

    public static void Route(JsonObject graph, string from, string outcome, string to)
    {
        var nodes = Read(graph).Nodes;
        var source = nodes.SingleOrDefault(node => node.Id == from);
        if (source is null || !source.Outcomes.Contains(outcome) || !nodes.Any(node => node.Id == to) || from == to)
            throw new FormatException("Choose an available outcome and a different destination step.");
        var edges = graph["edges"]?.AsArray() ?? throw new FormatException("The draft is missing its edges.");
        var prior = edges.OfType<JsonObject>().SingleOrDefault(edge => edge["from"]?.ToString() == from && edge["outcome"]?.ToString() == outcome);

        if (prior is null)
            edges.Add(new JsonObject { ["id"] = Guid.NewGuid().ToString("N"), ["from"] = from, ["outcome"] = outcome, ["to"] = to });
        else
            prior["to"] = to;
    }
}
