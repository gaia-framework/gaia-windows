using Gaia.Sdk.Contracts.Models.Integrations;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Tests;

public sealed class IntegrationCapabilityGroupTests
{
    [Theory]
    [InlineData("gmail", "Gmail", "drive", "Google Drive")]
    [InlineData("outlook", "Outlook", "onedrive", "OneDrive")]
    public void GroupsPreserveEveryPermissionAndItsEditableState(string mail, string mailLabel, string files, string filesLabel)
    {
        var read = Choice($"{mail}.read");
        var send = Choice($"{mail}.send");
        var file = Choice($"{files}.read");
        var calendar = Choice("calendar.write");
        var future = Choice("future.read");
        GoogleCapabilityViewModel[] choices = [read, send, file, calendar, future];

        var groups = IntegrationCapabilityGroup.Create(choices);

        Assert.Equal([mailLabel, filesLabel, "Calendar", "Other access"], groups.Select(group => group.Label));
        Assert.Equal(choices, groups.SelectMany(group => group.Capabilities));
        Assert.Same(read, groups[0].Capabilities[0]);

        groups[0].Capabilities[0].IsSelected = true;

        Assert.True(read.IsSelected);
        Assert.True(read.HasUnsavedChanges);
        Assert.False(send.IsSelected);
    }

    [Fact]
    public void AccountAndProviderNotifyWhenTheirPermissionCatalogChanges()
    {
        var account = new IntegrationAccountViewModel();
        var provider = new IntegrationProviderViewModel();
        var accountNotifications = new List<string?>();
        var providerNotifications = new List<string?>();

        account.PropertyChanged += (_, change) => accountNotifications.Add(change.PropertyName);
        provider.PropertyChanged += (_, change) => providerNotifications.Add(change.PropertyName);

        account.GoogleCapabilities.Add(Choice("calendar.read"));
        provider.GoogleCapabilities.Add(Choice("onedrive.read"));

        Assert.Contains(nameof(account.CapabilityGroups), accountNotifications);
        Assert.Contains(nameof(provider.CapabilityGroups), providerNotifications);
        Assert.Equal("Calendar", Assert.Single(account.CapabilityGroups).Label);
        Assert.Equal("OneDrive", Assert.Single(provider.CapabilityGroups).Label);
    }

    private static GoogleCapabilityViewModel Choice(string id) => new(new IntegrationCapability
    {
        Id = id,
        Name = id,
        Description = "Synthetic permission"
    }, enabled: false, granted: true);
}
