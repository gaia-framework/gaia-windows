using Gaia.Sdk.Identity;
using GaiaDesktop.Shared.ViewModels.Settings;

namespace GaiaDesktop.Tests;

public sealed class IdentityEvidenceRowsTests
{
    [Theory]
    [InlineData("propose_self_memory", "Propose an identity memory")]
    [InlineData("search_self_memories", "Search identity memories")]
    [InlineData("calendar.lookup_event", "Calendar lookup event")]
    public void ReceiptKeepsRawNameAndDisplaysReadableActionAndOutcome(string tool, string expected)
    {
        var row = new IdentityReceiptRow(new(tool, "requires_approval"), 2);
        Assert.Equal(expected, row.Action);
        Assert.Equal("Call 2 · Requires approval", row.Outcome);
        Assert.Equal(tool, row.ToolName);
    }

    [Fact]
    public void RevisionDescribesOnlyChangesThatActuallyOccurred()
    {
        var original = new IdentityJournalEntry("entry", "lesson", "Original wording", null, "chat", "source",
            "Source excerpt", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, 1, false, false, "identity");
        var row = new IdentityJournalRow(original with { Content = "New wording", Revision = 2, Pinned = true, Author = "owner" }, "Personal");
        var revision = new IdentityRevisionRow(row, true, original);
        Assert.Equal("Revision 2 · Current version", revision.Title);
        Assert.Equal("Wording changed · Pinned", revision.ChangeSummary);
        Assert.Equal("Edited by you · Pinned", revision.Attribution);
        Assert.Equal("First recorded version", new IdentityRevisionRow(new(original, "Personal"), false, null).ChangeSummary);
        Assert.Equal("Earlier changes unavailable", new IdentityRevisionRow(row, false, null).ChangeSummary);
    }
}
