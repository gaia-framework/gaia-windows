using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Dto.Subagents;
using Gaia.Sdk.Contracts.Models.Assistants;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed record TeamAssistantOption(string? Id, string Label)
{
    public static TeamAssistantOption Default { get; } = new(null, "Use the parent model");

    public static IReadOnlyList<TeamAssistantOption> From(IEnumerable<Assistant> saved) =>
        [Default, .. saved.Where(item => item.Id.Length > 0)
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(item => new TeamAssistantOption(item.Id, string.IsNullOrWhiteSpace(item.Model)
                ? item.Name : $"{item.Name} · {item.Model}"))];

    public static IReadOnlyList<TeamAssistantOption> WithSelection(IReadOnlyList<TeamAssistantOption> options, string? id) =>
        id != null && options.All(option => option.Id != id)
            ? [.. options, new(id, "Saved assistant unavailable")]
            : options;
}

public sealed partial class TeamRoleEditor : ObservableObject
{
    [ObservableProperty]
    public partial string Key { get; set; } = "";

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial TeamAssistantOption Assistant { get; set; } = TeamAssistantOption.Default;

    public IReadOnlyList<TeamAssistantOption> Assistants { get; }

    private readonly TeamRole? original;

    public TeamRoleEditor(IReadOnlyList<TeamAssistantOption> options, TeamRole? source = null, bool supportsFallbacks = false)
    {
        original = source;
        SupportsFallbacks = supportsFallbacks;
        if (supportsFallbacks)
        {
            foreach (var model in source?.FallbackModels ?? [])
                FallbackChoices.Add(new(model, model));
            if (FallbackChoices.Count > 1) FirstFallback = FallbackChoices[1];
            if (FallbackChoices.Count > 2) SecondFallback = FallbackChoices[2];
            if (FallbackChoices.Count > 3) ThirdFallback = FallbackChoices[3];
        }
        Key = source?.Key ?? "";
        Name = source?.Name ?? "";
        Assistants = TeamAssistantOption.WithSelection(options, source?.AssistantId);
        Assistant = Assistants.First(option => option.Id == source?.AssistantId);
    }

    internal static bool ValidKey(string value) => value.Length is > 0 and <= 48 && char.IsAsciiLetter(value[0])
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    internal TeamRole Build(int index)
    {
        var name = Name.Trim();
        var key = Key.Trim();
        if (name.Length == 0) throw new FormatException($"Enter a name for role {index + 1}.");

        if (key.Length == 0)
        {
            key = string.Concat(name.Where(char.IsAsciiLetterOrDigit).Take(48)).ToLowerInvariant();
            if (!ValidKey(key)) key = $"role{index + 1}";
        }
        if (!ValidKey(key))
            throw new FormatException("Start each role key with a letter. Use letters, numbers, underscores or hyphens.");

        return new(key, name, Assistant.Id) { Extensions = original?.Extensions, FallbackModels = ReadFallbacks(name) };
    }
}
