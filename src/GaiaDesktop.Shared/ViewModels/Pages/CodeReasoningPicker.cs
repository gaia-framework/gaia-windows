using Gaia.Sdk.Code;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed record CodeEffortOption(string? Level)
{
    public string Label => Level switch
    {
        "none" => "Off",
        "xhigh" => "Extra high",
        { Length: > 0 } value => char.ToUpperInvariant(value[0]) + value[1..],
        _ => "Auto"
    };

    public static string Describe(string? model, string? level)
    {
        if (string.IsNullOrEmpty(level)) return model ?? "";

        var effort = level == "none" ? "Reasoning off" : $"{new CodeEffortOption(level).Label} reasoning";
        return string.IsNullOrWhiteSpace(model) ? effort : $"{model}  ·  {effort}";
    }
}

public sealed record CodeTurnSummary(CodeTurn Turn)
{
    public string ModelDescription => CodeEffortOption.Describe(Turn.Model, Turn.ReasoningEffort);
}

/// <summary>Unsent choices belong to one draft and one exact model, even during polling.</summary>
public sealed class CodeReasoningPicker
{
    private readonly Dictionary<string, CodeEffortOption> drafts = new(StringComparer.Ordinal);
    private (string? Id, string? Model, string? Level) source;
    private string? active;

    public CodeEffortOption[] Options { get; private set; } = [];

    public CodeEffortOption? Selection { get; private set; }

    internal static string? EffectiveModel(CodeCapabilities? access, CodeSession? session, string? model) =>
        model ?? session?.Model ?? access?.Model ?? (access?.ModelChoices is [var single] ? single : null);

    internal void Refresh(CodeCapabilities? access, CodeSession? session, string? model)
    {
        var next = (session?.Id, session?.Model, session?.ReasoningEffort);
        if (access == null || next != source)
        {
            source = next;
            drafts.Clear();
        }

        active = EffectiveModel(access, session, model);
        var levels = access?.EffortsFor(active) ?? [];
        if (active == null || levels.Length == 0)
        {
            if (active != null) drafts.Remove(active);
            Options = [];
            Selection = null;
            return;
        }

        if (!Options.Skip(1).Select(item => item.Level).SequenceEqual(levels))
            Options = [new(null), .. levels.Select(level => new CodeEffortOption(level))];

        var selected = drafts.TryGetValue(active, out var draft)
            ? draft.Level : source.Model == active ? source.Level : null;
        Selection = Options.FirstOrDefault(item => item.Level == selected) ?? Options[0];
        if (selected != Selection.Level) drafts.Remove(active);
    }

    public void Select(CodeEffortOption option)
    {
        if (active == null || !Options.Contains(option)) return;

        drafts[active] = option;
        Selection = option;
    }
}
