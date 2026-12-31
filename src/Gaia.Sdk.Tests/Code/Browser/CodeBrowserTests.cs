using Gaia.Sdk.Code;
using System.Text.Json;

namespace Gaia.Sdk.Tests.Code;

public sealed class CodeBrowserTests
{
    private static readonly CodeBrowserSession Page = new(
        "browser", 4, "app", "workspace", "Task", "human", "index.html", 724, 400,
        ["click", "text", "release", "takeover", "close", "resize", "closeTab", "newTab", "key", "scroll"],
        [new("a", "Page", true)], [], true);

    [Fact]
    public void RequiresPositiveCapabilityAndMatchingInteractiveTarget()
    {
        var target = new CodeTarget("app", "App", "main", "Managed", Interactive: true);
        var access = new CodeCapabilities(true, 1, true, true, [target]);
        var task = new CodeSession("task", "Test", "App", "main", "Managed", "qa", "running", 1,
            DateTimeOffset.UnixEpoch, TargetId: "app");
        Assert.False(access.OffersBrowser(task));
        access = access with { BrowserSessions = true };
        Assert.True(access.OffersBrowser(task));
        Assert.False(access.OffersBrowser(task with { TargetId = "other" }));
        Assert.False((access with { Targets = [target with { Interactive = false }] }).OffersBrowser(task));
    }

    [Fact]
    public void PrivateAndConnectedDestinationsRespectOriginAndAddressRules()
    {
        var site = new CodeBrowserTarget("a", "App", "private", ["https://app.example"]);
        Assert.True(site.AllowsAddress("https://app.example/docs"));
        Assert.False(site.AllowsAddress("https://app.example:4321"));
        Assert.False(site.AllowsAddress("http://app.example"));
        Assert.False(site.AllowsAddress("https://user@app.example"));
        Assert.False(site.AllowsAddress("https://app.example.other.example"));
        var files = site with { Kind = "workspace" };
        Assert.True(files.AllowsAddress("docs/index.html"));
        Assert.True(files.AllowsAddress("static/index.tsx"));
        Assert.False(files.AllowsAddress("docs/index.md"));
        Assert.False(files.AllowsAddress("private.txt"));
        Assert.False(files.AllowsAddress("docs/../index.html"));
        Assert.False(files.AllowsAddress("http://app.example"));
        Assert.True((site with { Kind = "chrome" }).AllowsAddress(null));
        Assert.False((site with { Kind = "computer" }).AllowsAddress("index.html"));
    }

    [Fact]
    public void InputIsBoundToAnAdvertisedOperationOwnerFrameAndVersion()
    {
        var click = new CodeBrowserCommand("click", X: 0, Y: 399, Text: "unused");
        var json = JsonSerializer.SerializeToElement(click.ForSession(Page), JsonSerializerOptions.Web);
        Assert.Equal("browser", json.GetProperty("id").GetString());
        Assert.Equal(4, json.GetProperty("version").GetInt64());
        Assert.Equal(399, json.GetProperty("y").GetInt32());
        Assert.False(json.TryGetProperty("text", out _));
        Assert.Throws<ArgumentException>(() => (click with { Y = 400 }).ForSession(Page));
        Assert.Throws<ArgumentException>(() => new CodeBrowserCommand("text", Text: "\n").ForSession(Page));
        Assert.Throws<ArgumentException>(() =>
            new CodeBrowserCommand("scroll", X: 0, Y: 0, DeltaX: 0, DeltaY: 1201).ForSession(Page));
        Assert.Throws<ArgumentException>(() => new CodeBrowserCommand("closeTab", TabId: "other").ForSession(Page));
        Assert.Throws<ArgumentException>(() => new CodeBrowserCommand("resize", Width: 4096, Height: 4096).ForSession(Page));
        Assert.Throws<InvalidOperationException>(() => new CodeBrowserCommand("forward").ForSession(Page));
        var agent = Page with { Controller = "agent" };
        Assert.Throws<InvalidOperationException>(() => click.ForSession(agent));
        Assert.True(agent.Allows("takeover"));
        Assert.True(agent.Allows("close"));
        Assert.False(agent.Allows("release"));
        Assert.False((Page with { AgentAllowed = false }).Allows("release"));
    }

    [Fact]
    public void RejectsReorderedAndWrongSessionReplies()
    {
        Assert.Throws<JsonException>(() => (Page with { Version = 3 }).Checked(Page));
        Assert.Throws<JsonException>(() => (Page with { TargetId = "different" }).Checked(Page));
        Assert.Throws<JsonException>(() => (Page with { Id = "different" }).Checked(Page));
        Assert.Throws<JsonException>(() => (Page with { Controller = "other" }).Checked(Page));
    }
}
