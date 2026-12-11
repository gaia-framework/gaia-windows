using Gaia.Sdk.Identity;

namespace GaiaDesktop.Shared.ViewModels.Settings;

public sealed record IdentityRelatedRow(IdentityJournalRow Row, string Relation)
{
    public string Relationship => Relation switch
    {
        "derived_from" => "Based on this entry",
        "contradicts" => "Conflicts with this entry",
        "supersedes" => "Replaces this earlier entry",
        "same_experience" => "From the same experience",
        "supports" => "Supporting evidence",
        _ => "Related entry",
    };

    public string AccessibleName => $"{Relationship}. {Row.Heading}. {Row.Content}";
}

public sealed record IdentityReceiptRow(IdentityActionReceipt Receipt, int Number)
{
    public string ToolName => Receipt.FunctionName;

    public string Action => ToolName switch
    {
        "propose_self_memory" => "Propose an identity memory",
        "search_self_memories" => "Search identity memories",
        "get_self_memory" => "Read an identity memory",
        "create_memory" => "Save a user memory",
        _ => Label(ToolName, "Tool call"),
    };

    public string Outcome => $"Call {Number} · {Label(Receipt.Status, "Unknown")}";

    private static string Label(string value, string fallback)
    {
        var words = string.Join(' ', value.Split(['_', '-', '.', ' '], StringSplitOptions.RemoveEmptyEntries));
        return words.Length == 0 ? fallback : char.ToUpperInvariant(words[0]) + words[1..];
    }
}

public sealed record IdentityRevisionRow(IdentityJournalRow Row, bool Current, IdentityJournalEntry? Previous)
{
    public string Title => $"Revision {Row.Entry.Revision} · {(Current ? "Current version" : "Earlier version")}";
    public string ChangeSummary
    {
        get
        {
            if (Previous is null) return Row.Entry.Revision == 1 ? "First recorded version" : "Earlier changes unavailable";
            var changes = new List<string>();
            if (Previous.Content != Row.Content) changes.Add("Wording changed");
            if (Previous.Pinned != Row.Entry.Pinned) changes.Add(Row.Entry.Pinned ? "Pinned" : "Unpinned");
            if (Previous.Retired != Row.Entry.Retired) changes.Add(Row.Entry.Retired ? "Retired" : "Restored");
            if (changes.Count == 0 && Previous.Author != Row.Entry.Author) changes.Add("Attribution changed");
            return changes.Count == 0 ? "No visible wording or status change" : string.Join(" · ", changes);
        }
    }

    public string Attribution => string.Join(" · ", new[]
    {
        Row.Attribution, Row.Entry.Pinned ? "Pinned" : null, Row.Entry.Retired ? "Retired" : null,
    }.Where(label => label is not null));
}
