using System.Globalization;
using Gaia.Sdk.Contracts.Models.Memories;

namespace GaiaDesktop.Shared.ViewModels.Settings;

public static class MemoryDisplay
{
    public const int LearnedCorrectionLimit = 1200;

    public const string ForgetWarning = "This removes the current version and earlier versions. "
        + "Other learned memories that rely on the same evidence may also be removed. "
        + "Your conversation stays in your history.";

    public static bool CanCorrect(LearnedMemory item, string text)
    {
        var trimmed = text.Trim();
        return item.IsCurrent && trimmed.Length is > 0 and <= LearnedCorrectionLimit
            && !string.Equals(trimmed, item.Quote.Trim(), StringComparison.Ordinal);
    }

    public static bool CorrectionRequiresVerification(LearnedMemory item) =>
        item.Kind == "procedural" && item.State == "verified";

    public static string Scope(string? projectId, IReadOnlyDictionary<string, string> names)
    {
        if (string.IsNullOrEmpty(projectId)) return "Personal";

        return names.TryGetValue(projectId, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name
            : "Project";
    }

    public static string Learned(LearnedMemory item, IReadOnlyDictionary<string, string> names)
    {
        var kind = item.Kind switch
        {
            "semantic" => "Fact",
            "episodic" => "Experience",
            "procedural" => "Procedure",
            "user_model" when item.State == "observed" => "Choice",
            "user_model" => "Preference",
            "prospective" => "Commitment",
            _ => Label(item.Kind)
        };
        var status = Label(item.State) + (item.IsCurrent ? string.Empty : " · Earlier version");
        var pin = item.Pinned ? " · Pinned" : string.Empty;
        return $"{kind} · {status}{pin} · {Scope(item.ProjectId, names)} · {LocalTime(item.ObservedAt)}";
    }

    public static string Saved(MemoryItem item, IReadOnlyDictionary<string, string> names)
    {
        var details = new List<string> { Scope(item.ProjectId, names) };
        if (item.UpdatedAt is { } updated && updated != item.CreatedAt)
            details.Add($"Updated {LocalTime(updated)}");

        if (item.CreatedAt is { } created)
            details.Add($"Created {LocalTime(created)}");

        return string.Join(" · ", details);
    }

    public static string Evidence(MemorySupport support) => support.ObservedAt is { } at
        ? $"{Label(support.Role)} · {LocalTime(at)}"
        : Label(support.Role);

    public static string ClearWarning(bool filtered)
    {
        var filter = filtered ? " This includes memories outside your search." : string.Empty;
        return "This permanently deletes all saved and learned memories in Personal and every project, including hidden entries."
            + filter + " Your conversations stay in your history. This cannot be undone.";
    }

    private static string Label(string text) => string.IsNullOrWhiteSpace(text)
        ? string.Empty
        : char.ToUpperInvariant(text[0]) + text[1..].Replace('_', ' ');

    private static string LocalTime(long milliseconds) => LocalTime(DateTimeOffset.FromUnixTimeMilliseconds(milliseconds));

    private static string LocalTime(DateTimeOffset timestamp) =>
        timestamp.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}
