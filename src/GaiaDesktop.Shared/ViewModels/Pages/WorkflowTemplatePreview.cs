using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed record WorkflowTemplateField(string Id, string Label, string Type)
{
    public string? TeamRevisionSlot { get; init; }

    public string Hint => Type switch
    {
        "number" => "Published version, starting at 1",
        "json" => "JSON value, such as \"Ready\" or true",
        _ => "Text value",
    };

    public JsonNode? Read(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new FormatException("Enter a value for this field.");

        if (Type == "string") return JsonValue.Create(text);

        if (Type == "number")
        {
            if (!long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                || value is < 1 or > 9_007_199_254_740_991)
                throw new FormatException("Enter a positive whole version number.");

            return JsonValue.Create(value);
        }

        try
        {
            return WorkflowTemplatePreview.ReadJson(text);
        }
        catch (JsonException ex)
        {
            throw new FormatException("Enter valid JSON. Put text in double quotes.", ex);
        }
    }
}

public sealed record WorkflowTemplatePreview(
    JsonObject Template, string Name, int StepCount, int ConnectionCount, IReadOnlyList<WorkflowTemplateField> Fields)
{
    public bool RequiresTeams => Fields.Any(item => item.TeamRevisionSlot != null);

    public const int FileLimit = 2 * 1024 * 1024;

    public static WorkflowTemplatePreview Parse(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > FileLimit)
            throw new FormatException("Choose a template of 2 MiB or less.");

        try
        {
            if (ReadJson(text) is not JsonObject template || template.Count != 5
                || Text(template["format"]) != "gaia.workflow.template" || !IsVersionOne(template["formatVersion"])
                || Text(template["name"]) is not { Length: <= 160 } name)
                throw new FormatException("Choose a GAIA workflow template in JSON format (version 1).");

            if (template["definition"] is not JsonObject graph || !IsVersionOne(graph["schemaVersion"])
                || graph["nodes"] is not JsonArray { Count: <= 256 } nodes
                || graph["edges"] is not JsonArray { Count: <= 1024 } edges
                || nodes.Any(node => node is not JsonObject item || Text(item["id"]) is null || Text(item["kind"]) is null))
                throw new FormatException("The template is missing a valid workflow definition.");

            if (template["slots"] is not JsonArray { Count: <= 512 } slots)
                throw new FormatException("The template must declare up to 512 replacement values.");

            return new(template, name, nodes.Count, edges.Count, PairTeamFields(slots, nodes));
        }
        catch (JsonException ex)
        {
            throw new FormatException("Check the template JSON for syntax errors or duplicate keys.", ex);
        }
    }

    internal static JsonNode? ReadJson(string text) =>
        JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false });

    private static bool IsVersionOne(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<int>(out var version) && version == 1;

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text)
            ? text : null;

    private static WorkflowTemplateField[] PairTeamFields(JsonArray slots, JsonArray nodes)
    {
        var fields = slots.Select(ReadField).ToArray();
        var paired = new Dictionary<(int Step, string Key), int>();
        for (var i = 0; i < slots.Count; i++)
        {
            var path = slots[i]!["path"]!.AsArray();
            if (path.Count != 3 || Text(path[2]) is not ("teamId" or "teamRevision")) continue;
            var key = Text(path[2])!;
            if (!int.TryParse(Text(path[1]), NumberStyles.None, CultureInfo.InvariantCulture, out var step)
                || step >= nodes.Count || Text(nodes[step]!["kind"]) != "agent"
                || fields[i].Type != (key == "teamId" ? "string" : "number")
                || !paired.TryAdd((step, key), i))
                throw new FormatException("Check the team fields for this agent step.");
        }

        var hidden = new HashSet<int>();
        foreach (var step in paired.Keys.Select(item => item.Step).Distinct())
        {
            if (!paired.TryGetValue((step, "teamId"), out var id) || !paired.TryGetValue((step, "teamRevision"), out var revision))
                throw new FormatException("A team step needs both a team and a revision.");
            fields[id] = fields[id] with { TeamRevisionSlot = fields[revision].Id, Label = $"Team for {nodes[step]!["id"]}" };
            hidden.Add(revision);
        }

        return fields.Where((_, index) => !hidden.Contains(index)).ToArray();
    }

    private static WorkflowTemplateField ReadField(JsonNode? node, int index)
    {
        var id = $"slot-{index + 1}";
        if (node is not JsonObject { Count: 4 } slot || Text(slot["id"]) != id
            || Text(slot["label"]) is not { Length: <= 4096 } label
            || Text(slot["type"]) is not { } type || type is not ("string" or "number" or "json")
            || slot["path"] is not JsonArray { Count: >= 3 and <= 96 } path || Text(path[0]) != "nodes"
            || path.Any(part => part is not JsonValue value || !value.TryGetValue<string>(out var key) || key.Length > 256))
            throw new FormatException($"Check the template replacement at position {index + 1}.");

        return new(id, label, type);
    }
}
