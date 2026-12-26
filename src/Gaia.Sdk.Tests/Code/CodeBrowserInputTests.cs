using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Tests.Code;

public sealed class CodeBrowserInputTests
{
    private static readonly CodeShell Live = new("lease", "rev", 4, "")
    {
        Dap = true,
        Adapters = [new("browser", "Browser", [".html"], ["browser", "browserInput"], ["run"])],
        Debug = new("running", "browser", "index.html", "", [], [], [])
    };

    [Fact]
    public void InputIsBoundToTheActiveBrowserAndSequence()
    {
        CodeDebugRequest[] commands =
        [
            new("browserInput") { Operation = "text", Text = "Résumé 🐈" },
            new("browserInput") { Operation = "key", Key = "Shift+Tab" },
            new("browserInput") { Operation = "scroll", X = 1279, Y = 719, DeltaX = -1200, DeltaY = 0 },
            new("browserInput") { Operation = "reload" },
            new("browserInput") { Operation = "back" },
            new("browserInput") { Operation = "forward" }
        ];
        foreach (var command in commands)
        {
            var json = JsonSerializer.SerializeToElement(command.ForShell(Live), GaiaJson.Options);
            Assert.Equal("debug", json.GetProperty("op").GetString());
            Assert.Equal("lease", json.GetProperty("id").GetString());
            Assert.Equal(4L, json.GetProperty("sequence").GetInt64());
            Assert.Equal("browserInput", json.GetProperty("action").GetString());
            Assert.Equal(command.Operation, json.GetProperty("operation").GetString());
            Assert.Equal(command.Text != null, json.TryGetProperty("text", out _));
            Assert.Equal(command.Key != null, json.TryGetProperty("key", out _));
            Assert.Equal(command.X != null, json.TryGetProperty("deltaX", out _));
            Assert.Throws<ArgumentException>(() => command.ForShell(Live with { Adapters = [] }));
            Assert.Throws<ArgumentException>(() => command.ForShell(Live with { Debug = Live.Debug! with { BrowserInput = false } }));
            Assert.Throws<ArgumentException>(() => command.ForShell(Live with { Debug = Live.Debug! with { State = "paused" } }));
        }
    }

    [Fact]
    public void ResponsiveGuestLaunchResizeAndPointerBoundsRequireMatchingCapabilities()
    {
        var responsive = Live with
        {
            Adapters = [Live.Adapters![0] with { Features = ["browser", "browserInput", "browserViewport"] }],
            Debug = Live.Debug! with { ViewportWidth = 393, ViewportHeight = 860 }
        };
        var launch = new CodeDebugRequest("start", "browser", "index.html", [])
        {
            Mode = "run", Width = 393, Height = 860
        };
        var start = JsonSerializer.SerializeToElement(launch.ForShell(responsive), GaiaJson.Options);
        Assert.Equal(393, start.GetProperty("width").GetInt32());
        Assert.Equal(860, start.GetProperty("height").GetInt32());
        Assert.Throws<ArgumentException>(() => launch.ForShell(Live));
        Assert.Throws<ArgumentException>(() => (launch with { Height = null }).ForShell(responsive));
        Assert.Throws<ArgumentException>(() => (launch with { Width = 159 }).ForShell(responsive));

        var resize = new CodeDebugRequest("browserInput") { Operation = "resize", Width = 4096, Height = 2048 };
        var json = JsonSerializer.SerializeToElement(resize.ForShell(responsive), GaiaJson.Options);
        Assert.Equal(4096, json.GetProperty("width").GetInt32());
        Assert.Throws<ArgumentException>(() => resize.ForShell(responsive with { Debug = Live.Debug }));
        Assert.Throws<ArgumentException>(() => (resize with { Height = 2049 }).ForShell(responsive));
        Assert.Throws<ArgumentException>(() => (resize with { X = 12 }).ForShell(responsive));

        var click = new CodeDebugRequest("click") { X = 392, Y = 859 };
        Assert.NotNull(click.ForShell(responsive));
        Assert.Throws<ArgumentException>(() => click.ForShell(Live));
        Assert.Throws<ArgumentException>(() => (click with { X = 393 }).ForShell(responsive));
        var wheel = click with { Action = "browserInput", Operation = "scroll", DeltaX = 0, DeltaY = -100 };
        Assert.NotNull(wheel.ForShell(responsive));
        Assert.Throws<ArgumentException>(() => (wheel with { Y = 860 }).ForShell(responsive));
    }

    [Fact]
    public void RejectsUnsupportedOrAmbiguousCommands()
    {
        CodeDebugRequest[] invalid =
        [
            new("browserInput") { Operation = "key", Key = "F5" },
            new("browserInput") { Operation = "text", Text = new string('a', 1025) },
            new("browserInput") { Operation = "text", Text = "abc\n" },
            new("browserInput") { Operation = "scroll", X = 1280, Y = 0, DeltaX = 10, DeltaY = 0 },
            new("browserInput") { Operation = "scroll", X = 1, Y = 0, DeltaX = 0, DeltaY = 1201 },
            new("browserInput") { Operation = "scroll", X = 1, Y = 0, DeltaX = 0, DeltaY = 0 },
            new("browserInput") { Operation = "back", Key = "Enter" },
            new("capture") { Text = "ignored" },
            new("browserInput") { Operation = "open" }
        ];
        foreach (var command in invalid)
            Assert.Throws<ArgumentException>(() => command.ForShell(Live));
    }
}
