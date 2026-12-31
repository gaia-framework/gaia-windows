using Gaia.Sdk.Code;

namespace Gaia.Sdk.Tests.Code;

public sealed class CodeDiffTests
{
    [Fact]
    public void RestartsNumberingAfterMalformedHunksAndPreservesMetadataOnlyFiles()
    {
        var review = new CodeReview("rev", """
            diff --git a/doc b/doc
            --- a/doc
            +++ b/doc
            @@ -3 +3 @@
            -old
            +new
            @@ invalid @@
            +unmapped
            @@ -9 +12 @@
             retained
            """, false, [], [new("doc", "M"), new("empty", "A")]);
        var files = CodeDiff.Parse(review);
        var unmapped = Assert.Single(files[0].Lines, line => line.Text == "+unmapped");

        Assert.Null(unmapped.Before);
        Assert.Null(unmapped.After);
        Assert.Equal("9", files[0].Lines[^1].Before);
        Assert.Equal("12", files[0].Lines[^1].After);
        Assert.Equal("empty", files[1].Path);
        Assert.Empty(files[1].Lines);
    }

    [Fact]
    public void UsesOnlyAvailableFileSideAndKeepsBothColumnsForMixedPatches()
    {
        var review = new CodeReview("rev", """
            diff --git a/new b/new
            new file mode 100644
            --- /dev/null
            +++ b/new
            @@ -0,0 +1,2 @@
            +new content
            +line two
            diff --git a/old b/old
            deleted file mode 100644
            --- a/old
            +++ /dev/null
            @@ -1 +0,0 @@
            -deleted
            diff --git a/changed b/changed
            @@ -1 +1 @@
            -prior
            +next
            @@ -20,2 +20,3 @@
             shared
            +more
             context
            """, false, [], [new("new", "A"), new("old", "D"), new("changed", "M")]);
        var files = CodeDiff.Parse(review);
        Assert.Equal([CodeGutters.After, CodeGutters.Before, CodeGutters.Both], files.Select(file => file.Gutters));
        var lines = CodeDiff.Format(review, "").ReplaceLineEndings("\n").Split('\n');
        Assert.Contains("    1 +new content", lines);
        Assert.Contains("    1 -deleted", lines);
        Assert.Contains("   20    20  shared", lines);
        Assert.Contains("   21    22  context", lines);
    }

    [Fact]
    public void SingleSidedInsertionInExistingFileKeepsBothColumns()
    {
        var patch = new CodeReview("r", "@@ -3,0 +4 @@\n+more", false, [], [new("existing", "M")]);
        Assert.Equal(CodeGutters.Both, Assert.Single(CodeDiff.Parse(patch)).Gutters);
        Assert.Equal("4", Assert.Single(CodeDiff.Parse(patch)).Lines.Last().After);
    }

    [Fact]
    public void RespectsPerTargetEditingGrantsEvenWhenAnotherRepositoryIsInteractive()
    {
        var local = new CodeTarget("local", "Example", "develop", "Local Agent · Laptop", Local: true);
        var remote = new CodeTarget("docker", "Example", "main", "Managed Docker", Interactive: true);
        var access = new CodeCapabilities(true, 1, true, true, [local, remote], Interactive: true);
        var review = new CodeSession("abc", "Fix", "Example", local.Branch, local.Host, "model", "review", 1,
            DateTimeOffset.UtcNow, TargetId: local.Id);
        Assert.Equal("Example · Local Agent · Laptop · develop", local.Caption);
        Assert.False(access.CanEdit(review));
        Assert.True(access.CanEdit(review with { TargetId = remote.Id }));
        Assert.True(access.CanUseTerminal(review with { TargetId = remote.Id }));
        var localInteractive = access with { Targets = [local with { Interactive = true }, remote] };
        Assert.True(localInteractive.CanEdit(review));
        Assert.False(localInteractive.CanUseTerminal(review));
        Assert.False(localInteractive.CanUseTerminal(review with { TargetId = null }));
        Assert.False(access.CanEdit(review with { TargetId = remote.Id, State = "running" }));
    }
}
