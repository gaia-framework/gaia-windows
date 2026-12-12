using System.Text.Json;
using Gaia.Sdk.Contracts.Models.Memories;
using GaiaDesktop.Shared.ViewModels.Settings;

namespace GaiaDesktop.Tests;

public sealed class MemoryDisplayTests
{
    private static readonly Dictionary<string, string> ProjectNames = new() { ["p"] = "Rehearsal" };

    [Theory]
    [InlineData("semantic", "Fact")]
    [InlineData("procedural", "Procedure")]
    [InlineData("episodic", "Experience")]
    [InlineData("prospective", "Commitment")]
    [InlineData("user_model", "Preference")]
    public void LearnedSummaryShowsStatusScopeAndVersion(string kind, string label)
    {
        var memory = new LearnedMemory("id", kind, "verified", "Content", "", "chat", "message",
            "p", 1_800_000_000_000, true, "owner_statement", null, []);
        var summary = MemoryDisplay.Learned(memory, ProjectNames);

        Assert.StartsWith($"{label} · Verified · Pinned · Rehearsal", summary);
        Assert.Contains("Earlier version", MemoryDisplay.Learned(memory with { SupersededAt = 1_800_000_000_001 }, ProjectNames));
    }

    [Fact]
    public void AnObservedChoiceIsNotAStatedPreference()
    {
        var memory = new LearnedMemory("id", "user_model", "observed", "Used a blue folder", "", "chat", "message",
            null, 1_800_000_000_000, false, "owner_statement", null, []);

        Assert.StartsWith("Choice · Observed · Personal", MemoryDisplay.Learned(memory, ProjectNames));
        Assert.StartsWith("Preference · Stated · Personal", MemoryDisplay.Learned(memory with { State = "stated" }, ProjectNames));
    }

    [Fact]
    public void SavedRowsUseTheServerProjectAndNeverAssumeAnUnknownProjectIsPersonal()
    {
        var saved = JsonSerializer.Deserialize<MemoryItem>("""{"projectId":"p"}""", JsonSerializerOptions.Web)!;

        Assert.Equal("Rehearsal", MemoryDisplay.Saved(saved, ProjectNames));
        Assert.Equal("Project", MemoryDisplay.Saved(saved, new Dictionary<string, string>()));
        Assert.Equal("Personal", MemoryDisplay.Saved(new MemoryItem(), ProjectNames));
    }

    [Fact]
    public void ClearWarningDistinguishesFilteredResultsFromAllSavedMemories()
    {
        var warning = MemoryDisplay.ClearWarning(filtered: true);
        Assert.Contains("all saved and learned memories", warning);
        Assert.Contains("Personal and every project", warning);
        Assert.Contains("hidden entries", warning);
        Assert.Contains("conversations stay", warning);
        Assert.Contains("outside your search", warning);
        Assert.DoesNotContain("outside your search", MemoryDisplay.ClearWarning(filtered: false));
    }
}
