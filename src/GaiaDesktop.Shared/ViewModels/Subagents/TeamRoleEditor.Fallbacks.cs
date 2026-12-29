using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Models.Model;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed record TeamFallback(string? Id, string Label)
{
    public static TeamFallback None { get; } = new(null, "None");
}

public sealed partial class TeamRoleEditor
{
    private HashSet<string>? availableModelIds;

    public bool SupportsFallbacks { get; }

    public ObservableCollection<TeamFallback> FallbackChoices { get; } = [TeamFallback.None];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FallbackNotice), nameof(FallbackTitle))]
    public partial TeamFallback? FirstFallback { get; set; } = TeamFallback.None;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FallbackNotice), nameof(FallbackTitle))]
    public partial TeamFallback? SecondFallback { get; set; } = TeamFallback.None;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FallbackNotice), nameof(FallbackTitle))]
    public partial TeamFallback? ThirdFallback { get; set; } = TeamFallback.None;

    private string?[] Slots => [FirstFallback?.Id, SecondFallback?.Id, ThirdFallback?.Id];

    public string FallbackTitle
    {
        get
        {
            var count = Slots.Count(id => id != null);
            return count > 0 ? $"Fallback models ({count})" : "Fallback models";
        }
    }

    public string FallbackNotice
    {
        get
        {
            var slots = Slots;
            var choices = slots.OfType<string>().ToArray();
            if (!slots.Take(choices.Length).SequenceEqual(choices)) return "Fill each choice in order, starting with the first.";
            if (choices.Distinct(StringComparer.Ordinal).Count() != choices.Length) return "Choose a different model for each fallback.";
            if (availableModelIds is { Count: 0 }) return "No tool-enabled models available. Existing choices are preserved.";
            if (availableModelIds != null && choices.Any(id => !availableModelIds.Contains(id)))
                return "A saved model is unavailable. Choose a replacement or remove it before saving.";
            return "";
        }
    }

    public void LoadModels(IEnumerable<ModelInfo> catalog)
    {
        if (!SupportsFallbacks) return;

        var eligible = catalog.Where(model => model.SupportsTools == true && ValidModel(model.Id))
            .Select(model => model.Id).ToHashSet(StringComparer.Ordinal);
        availableModelIds = eligible;
        var current = FallbackChoices.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in eligible.Order(StringComparer.OrdinalIgnoreCase).Where(id => !current.Contains(id)))
            FallbackChoices.Add(new(id, id));

        OnPropertyChanged(nameof(FallbackNotice));
    }

    private static bool ValidModel(string? id) =>
        id is { Length: > 0 and <= 255 } && !id.Any(char.IsWhiteSpace);

    private string[]? ReadFallbacks(string name)
    {
        if (!SupportsFallbacks) return null;
        var slots = Slots;
        var selected = slots.OfType<string>().ToArray();
        if (selected.Length == 0) return null;
        if (!slots.Take(selected.Length).SequenceEqual(selected))
            throw new FormatException($"Choose fallback models for {name} in order, starting with the first choice.");
        if (!selected.All(ValidModel) || selected.Distinct(StringComparer.Ordinal).Count() != selected.Length)
            throw new FormatException($"Choose distinct valid fallback models for {name}.");
        if (availableModelIds is { Count: > 0 } && selected.Any(id => !availableModelIds.Contains(id)))
            throw new FormatException($"Choose available models with tool support for {name}.");
        return selected;
    }
}
