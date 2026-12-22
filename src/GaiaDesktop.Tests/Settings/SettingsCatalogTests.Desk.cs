using Gaia.Sdk.Contracts.Models.Tools;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Tools;
using GaiaDesktop.Shared.ViewModels.Desk;

namespace GaiaDesktop.Tests;

public sealed partial class SettingsCatalogTests
{
    private static ToolsResponse MailCatalog() => new()
    {
        Tools =
        [
            new()
            {
                Id = "integrations", Provider = "gaia-framework",
                Functions = [new() { Name = "prepare_desk_mail" }, new() { Name = "remove_integration" }]
            },
            new() { Id = "insights", Provider = "gaia-framework", Functions = [new() { Name = "track_mail_reply" }] },
            new() { Id = "outlook", Provider = "third-party", Functions = [new() { Name = "outlook_search" }] }
        ]
    };

    [Fact]
    public async Task DeskMailToolChoicesAreExplicitScopedAndPreserveOtherTools()
    {
        var settings = new TestSettings(new() { [UserSettings.SelectedTools] = "unknown_tool,track_mail_reply" });
        var current = true;
        var panel = new DeskMailTools(new FakeToolService(MailCatalog()), settings, () => current);
        await panel.LoadAsync();

        Assert.Contains("off", panel.Heading);
        Assert.False(panel.Enabled);
        Assert.Equal(["prepare_desk_mail", "track_mail_reply"], panel.Functions.Select(f => f.FunctionName));
        Assert.False(panel.Functions[0].IsSelected);
        Assert.True(panel.Functions[1].IsSelected);
        Assert.Equal("unknown_tool,track_mail_reply", settings.Get<string>(UserSettings.SelectedTools));

        panel.Functions[0].IsSelected = true;
        Assert.False(panel.Enabled);
        panel.Enabled = true;
        Assert.Equal("Mail tools", panel.Heading);
        panel.Functions[1].IsSelected = false;
        Assert.Equal("unknown_tool,prepare_desk_mail", settings.Get<string>(UserSettings.SelectedTools));
        current = false;
        panel.Enabled = false;
        panel.Functions[0].IsSelected = false;
        Assert.True(settings.Get<bool>(UserSettings.ToolsEnabled));
        Assert.Equal("unknown_tool,prepare_desk_mail", settings.Get<string>(UserSettings.SelectedTools));
    }

    [Fact]
    public async Task MailToolsFailClosedOnUnavailableDiscoveryOrChangedSession()
    {
        var settings = new TestSettings([]);
        var unavailable = new DeskMailTools(new FakeToolService(null), settings, () => true);
        await unavailable.LoadAsync();
        Assert.Empty(unavailable.Functions);
        Assert.NotEmpty(unavailable.Notice);
        Assert.False(unavailable.Loading);
        var current = true;
        var catalog = new WaitingCatalog();
        var panel = new DeskMailTools(catalog, settings, () => current);
        var pending = panel.LoadAsync();
        current = false;
        catalog.Result.SetResult(MailCatalog());
        await pending;
        Assert.Empty(panel.Functions);
        Assert.False(panel.Loading);
        Assert.Null(settings.Get<string>(UserSettings.SelectedTools));
    }

    private sealed class WaitingCatalog : IToolService
    {
        public TaskCompletionSource<ToolsResponse?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ToolsResponse?> ListToolsAsync() => Result.Task;

        public Task<int> GetToolCountAsync() => throw new NotSupportedException();
    }
}
