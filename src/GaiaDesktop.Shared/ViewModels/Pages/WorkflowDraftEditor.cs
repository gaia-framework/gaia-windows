using System.Text.Json;
using System.Text.Json.Nodes;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed record WorkflowConnection(string Id, string From, string Outcome, string To)
{
    public string Label => $"{From} · {Outcome} → {To}";
}

public static class WorkflowDraftEditor
{
    private const string ConditionKind = "condition";
    private const string DecisionKind = "decision";
    private const string OutputKey = "output";

    public static IReadOnlyList<string> KnownKinds { get; } =
        ["agent", "tool", "device", "notification", ConditionKind, DecisionKind, "timer", "transform", "subworkflow", "parallel", "forEach", OutputKey];

    private static readonly JsonSerializerOptions DisplayOptions = new() { WriteIndented = true };

    public static JsonObject Parse(string json) =>
        JsonNode.Parse(json) as JsonObject ?? throw new FormatException("Enter a JSON workflow object.");

    public static string Show(JsonNode? value) => value?.ToJsonString(DisplayOptions) ?? "null";

    public static string? ExpressionFieldType(string? kind, string field) => (kind, field) switch
    {
        ("agent", "prompt") or ("notification", "title" or "body") => "string",
        (ConditionKind, "when") => "boolean",
        ("forEach", "items") => "array",
        ("subworkflow", "input") or (OutputKey or "transform", "value") => "json",
        _ => null
    };

    public static JsonObject LiteralExpression(string type, string text, bool flag)
    {
        JsonNode? value = type switch
        {
            "boolean" => JsonValue.Create(flag),
            "string" => JsonValue.Create(text),
            _ => JsonNode.Parse(text)
        };
        return new JsonObject { ["literal"] = value };
    }

    public static JsonObject NewGraph() => Parse("""
        {"schemaVersion":1,"entry":"result","nodes":[{"id":"result","kind":"output","value":{"from":"input"}}],"edges":[]}
        """);

    public static JsonObject NewStep(string kind)
    {
        var node = kind switch
        {
            "agent" => Parse("""{"prompt":{"literal":"Summarize the supplied information."},"tools":[]}"""),
            "notification" => Parse("""{"title":{"literal":"Workflow update"},"body":{"literal":"Your workflow has reached this step."}}"""),
            "tool" => Parse("""{"function":{"kind":"registered","name":""},"arguments":{},"requireApproval":true}"""),
            "device" => Parse("""{"deviceId":"","action":"","arguments":{}}"""),
            ConditionKind => Parse("""{"when":{"literal":true}}"""),
            DecisionKind => Parse("""{"prompt":"Continue this workflow?"}"""),
            "timer" => Parse("""{"delayMs":60000}"""),
            "subworkflow" => Parse("""{"workflowId":"","version":1,"input":{"from":"input"}}"""),
            "parallel" => Parse("""{"branches":[{"id":"first","workflowId":"","version":1,"input":{"from":"input"}}],"join":"all","maxConcurrency":1}"""),
            "forEach" => Parse("""{"items":{"from":"input"},"workflowId":"","version":1,"maxConcurrency":1}"""),
            "transform" => Parse("""{"value":{"from":"input"}}"""),
            OutputKey => Parse("""{"value":{"from":"input"}}"""),
            _ => throw new ArgumentException("Select a supported step type."),
        };
        node["kind"] = kind;
        node["id"] = kind + "-" + Guid.NewGuid().ToString("N")[..8];
        return node;
    }

    public static void InsertBefore(JsonObject draft, JsonObject step, string target)
    {
        var nodes = draft["nodes"]?.AsArray() ?? throw new FormatException("Missing workflow nodes.");
        var edges = draft["edges"]?.AsArray() ?? throw new FormatException("Missing workflow edges.");
        var id = step["id"]?.GetValue<string>() ?? throw new FormatException("Enter a step ID.");
        if (!nodes.Any(node => node?["id"]?.ToString() == target)) throw new FormatException("Select the step to insert before.");
        if (nodes.Any(node => node?["id"]?.ToString() == id)) throw new FormatException("Step IDs must be unique.");
        foreach (var edge in edges.OfType<JsonObject>().Where(edge => edge["to"]?.ToString() == target))
        {
            edge["to"] = id;
        }
        if (draft["entry"]?.ToString() == target) draft["entry"] = id;
        nodes.Add(step.DeepClone());
        foreach (var outcome in Outcomes(step))
        {
            edges.Add(new JsonObject { ["id"] = Guid.NewGuid().ToString("N"), ["from"] = id, ["outcome"] = outcome, ["to"] = target });
        }
    }

    public static string[] Outcomes(JsonObject step) => step["kind"]?.ToString() switch
    {
        ConditionKind => ["true", "false"],
        DecisionKind when step["timeoutMs"] is not null => ["approve", "reject", "timeout"],
        DecisionKind => ["approve", "reject"],
        OutputKey => [],
        _ => ["success"],
    };
}
