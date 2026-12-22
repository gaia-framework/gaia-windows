using Gaia.Sdk.Contracts.Models.Integrations;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Services.Integrations;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed partial class SettingsCatalogTests
{
    private sealed class IntegrationSession : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthorizationNotifications
    {
        public long AuthorizationGeneration { get; private set; }

        public string ApiBaseUrl { get; set; } = "https://original.example.test";

        public string? GetAccessToken() => null;

        public event Action? AuthorizationChanged;

        public void SwitchUser()
        {
            AuthorizationGeneration++;
            AuthorizationChanged?.Invoke();
        }
    }

    private static FakeIntegrationsService ContactService(string provider)
    {
        var response = new GoogleIntegrationAccountsResponse
        {
            Accounts = [new()
            {
                ProviderAccountId = "work",
                Email = "alex@example.test",
                GrantedCapabilities = ["contacts.read"],
                EnabledCapabilities = ["contacts.read"]
            }]
        };
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = provider,
            Enabled = true,
            Capabilities = [new() { Id = "contacts.read" }, new() { Id = "contacts.write" }]
        }])
        {
            GoogleStarter = (_, _) => Task.FromResult("https://example.test/consent")
        };

        if (provider == "google")
            service.GoogleAccounts = response;
        else
            service.MicrosoftAccounts = response;

        return service;
    }

    [Theory]
    [InlineData("google")]
    [InlineData("microsoft")]
    public async Task PendingDisconnectBlocksOtherAccountWritesAcrossPageReplacement(string provider)
    {
        var service = ContactService(provider);
        var writes = new IntegrationPermissionWrites();
        using var first = CreateIntegrationsViewModel(service, permissionWrites: writes);
        using var replacement = CreateIntegrationsViewModel(service, permissionWrites: writes);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnects = 0;
        service.DisconnectProvider = (_, _) => ++disconnects == 1 ? finish.Task : Task.CompletedTask;
        await first.LoadAsync();
        var pending = first.DisconnectAccountAsync(Assert.Single(Assert.Single(first.Integrations).Accounts));
        first.Dispose();
        await replacement.LoadAsync();
        var row = Assert.Single(Assert.Single(replacement.Integrations).Accounts);
        await row.SaveGoogleCapabilitiesCommand!.ExecuteAsync(null);
        await row.ReconnectGoogleCommand!.ExecuteAsync(null);
        await row.DefaultContactsCommand!.ExecuteAsync(null);
        await replacement.DisconnectAccountAsync(row);
        finish.SetResult();
        await pending;

        Assert.Empty(service.VersionedUpdates);
        Assert.Equal(0, service.GoogleStarts);
        Assert.Empty(service.GoogleAccounts.Defaults);
        Assert.Empty(service.MicrosoftAccounts.Defaults);
        Assert.Equal(1, disconnects);
        Assert.False(row.CanDisconnect);
        Assert.False(writes.IsPending(provider, "work"));
        var refreshed = Assert.Single(Assert.Single(replacement.Integrations).Accounts);
        Assert.True(refreshed.CanDisconnect);
        Assert.True(refreshed.ReconnectGoogleCommand!.CanExecute(null));
    }

    [Theory]
    [InlineData("google", "session")]
    [InlineData("microsoft", "server")]
    [InlineData("google", "removed")]
    [InlineData("microsoft", "offline")]
    [InlineData("google", "differentOwner")]
    [InlineData("microsoft", "permissions")]
    [InlineData("google", "revocation")]
    [InlineData("microsoft", "disposed")]
    [InlineData("google", "valid")]
    [InlineData("microsoft", "valid")]
    public async Task ReconnectRequiresAFreshMatchAfterThePermissionWrite(string provider, string change)
    {
        var session = new IntegrationSession();
        var service = ContactService(provider);
        var launcher = new NullUriLauncher();
        using var model = CreateIntegrationsViewModel(service, launcher, session: session);
        await model.LoadAsync();

        var account = Assert.Single(Assert.Single(model.Integrations).Accounts);
        var response = provider == "google" ? service.GoogleAccounts : service.MicrosoftAccounts;
        var reload = new TaskCompletionSource<GoogleIntegrationAccountsResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.GoogleAccountsLoader = () => reload.Task;
        service.MicrosoftAccountsLoader = () => reload.Task;

        var pending = account.ReconnectGoogleCommand!.ExecuteAsync(null);
        Assert.Single(service.VersionedUpdates);
        Assert.False(pending.IsCompleted);

        switch (change)
        {
            case "session":
                session.SwitchUser();
                break;
            case "server":
                session.ApiBaseUrl = "https://other.example.test";
                break;
            case "disposed":
                model.Dispose();
                break;
            case "offline":
                reload.SetException(new OperationCanceledException("The GAIA session changed."));
                break;
            case "removed":
                response = new();
                break;
            case "differentOwner":
                response.Accounts[0].Email = "another@example.test";
                break;
            case "permissions":
                response.Accounts[0].EnabledCapabilities = ["contacts.write"];
                break;
            case "revocation":
                response.Accounts[0].RevocationPending = true;
                break;
        }

        reload.TrySetResult(response);
        await pending;

        Assert.Equal(change == "valid" ? 1 : 0, service.GoogleStarts);
        Assert.Equal(service.GoogleStarts, launcher.Uris.Count);
    }

    [Theory]
    [InlineData("session")]
    [InlineData("server")]
    [InlineData("disposed")]
    [InlineData("replaced")]
    public async Task ConsentResponseAndDelayedAccountCommandsCannotEscapeTheirOriginalPage(string change)
    {
        var session = new IntegrationSession();
        var launcher = new NullUriLauncher();
        var service = ContactService("google");
        var consent = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.GoogleStarter = (_, _) => consent.Task;
        using var model = CreateIntegrationsViewModel(service, launcher, session: session);
        await model.LoadAsync();

        var first = Assert.Single(Assert.Single(model.Integrations).Accounts);
        var operation = first.ReconnectGoogleCommand!.ExecuteAsync(null);
        Assert.Equal(1, service.GoogleStarts);
        var awaitingConsent = Assert.Single(Assert.Single(model.Integrations).Accounts);

        await ChangePageAsync(model, session, change);

        consent.SetResult("https://example.test/consent");
        await operation;

        Assert.Empty(launcher.Uris);
        await VerifyStaleCommandsAsync(model, awaitingConsent, service);
    }

    [Theory]
    [InlineData("session")]
    [InlineData("server")]
    [InlineData("disposed")]
    [InlineData("replaced")]
    public async Task DelayedConfirmationCannotDisconnectOrSetDefaultsOnAnotherSession(string change)
    {
        var service = ContactService("google");
        var session = new IntegrationSession();
        using var model = CreateIntegrationsViewModel(service, session: session);
        await model.LoadAsync();

        var original = Assert.Single(Assert.Single(model.Integrations).Accounts);
        Assert.True(original.DefaultContactsCommand!.CanExecute(null));

        if (change == "replaced")
        {
            original.GoogleCapabilities.Single(c => c.Id == "contacts.write").IsSelected = true;
            service.GoogleAccounts.Accounts[0].Email = "another@example.test";
        }

        await ChangePageAsync(model, session, change);

        if (change == "replaced")
        {
            var current = Assert.Single(Assert.Single(model.Integrations).Accounts);
            Assert.False(current.GoogleCapabilities.Single(c => c.Id == "contacts.write").IsSelected);
        }

        await VerifyStaleCommandsAsync(model, original, service);
        Assert.Empty(service.VersionedUpdates);
    }

    [Fact]
    public async Task RefreshRemainsAvailableAfterAnOutageButStopsWhenTheSessionEnds()
    {
        var service = ContactService("google");
        var session = new IntegrationSession();
        using var model = CreateIntegrationsViewModel(service, session: session);
        service.FailLoad = true;
        await model.LoadAsync();

        Assert.True(model.HasError);
        Assert.True(model.CanRefresh);
        Assert.True(model.RetryCommand.CanExecute(null));

        service.FailLoad = false;
        await model.RetryCommand.ExecuteAsync(null);
        Assert.Single(model.Integrations);

        var next = new TaskCompletionSource<GoogleIntegrationAccountsResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.GoogleAccountsLoader = () => next.Task;
        var pending = model.RetryCommand.ExecuteAsync(null);
        Assert.True(model.IsLoading);

        session.SwitchUser();
        Assert.False(model.IsLoading);
        Assert.False(model.CanRefresh);

        next.SetResult(service.GoogleAccounts);
        await pending;

        Assert.False(model.RetryCommand.CanExecute(null));
        Assert.Empty(model.Integrations);
        Assert.Contains("Reopen Integrations", model.ErrorMessage);
    }

    private static async Task ChangePageAsync(IntegrationsSettingsPageViewModel model, IntegrationSession session, string change)
    {
        switch (change)
        {
            case "session":
                session.SwitchUser();
                Assert.Empty(model.Integrations);
                break;
            case "server":
                session.ApiBaseUrl = "https://other.example.test";
                break;
            case "disposed":
                model.Dispose();
                break;
            case "replaced":
                await model.LoadAsync();
                break;
        }
    }

    private static async Task VerifyStaleCommandsAsync(
        IntegrationsSettingsPageViewModel model,
        IntegrationAccountViewModel account,
        FakeIntegrationsService service)
    {
        service.FailGoogleDisconnect = true;
        Assert.False(account.DefaultContactsCommand!.CanExecute(null));
        await account.DefaultContactsCommand.ExecuteAsync(null);
        await account.SaveGoogleCapabilitiesCommand!.ExecuteAsync(null);
        await model.DisconnectAccountAsync(account);

        Assert.Empty(service.GoogleAccounts.Defaults);
        Assert.False(service.GoogleAccounts.Accounts[0].RevocationPending);
    }
}
