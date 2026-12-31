using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.Models.Chat.Interactive;

public sealed record AnswerItem(string Label, string Value, string Detail);

public sealed record AnswerNode(string Id, string Parent, string Kind, string Label, string Value, AnswerItem[] Items)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Container => Kind is "grid" or "column" or "row" or "card" or "tabs" or "accordion";
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Choice => Kind is "slider" or "checkbox" or "options" or "select" or "checklist";
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Input => Kind is "input" or "date" or "slider" or "checkbox" or "options" or "select";

    [System.Text.Json.Serialization.JsonIgnore]
    public double[] Slider => Value.Split('|').Select(part => double.TryParse(part, NumberStyles.Float,
        CultureInfo.InvariantCulture, out var result) ? result : double.NaN).ToArray();

    [System.Text.Json.Serialization.JsonIgnore]
    public string Initial => Kind switch
    {
        "slider" => Slider[0].ToString(CultureInfo.InvariantCulture),
        "select" or "options" => Items.FirstOrDefault(item => item.Value == Value)?.Value ?? Items[0].Value,
        _ => Value
    };
}

public sealed partial record AnswerDocument(int Version, string Title, AnswerNode[] Nodes, bool Revises, int Bytes)
{
    private const string LabelKey = "label";
    private const string ValueKey = "value";

    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public int ItemCount => Nodes.Sum(n => n.Items.Length);

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,39}\z")]
    private static partial Regex Name();

    [GeneratedRegex(@"^[0-9]+(?:\.[0-9]+)?\z")]
    private static partial Regex Bar();

    private static bool ValidId(string id) => Name().IsMatch(id) && id is not ("root" or "prototype" or
        "constructor" or "toString" or "toLocaleString" or "valueOf" or "hasOwnProperty" or
        "isPrototypeOf" or "propertyIsEnumerable");

    // Check shape and counts before allocating a tree or serializing the validated document.
    private static bool Fields(JsonElement data, params ReadOnlySpan<string> names)
    {
        if (data.ValueKind != JsonValueKind.Object) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in data.EnumerateObject().Select(field => field.Name))
        {
            if (!names.Contains(name) || !seen.Add(name)) return false;
        }

        return seen.Count == names.Length;
    }

    private static string Field(JsonElement data, string name, int max, bool trim = false, bool required = false)
    {
        var element = data.GetProperty(name);
        if (element.ValueKind != JsonValueKind.String) throw new FormatException();
        var text = element.GetString()!;
        if (text.Length > 700) throw new FormatException();
        if (trim) text = text.Trim();
        return text.Length <= max && (!required || text.Length > 0) ? text : throw new FormatException();
    }

    private static bool Clear(JsonElement result, string field) =>
        !result.TryGetProperty(field, out var flags) || flags.ValueKind == JsonValueKind.Array && flags.GetArrayLength() == 0;

    public static bool Completed(MessageContentItem item) => item is
        { Type: "tool_invocation", FunctionName: "present_ui", ToolId: "interactiveAnswers", Status: "completed" };

    public static AnswerDocument? Parse(MessageContentItem item)
    {
        if (!Completed(item) || item.PendingApproval != null ||
            item.DisplayResult is not { ValueKind: JsonValueKind.Object } result ||
            !Clear(result, "redactions") || !Clear(result, "collapsed") ||
            !result.TryGetProperty(ValueKey, out var value) || value.ValueKind != JsonValueKind.Object ||
            !value.TryGetProperty("version", out var revision) || revision.ValueKind != JsonValueKind.Number ||
            !revision.TryGetInt32(out int version) || version is not (1 or 2)) return null;

        try
        {
            return ReadDocument(value, version);
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    private static AnswerDocument? ReadDocument(JsonElement value, int version)
    {
        bool legacy = version == 1;
        bool revises = value.TryGetProperty("revises", out var previous);
        string list = legacy ? "sections" : "nodes";
        if (revises
            ? legacy || previous.ValueKind != JsonValueKind.String || previous.GetString() != "previous" ||
                !Fields(value, "version", "title", "revises", list)
            : !Fields(value, "version", "title", list)) return null;

        var title = Field(value, "title", 90, true, true);
        var entries = value.GetProperty(list);
        if (entries.ValueKind != JsonValueKind.Array || entries.GetArrayLength() < 1 ||
            entries.GetArrayLength() > (legacy ? 4 : 48)) return null;

        var nodes = ReadNodes(entries, legacy);
        if (nodes == null) return null;

        int bytes = JsonSerializer.SerializeToUtf8Bytes(value, Wire).Length;
        var maxBytes = legacy ? 10240 : 24576;
        return bytes > maxBytes ? null : new(version, title, nodes, revises, bytes);
    }

    private static AnswerNode[]? ReadNodes(JsonElement entries, bool legacy)
    {
        var nodes = new List<AnswerNode>();
        var depth = new Dictionary<string, int>(StringComparer.Ordinal) { [""] = 0 };
        var ids = new HashSet<string>(StringComparer.Ordinal);
        int count = 0;
        foreach (var entry in entries.EnumerateArray())
        {
            var identity = ReadIdentity(entry, legacy, nodes.Count);
            if (identity == null) return null;
            var (id, parent) = identity.Value;
            if (!ids.Add(id) || !depth.TryGetValue(parent, out int level) || level >= 6) return null;

            var node = ReadNode(entry, legacy, id, parent, ref count);
            if (node == null) return null;
            if (node.Container) depth[id] = level + 1;
            nodes.Add(node);
        }

        return [.. nodes];
    }

    private static (string Id, string Parent)? ReadIdentity(JsonElement entry, bool legacy, int index)
    {
        if (legacy ? !Fields(entry, "heading", "kind", "items")
            : !Fields(entry, "id", "parent", "kind", LabelKey, ValueKey, "items")) return null;
        var id = legacy ? $"section{index}" : Field(entry, "id", 40);
        var parent = legacy ? "" : Field(entry, "parent", 40);
        return ValidId(id) ? (id, parent) : null;
    }

    private static AnswerNode? ReadNode(JsonElement entry, bool legacy, string id, string parent, ref int count)
    {
        var items = entry.GetProperty("items");
        if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > (legacy ? 8 : 16)) return null;
        count += items.GetArrayLength();
        if (count > (legacy ? 24 : 130)) return null;
        var node = new AnswerNode(id, parent, Field(entry, "kind", 16),
            legacy ? Field(entry, "heading", 90, true, true) : Field(entry, LabelKey, 140),
            legacy ? "" : Field(entry, ValueKey, 700),
            items.EnumerateArray().Select(i => ReadItem(i, legacy)).ToArray());
        bool valid = legacy ? ValidSection(node) : ValidNode(node);
        return valid ? node : null;
    }

    private static AnswerItem ReadItem(JsonElement i, bool legacy)
    {
        if (!Fields(i, LabelKey, ValueKey, "detail")) throw new FormatException();
        return new(Field(i, LabelKey, legacy ? 100 : 140, legacy, true),
            Field(i, ValueKey, legacy ? 48 : 180, legacy), Field(i, "detail", legacy ? 180 : 360, legacy));
    }

    private static bool ValidSection(AnswerNode node) => node.Items.Length >= 2 && node.Items.All(i => node.Kind switch
    {
        "checklist" => i.Value.Length == 0,
        "quiz" => i.Value.Length == 0 && i.Detail.Length > 0,
        "comparison" => i.Value.Length > 0 && i.Detail.Length > 0,
        "bars" => Bar().IsMatch(i.Value),
        _ => false
    });

    private static bool ValidNode(AnswerNode node) => node.Container || node.Kind switch
    {
        "slider" => node.Slider is [var value, var min, var max, var step] && node.Slider.All(double.IsFinite)
            && min < max && value >= min && value <= max && step > 0 && (max - min) / step is >= 0.9999999 and <= 1000000.0000001,
        "options" or "select" or "checklist" or "quiz" or "timeline" or "diagram" or "table" or "line" or
            "bars" or "pie" => node.Items.Length > 0,
        "button" => node.Value != "create_tasks" || node.Items.Length > 0,
        "input" or "date" or "checkbox" or "metric" or "progress" or "image" or "media" or "tasks" or
            "workflows" or "devices" or "approvals" or "heading" or "text" or "markdown" or "icon" or
            "badge" or "divider" => true,
        _ => false
    };

    public bool Independent()
    {
        var ids = Nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        return AnswerBindings.Reference().Matches(JsonSerializer.Serialize(Nodes, Wire))
            .All(m => ids.Contains(m.Groups[1].Value));
    }

    public AnswerDocument? Append(AnswerDocument next)
    {
        if (Version != 2 || next.Version != 2 || next.Revises || next.Title != Title ||
            Nodes.Length + next.Nodes.Length > 48 || ItemCount + next.ItemCount > 130 ||
            Nodes.Select(n => n.Id).Intersect(next.Nodes.Select(n => n.Id), StringComparer.Ordinal).Any() ||
            !Independent() || !next.Independent()) return null;
        int bytes = Bytes + next.Bytes - JsonSerializer.SerializeToUtf8Bytes(new { version = 2, title = next.Title, nodes = Array.Empty<object>() }, Wire).Length + 1;
        return bytes > 24576 ? null : this with { Bytes = bytes, Nodes = [.. Nodes, .. next.Nodes] };
    }
}
