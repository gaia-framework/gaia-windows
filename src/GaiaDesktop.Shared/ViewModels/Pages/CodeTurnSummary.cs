using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Code;

namespace GaiaDesktop.Shared.ViewModels.Pages;

/// <summary>Only the public summaries sent by the Code API may appear in the preview.</summary>
public sealed partial class CodeTurnSummary(CodeTurn turn) : ObservableObject
{
    private readonly string[] summaries = PublicSummaries(turn).ToArray();

    public CodeTurn Turn { get; } = turn;

    public string ModelDescription => CodeEffortOption.Describe(Turn.Model, Turn.ReasoningEffort);

    public bool HasSummaries => summaries.Length > 0;

    public string DisclosureLabel =>
        (Expanded ? "Hide reasoning" : "Show reasoning") + (summaries.Length > 1 ? $" ({summaries.Length})" : "");

    public string DisclosureChevron => Expanded ? "\uE70D" : "\uE76C";

    public string DisclosureStatus => Expanded ? "Expanded" : "Collapsed";

    public string[]? VisibleSummaries => Expanded ? summaries : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisclosureLabel))]
    [NotifyPropertyChangedFor(nameof(DisclosureChevron))]
    [NotifyPropertyChangedFor(nameof(DisclosureStatus))]
    [NotifyPropertyChangedFor(nameof(VisibleSummaries))]
    public partial bool Expanded { get; private set; }

    public bool Matches(CodeTurn other) =>
        ReferenceEquals(Turn, other) || Turn.Activity?.Id == other.Activity?.Id &&
        Turn.Prompt == other.Prompt && Turn.Summary == other.Summary && Turn.Model == other.Model &&
        Turn.ReasoningEffort == other.ReasoningEffort && summaries.SequenceEqual(PublicSummaries(other));

    [RelayCommand]
    private void Toggle()
    {
        if (HasSummaries) Expanded = !Expanded;
    }

    private static IEnumerable<string> PublicSummaries(CodeTurn turn)
    {
        if (turn.Activity is not { Id.Length: > 0, Status: "running" or "completed" or "failed" or "stopped" } activity)
            return [];

        return (activity.Entries ?? [])
            .Where(entry => entry is { Kind: "reasoning" } && !string.IsNullOrWhiteSpace(entry.Text))
            .Select(entry => entry.Text);
    }
}
