using System.Globalization;

namespace GaiaDesktop.Shared.Models.Chat.Interactive;

public static class AnswerChoices
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    public static string SliderText(double value)
    {
        if (value == 0) return "0";
        var text = value.ToString("R", Culture);
        if (!text.Contains('E')) return text;
        if (Math.Abs(value) is < 1e-6 or >= 1e21)
            return text.Replace("E-0", "e-", StringComparison.Ordinal).Replace('E', 'e');
        return value.ToString("0.############################", Culture);
    }

    public static string? Decode(AnswerNode node, string? stored)
    {
        if (stored is not { Length: > 0 and <= 180 })
            return null;

        return node.Kind switch
        {
            "slider" => DecodeSlider(node, stored),
            "checkbox" => stored is "true" or "false" ? stored : null,
            "checklist" => stored.Length == node.Items.Length && stored.All(c => c is '1' or '0') ? stored : null,
            "select" or "options" => DecodeIndex(node, stored),
            _ => null
        };
    }

    private static string? DecodeSlider(AnswerNode node, string stored)
    {
        var range = node.Slider;
        if (!double.TryParse(stored, NumberStyles.Float, Culture, out var number) ||
            !double.IsFinite(number) || SliderText(number) != stored || number < range[1] || number > range[2])
            return null;

        var ticks = (number - range[1]) / range[3];
        return Math.Abs(ticks - Math.Round(ticks)) <= 1e-7 ? stored : null;
    }

    private static string? DecodeIndex(AnswerNode node, string stored)
    {
        if (!int.TryParse(stored, NumberStyles.None, Culture, out var index) ||
            index >= node.Items.Length || index.ToString(Culture) != stored)
            return null;

        return node.Items[index].Value;
    }

    public static Dictionary<string, string> Encode(IEnumerable<AnswerNode> nodes, IReadOnlyDictionary<string, string> inputs)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            if (!node.Choice || !inputs.TryGetValue(node.Id, out var value)) continue;
            var stored = node.Kind is "select" or "options"
                ? Array.FindIndex(node.Items, item => item.Value == value).ToString(Culture)
                : value;
            if (Decode(node, stored) == value) result[node.Id] = stored;
        }

        return result;
    }

    private static int UniqueIndex(AnswerNode node, string label)
    {
        int index = Array.FindIndex(node.Items, i => i.Label == label);
        return index >= 0 && Array.FindLastIndex(node.Items, i => i.Label == label) == index ? index : -1;
    }

    private static bool CompatibleSetting(AnswerNode from, AnswerNode to)
    {
        // A model can reword a slider's caption without changing its default, bounds or step.
        if (to.Kind == "slider" && from.Value == to.Value) return true;

        return from.Label == to.Label && from.Value.Split('|')[0] == to.Value.Split('|')[0];
    }

    public static string? Carry(AnswerNode from, AnswerNode to, string selected)
    {
        if (from.Id != to.Id || from.Kind != to.Kind || !to.Choice)
            return null;

        return to.Kind switch
        {
            "checklist" => CarryChecklist(from, to, selected),
            "options" or "select" => CarryOption(from, to, selected),
            _ => CompatibleSetting(from, to) ? Decode(to, selected) : null
        };
    }

    private static string? CarryChecklist(AnswerNode from, AnswerNode to, string selected)
    {
        if (Decode(from, selected) == null)
            return null;

        string bits = new(to.Items.Select(item => UniqueIndex(to, item.Label) >= 0 &&
            UniqueIndex(from, item.Label) is >= 0 and var index && selected[index] == '1' ? '1' : '0').ToArray());
        return bits.Contains('1') ? bits : null;
    }

    private static string? CarryOption(AnswerNode from, AnswerNode to, string selected)
    {
        var label = from.Items.FirstOrDefault(item => item.Value == selected)?.Label;
        if (label == null || UniqueIndex(from, label) < 0)
            return null;

        var index = UniqueIndex(to, label);
        return index >= 0 ? to.Items[index].Value : null;
    }
}
