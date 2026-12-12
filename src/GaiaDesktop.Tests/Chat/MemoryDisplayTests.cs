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

    [Fact]
    public void ForgetWarningExplainsTheWholeRevisionChainAndRelatedEvidence()
    {
        Assert.Contains("current version and earlier versions", MemoryDisplay.ForgetWarning);
        Assert.Contains("same evidence may also be removed", MemoryDisplay.ForgetWarning);
        Assert.Contains("conversation stays", MemoryDisplay.ForgetWarning);
    }

    [Fact]
    public void CorrectingAVerifiedProcedureRequiresARealChangeAndNewVerification()
    {
        var procedure = new LearnedMemory("id", "procedural", "verified", "  Check the mount.  ", "No drift",
            "chat", "message", null, 1_800_000_000_000, false, "owner_statement", null, []);

        Assert.False(MemoryDisplay.CanCorrect(procedure, "Check the mount.\n"));
        Assert.False(MemoryDisplay.CanCorrect(procedure, "   "));
        Assert.False(MemoryDisplay.CanCorrect(procedure, new string('a', 1201)));
        Assert.True(MemoryDisplay.CanCorrect(procedure, new string('a', 1200)));
        Assert.False(MemoryDisplay.CanCorrect(procedure with { SupersededAt = 1 }, "Check the bolts."));
        Assert.True(MemoryDisplay.CorrectionRequiresVerification(procedure));
        Assert.False(MemoryDisplay.CorrectionRequiresVerification(procedure with { State = "reported" }));
    }
}
