using GaiaDesktop.Services.Events;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Realtime;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Factories;
using Gaia.Sdk.Contracts.Models.Integrations;
using GaiaDesktop.Shared.Models.Realtime;
using GaiaDesktop.Shared.Models.Settings;
using Gaia.Sdk.Contracts.Models.Tools;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Integrations;
using GaiaDesktop.Shared.Services.Tools;
using GaiaDesktop.Shared.ViewModels.Pages;
using Newtonsoft.Json;

namespace GaiaDesktop.Tests;

public sealed partial class SettingsCatalogTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImageToolsDialog_UnexpectedCatalogFailureRestoresLoadingState(bool cancelled)
    {
        var settings = new TestSettings([]);
        var tools = new ToolsSettingsPageViewModel(new FakeToolService(CreateToolsResponse()), settings, new NullLogger());
        // Model an unexpected catalog-boundary exception before its inner service catch.
        tools.PropertyChanged += (_, _) => throw (cancelled ? new OperationCanceledException("private detail") : new InvalidOperationException("private detail"));

        var model = new GaiaDesktop.Shared.ViewModels.Dialogs.ImageToolsDialogViewModel(tools, settings);

        await model.LoadAsync();

        Assert.False(model.IsLoading);
        Assert.True(model.HasError);
        Assert.True(model.HasLoadError);
        Assert.DoesNotContain("private", model.ErrorMessage);
        Assert.False(model.GenerationAvailable);
        Assert.False(model.EditingAvailable);
        Assert.False(model.ToolsEnabled);
    }

    [Fact]
    public async Task ImageToolsDialog_PreservesOtherSelectionsAndRequiresExplicitPermission()
    {
        var settings = new TestSettings(new Dictionary<string, object?> { [UserSettings.SelectedTools] = "get_weather" });
        var catalog = CreateToolsResponse();

        catalog.Tools.Add(new ToolInfo
        {
            Id = "images",
            Functions = [
            new() { Name = "generate_image", Description = "Generate" },
            new() { Name = "edit_image", Description = "Edit" },
        ]
        });

        var model = new GaiaDesktop.Shared.ViewModels.Dialogs.ImageToolsDialogViewModel(
            new ToolsSettingsPageViewModel(new FakeToolService(catalog), settings, new NullLogger()), settings);

        await model.LoadAsync();

        Assert.True(model.GenerationAvailable);
        Assert.True(model.EditingAvailable);
        Assert.False(model.HasLoadError);
        Assert.False(model.ToolsEnabled);
        Assert.False(model.Editing!.IsSelected);

        model.Editing.IsSelected = true;

        Assert.False(model.ToolsEnabled);
        Assert.Contains("get_weather", settings.Get<string>(UserSettings.SelectedTools)!);
        Assert.Contains("edit_image", settings.Get<string>(UserSettings.SelectedTools)!);
        Assert.DoesNotContain("generate_image", settings.Get<string>(UserSettings.SelectedTools)!);

        model.ToolsEnabled = true;

        Assert.True(settings.Get<bool>(UserSettings.ToolsEnabled));
    }

    [Fact]
    public async Task ImageToolsDialog_DiscoveryFailureDoesNotEnableMissingTools()
    {
        var settings = new TestSettings([]);
        var model = new GaiaDesktop.Shared.ViewModels.Dialogs.ImageToolsDialogViewModel(
            new ToolsSettingsPageViewModel(new FakeToolService(null), settings, new NullLogger()), settings);

        await model.LoadAsync();

        Assert.True(model.HasError);
        Assert.True(model.HasLoadError);
        Assert.False(model.IsLoading);
        Assert.False(model.GenerationAvailable);
        Assert.False(model.EditingAvailable);
        Assert.False(model.ToolsEnabled);
    }

    [Fact]
    public async Task ImageToolsDialog_MissingServerCapabilitiesAreInformationalNotLoadFailures()
    {
        var settings = new TestSettings([]);
        var model = new GaiaDesktop.Shared.ViewModels.Dialogs.ImageToolsDialogViewModel(
            new ToolsSettingsPageViewModel(new FakeToolService(CreateToolsResponse()), settings, new NullLogger()), settings);

        await model.LoadAsync();

        Assert.True(model.HasError);
        Assert.False(model.HasLoadError);
        Assert.False(model.GenerationAvailable);
        Assert.False(model.EditingAvailable);
    }

    [Fact]
    public void RealtimeSelection_UsesSavedThenProviderDefaultsThenFirstAvailable()
    {
        var disabled = CreateRealtimeProvider("disabled", enabled: false, "disabled-voice", "disabled-voice");
        var openAi = CreateRealtimeProvider("openai", enabled: true, "marin", "alloy", "marin");
        var azure = CreateRealtimeProvider("azure", enabled: true, "aria", "aria");

        Assert.Same(azure, RealtimeProviderSelection.SelectProvider([disabled, openAi, azure], "AZURE"));
        Assert.Same(openAi, RealtimeProviderSelection.SelectProvider([disabled, openAi, azure], "missing"));
        Assert.Equal("alloy", RealtimeProviderSelection.SelectVoice(openAi, "ALLOY")?.Id);
        Assert.Equal("marin", RealtimeProviderSelection.SelectVoice(openAi, "missing")?.Id);

        openAi.DefaultVoice = "missing";

        Assert.Equal("alloy", RealtimeProviderSelection.SelectVoice(openAi, savedVoice: null)?.Id);
    }

    [Fact]
    public void RealtimeProviderCatalog_DeserializesStructuredModelsFromGaia()
    {
        const string json = """
            {
              "providers": [
                {
                  "name": "openai",
                  "enabled": true,
                  "defaultModel": "gpt-realtime",
                  "models": [{ "id": "gpt-realtime", "displayName": "GPT Realtime" }],
                  "defaultVoice": "marin",
                  "voices": [{ "id": "marin", "displayName": "Marin" }]
                }
              ]
            }
            """;

        var response = System.Text.Json.JsonSerializer.Deserialize<RealtimeProvidersResponseDto>(
            json,
            GaiaJson.Options);

        var provider = Assert.Single(Assert.IsType<RealtimeProvidersResponseDto>(response).Providers);
        var model = Assert.Single(provider.Models);

        Assert.Equal("gpt-realtime", model.Id);
        Assert.Equal("GPT Realtime", model.DisplayName);
    }

    [Fact]
    public async Task ToolsSettings_LoadsFiltersAndPersistsSelectionImmediately()
    {
        var settings = new TestSettings(new Dictionary<string, object?>
        {
            [UserSettings.SelectedTools] = "get_weather",
        });
        var viewModel = new ToolsSettingsPageViewModel(
            new FakeToolService(CreateToolsResponse()),
            settings,
            new NullLogger());

        await viewModel.LoadAsync();

        Assert.Equal(2, viewModel.VisibleGroups.Count);
        Assert.Equal(1, viewModel.SelectedCount);
        Assert.Contains("github", viewModel.ProviderOptions);
        Assert.True(viewModel.VisibleGroups.SelectMany(group => group.Functions)
            .Single(function => function.FunctionName == "get_weather").IsSelected);

        viewModel.SelectedProvider = "github";

        Assert.Single(viewModel.VisibleGroups);

        viewModel.SearchText = "issues";

        var issueFunction = Assert.Single(viewModel.VisibleGroups.Single().Functions);

        issueFunction.IsSelected = true;

        Assert.Equal(2, viewModel.SelectedCount);

        var persisted = settings.Get<string>(UserSettings.SelectedTools);

        Assert.NotNull(persisted);
        Assert.Contains("get_weather", persisted, StringComparison.Ordinal);
        Assert.Contains("get_repo_issues", persisted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolsSettings_UnavailableCatalogShowsRetryableError()
    {
        var viewModel = new ToolsSettingsPageViewModel(
            new FakeToolService(response: null),
            new TestSettings([]),
            new NullLogger());

        await viewModel.LoadAsync();

        Assert.True(viewModel.HasError);
        Assert.Empty(viewModel.VisibleGroups);
        Assert.False(viewModel.IsLoading);
    }

    [Fact]
    public async Task IntegrationsSettings_SeparatesDiscoveryCredentialsAndCountsConnectedAccounts()
    {
        var integrationService = new FakeIntegrationsService(
            available:
            [
                new Integration { Provider = "github", Description = "GitHub", Enabled = true },
                new Integration { Provider = "spotify", Description = "Spotify", Enabled = true },
            ],
            connected:
            [
                new Integration
                {
                    Provider = "github",
                    AccountUsername = "octocat",
                    AccountId = "1",
                    AuthType = "oauth",
                    IsPrimary = true,
                },
                new Integration
                {
                    Provider = "github",
                    AccountUsername = "discovery",
                    AccountId = "2",
                    AuthType = "app_oauth",
                },
            ]);
        using var viewModel = CreateIntegrationsViewModel(integrationService);

        await viewModel.LoadAsync();

        Assert.Equal(1, viewModel.ConnectedAccountCount);
        Assert.Equal("1 account connected", viewModel.ConnectedAccountCountText);

        var github = viewModel.Integrations.Single(provider => provider.ProviderKey == "github");

        Assert.Single(github.Accounts);
        Assert.Single(github.DiscoveryAccounts);
        Assert.True(github.HasAccounts);
        Assert.True(github.HasDiscoveryAccounts);
    }

    [Fact]
    public async Task AccountRequestsStartIndependentlyAndOnlyTheFailedProviderShowsAnError()
    {
        var google = new TaskCompletionSource<GoogleIntegrationAccountsResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var microsoftStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeIntegrationsService(available:
        [
            new Integration { Provider = "google", Enabled = true },
            new Integration { Provider = "microsoft", Enabled = true }
        ])
        {
            GoogleAccountsLoader = () => google.Task,
            MicrosoftAccountsLoader = () =>
            {
                microsoftStarted.SetResult();
                return Task.FromResult(new GoogleIntegrationAccountsResponse());
            }
        };
        using var model = CreateIntegrationsViewModel(service);
        var load = model.LoadAsync();

        await microsoftStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        google.SetException(new IOException("offline"));
        await load;

        Assert.False(model.IsLoading);
        Assert.False(model.HasError);
        Assert.True(model.Integrations.Single(row => row.ProviderKey == "google").HasAccountLoadError);
        Assert.False(model.Integrations.Single(row => row.ProviderKey == "microsoft").HasAccountLoadError);
    }

    [Theory]
    [InlineData("google")]
    [InlineData("microsoft")]
    public async Task IntegrationProviderNavigation_PreservesPermissionChoicesAndLegacyControls(string providerKey)
    {
        var service = new FakeIntegrationsService(available:
        [
            new Integration { Provider = "google", Enabled = true, Capabilities = [new() { Id = "gmail.read", Name = "Read Gmail" }] },
            new Integration { Provider = "microsoft", Enabled = true, Capabilities = [new() { Id = "outlook.read", Name = "Read Outlook" }] },
            new Integration { Provider = "github", Enabled = true },
            new Integration { Provider = "x", Enabled = true },
            new Integration { Provider = "spotify", Enabled = true },
        ]);
        using var model = CreateIntegrationsViewModel(service);

        await model.LoadAsync();

        var provider = model.Integrations.Single(item => item.ProviderKey == providerKey);
        var permission = Assert.Single(provider.GoogleCapabilities);

        permission.IsSelected = true;

        model.OpenProvider(provider);

        Assert.True(model.IsProviderDetail);
        Assert.True(provider.ShowDetails);
        Assert.False(provider.ShowSummary);
        Assert.Single(model.Integrations, item => item.IsVisibleInNavigation);
        Assert.Equal("Back to integrations", model.BackLabel);

        model.ShowOverview();

        Assert.False(model.IsProviderDetail);
        Assert.True(provider.ShowSummary);
        Assert.True(permission.IsSelected);
        Assert.All(model.Integrations, item => Assert.True(item.IsVisibleInNavigation));
        Assert.All(model.Integrations.Where(item => !item.IsManagedProvider), item => Assert.True(item.ShowDetails));

        model.OpenProvider(provider);

        Assert.Same(permission, Assert.Single(provider.GoogleCapabilities));
        Assert.True(permission.IsSelected);
    }

    [Fact]
    public async Task GoogleIntegrations_ExplicitConsentAndSeparateServiceDefaultsAndMissingConsent()
    {
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = "google", Enabled = true,
            Capabilities = [new() { Id = "gmail.read", Name = "Read Gmail" }, new() { Id = "gmail.send", Name = "Send Gmail" }, new() { Id = "drive.read", Name = "Read Drive" }]
        }])
        {
            GoogleAccounts = new GoogleIntegrationAccountsResponse
            {
                Defaults = new() { ["gmail"] = "a", ["drive"] = "b" },
                Accounts = [new() { ProviderAccountId = "a", Email = "a@example.com", GrantedCapabilities = ["gmail.read"], EnabledCapabilities = ["gmail.read", "gmail.send"] },
                    new() { ProviderAccountId = "b", Email = "b@example.com", GrantedCapabilities = ["drive.read"], EnabledCapabilities = ["drive.read"], ReconnectRequired = true, RevocationPending = true }]
            }
        };
        using var model = CreateIntegrationsViewModel(service);

        await model.LoadAsync();

        var google = Assert.Single(model.Integrations);

        Assert.True(google.IsGoogle);
        Assert.All(google.GoogleCapabilities, capability =>
        {
            Assert.False(capability.IsSelected);
            Assert.False(capability.HasStatus);
            Assert.False(capability.HasUnsavedChanges);
        });
        Assert.Contains("separate from signing in", google.PrivacyDisclosure);
        Assert.Equal(2, model.ConnectedAccountCount);

        var gmail = google.Accounts[0];

        Assert.True(gmail.ReconnectRequired);
        Assert.Contains("needs Google permission", gmail.GoogleStatus);
        Assert.Equal("Gmail: default account", gmail.GmailDefaultStatus);
        Assert.Equal("Drive: another account is the default", gmail.DriveDefaultStatus);
        Assert.Equal("Saved access: Enabled · Google permission: Granted", gmail.GoogleCapabilities.Single(item => item.Id == "gmail.read").StatusText);

        var send = gmail.GoogleCapabilities.Single(item => item.Id == "gmail.send");

        Assert.Equal("Saved access: Enabled · Google permission: Not granted", send.StatusText);
        Assert.True(send.HasStatus);
        Assert.False(send.HasUnsavedChanges);

        var selectionNotifications = new List<string?>();

        send.PropertyChanged += (_, args) => selectionNotifications.Add(args.PropertyName);
        send.IsSelected = false;

        Assert.True(send.HasUnsavedChanges);
        Assert.Contains(nameof(send.HasUnsavedChanges), selectionNotifications);
        Assert.Equal("Saved access: Enabled · Google permission: Not granted", send.StatusText);

        send.IsSelected = true;

        Assert.False(send.HasUnsavedChanges);
        Assert.Equal("Saved access: Off · Google permission: Not granted", gmail.GoogleCapabilities.Single(item => item.Id == "drive.read").StatusText);
        Assert.False(gmail.ShowSetPrimary);
        Assert.False(gmail.ShowPrimaryBadge);
        Assert.True(gmail.CanDefaultGmail);
        Assert.False(gmail.CanDefaultDrive);

        gmail.GoogleCapabilities.Single(item => item.Id == "drive.read").IsSelected = true;

        Assert.False(gmail.DefaultDriveCommand!.CanExecute(null));

        var drive = google.Accounts[1];

        Assert.Equal("Drive: default account", drive.DriveDefaultStatus);
        Assert.False(drive.CanDefaultDrive);
        Assert.False(drive.CanReconnectGoogle);
        Assert.False(drive.ReconnectGoogleCommand!.CanExecute(null));
        Assert.False(drive.SaveGoogleCapabilitiesCommand!.CanExecute(null));
        Assert.True(drive.CanDisconnect);
        Assert.Contains("Retry Disconnect", drive.GoogleStatus);
    }

    [Fact]
    public async Task GoogleConnect_ReevaluatesForZeroOneZeroSelectedPermissions()
    {
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = "google", Enabled = true,
            Capabilities = [new() { Id = "gmail.read", Name = "Read Gmail" }]
        }]);
        using var model = CreateIntegrationsViewModel(service);

        await model.LoadAsync();

        var provider = Assert.Single(model.Integrations);
        var command = provider.ConnectNewAccountCommand!;

        Assert.False(command.CanExecute(null));

        await command.ExecuteAsync(null);

        Assert.Equal(0, service.GoogleStarts);

        var observedStates = new List<bool>();

        command.CanExecuteChanged += (_, _) => observedStates.Add(command.CanExecute(null));

        var permission = Assert.Single(provider.GoogleCapabilities);

        permission.IsSelected = true;

        Assert.True(command.CanExecute(null));

        permission.IsSelected = false;

        Assert.False(command.CanExecute(null));
        Assert.Collection(observedStates, state => Assert.True(state), state => Assert.False(state));
        Assert.Equal(0, service.GoogleStarts);
    }

    [Fact]
    public async Task GoogleDefaults_BlockUnsavedPermissionEditsAndReevaluateAfterSave()
    {
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = "google", Enabled = true,
            Capabilities = [new() { Id = "gmail.read", Name = "Read Gmail" }, new() { Id = "drive.read", Name = "Read Drive" }]
        }])
        {
            GoogleAccounts = new() { Accounts = [new() { ProviderAccountId = "a", EnabledCapabilities = ["gmail.read", "drive.read"], GrantedCapabilities = ["gmail.read", "drive.read"] }] }
        };

        service.GoogleAccountUpdater = (accountId, enabled) =>
        {
            service.GoogleAccounts.Accounts.Single(item => item.ProviderAccountId == accountId).EnabledCapabilities = enabled.ToArray();

            return Task.CompletedTask;
        };

        using var model = CreateIntegrationsViewModel(service);

        await model.LoadAsync();

        var account = Assert.Single(Assert.Single(model.Integrations).Accounts);
        var gmail = account.DefaultGmailCommand!;
        var drive = account.DefaultDriveCommand!;
        var observedGmailStates = new List<bool>();
        var observedDriveStates = new List<bool>();

        gmail.CanExecuteChanged += (_, _) => observedGmailStates.Add(gmail.CanExecute(null));
        drive.CanExecuteChanged += (_, _) => observedDriveStates.Add(drive.CanExecute(null));

        Assert.True(gmail.CanExecute(null));
        Assert.True(drive.CanExecute(null));

        var permission = account.GoogleCapabilities.Single(item => item.Id == "gmail.read");

        permission.IsSelected = false;

        Assert.False(gmail.CanExecute(null));
        Assert.False(drive.CanExecute(null));

        permission.IsSelected = true;

        Assert.True(gmail.CanExecute(null));
        Assert.True(drive.CanExecute(null));

        permission.IsSelected = false;

        Assert.Collection(observedGmailStates, state => Assert.False(state), state => Assert.True(state), state => Assert.False(state));
        Assert.Collection(observedDriveStates, state => Assert.False(state), state => Assert.True(state), state => Assert.False(state));

        await account.SaveGoogleCapabilitiesCommand!.ExecuteAsync(null);

        var saved = Assert.Single(Assert.Single(model.Integrations).Accounts);

        Assert.False(saved.DefaultGmailCommand!.CanExecute(null));
        Assert.True(saved.DefaultDriveCommand!.CanExecute(null));
        Assert.All(saved.GoogleCapabilities, item => Assert.False(item.HasUnsavedChanges));
        Assert.Equal(1, service.GoogleSaves);
    }

    [Theory]
    [InlineData("google", false, false)]
    [InlineData("google", true, false)]
    [InlineData("google", false, true)]
    [InlineData("google", true, true)]
    [InlineData("microsoft", false, false)]
    [InlineData("microsoft", true, false)]
    [InlineData("microsoft", false, true)]
    [InlineData("microsoft", true, true)]
    public async Task PermissionVersionFollowsSavedAndSelectedDeskAccess(string provider, bool saved, bool selected)
    {
        var response = new GoogleIntegrationAccountsResponse
        {
            Accounts = [new()
            {
                ProviderAccountId = "account",
                EnabledCapabilities = saved ? ["contacts.read"] : [],
                GrantedCapabilities = ["calendar.read", "contacts.read"]
            }]
        };
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = provider, Enabled = true,
            Capabilities = [new() { Id = "calendar.read" }, new() { Id = "contacts.read" }]
        }]);
        if (provider == "google")
            service.GoogleAccounts = response;
        else
            service.MicrosoftAccounts = response;

        using var model = CreateIntegrationsViewModel(service);
        await model.LoadAsync();
        var account = Assert.Single(Assert.Single(model.Integrations).Accounts);
        account.GoogleCapabilities.Single(item => item.Id == "calendar.read").IsSelected = true;
        account.GoogleCapabilities.Single(item => item.Id == "contacts.read").IsSelected = selected;
        await account.SaveGoogleCapabilitiesCommand!.ExecuteAsync(null);

        if (saved || selected)
        {
            Assert.Equal(0, service.GoogleSaves);
            var update = Assert.Single(service.VersionedUpdates);
            Assert.Equal(provider, update.Provider);
            Assert.Equal("account", update.AccountId);
            Assert.Contains("calendar.read", update.Capabilities);
            Assert.Equal(selected, update.Capabilities.Contains("contacts.read"));
        }
        else
        {
            Assert.Equal(1, service.GoogleSaves);
            Assert.Empty(service.VersionedUpdates);
        }
    }

    [Theory]
    [InlineData("google")]
    [InlineData("microsoft")]
    public async Task ProviderDefaults_PreserveAnotherAccountsDraftUntilCancelOrSavedPermissionsChange(string provider)
    {
        var response = new GoogleIntegrationAccountsResponse
        {
            Accounts = [
                new() { ProviderAccountId = "one", EnabledCapabilities = ["calendar.read", "calendar.write"], GrantedCapabilities = ["calendar.read", "calendar.write"] },
                new() { ProviderAccountId = "two", EnabledCapabilities = ["calendar.read", "calendar.write"], GrantedCapabilities = ["calendar.read", "calendar.write"] },
            ],
        };
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = provider, Enabled = true,
            Capabilities = [new() { Id = "calendar.read", Name = "Read calendar" }, new() { Id = "calendar.write", Name = "Change calendar" }],
        }]);

        if (provider == "google")
            service.GoogleAccounts = response;
        else
            service.MicrosoftAccounts = response;

        using var model = CreateIntegrationsViewModel(service);

        await model.LoadAsync();

        var accounts = Assert.Single(model.Integrations).Accounts;

        accounts[0].GoogleCapabilities.Single(item => item.Id == "calendar.write").IsSelected = false;

        await accounts[1].DefaultCalendarCommand!.ExecuteAsync(null);

        var refreshed = Assert.Single(model.Integrations).Accounts[0];
        var draft = refreshed.GoogleCapabilities.Single(item => item.Id == "calendar.write");

        Assert.False(draft.IsSelected);
        Assert.True(draft.HasUnsavedChanges);
        Assert.False(refreshed.DefaultCalendarCommand!.CanExecute(null));

        refreshed.CancelCapabilityChangesCommand!.Execute(null);

        Assert.True(draft.IsSelected);
        Assert.False(draft.HasUnsavedChanges);
        Assert.True(refreshed.DefaultCalendarCommand.CanExecute(null));

        refreshed.GoogleCapabilities.Single(item => item.Id == "calendar.read").IsSelected = false;
        response.Accounts[0].EnabledCapabilities = ["calendar.read"];
        await model.LoadAsync();

        var saved = Assert.Single(model.Integrations).Accounts[0];

        Assert.True(saved.GoogleCapabilities.Single(item => item.Id == "calendar.read").IsSelected);
        Assert.False(saved.GoogleCapabilities.Single(item => item.Id == "calendar.write").IsSelected);
        Assert.All(saved.GoogleCapabilities, item => Assert.False(item.HasUnsavedChanges));
    }

    [Theory]
    [InlineData("google", false)]
    [InlineData("google", true)]
    [InlineData("microsoft", false)]
    [InlineData("microsoft", true)]
    public async Task PermissionDraftSurvivesFailedRefreshButNotConfirmedAccountRemoval(string provider, bool topLevelFailure)
    {
        var response = new GoogleIntegrationAccountsResponse
        {
            Accounts = [new() { ProviderAccountId = "account", EnabledCapabilities = ["calendar.read", "calendar.write"], GrantedCapabilities = ["calendar.read", "calendar.write"] }],
        };
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = provider, Enabled = true, Capabilities = [new() { Id = "calendar.read" }, new() { Id = "calendar.write" }],
        }]);

        if (provider == "google")
            service.GoogleAccounts = response;
        else
            service.MicrosoftAccounts = response;

        using var model = CreateIntegrationsViewModel(service);

        await model.LoadAsync();

        Assert.Single(Assert.Single(model.Integrations).Accounts).GoogleCapabilities.Single(item => item.Id == "calendar.write").IsSelected = false;

        service.FailLoad = topLevelFailure;

        if (!topLevelFailure)
        {
            if (provider == "google")
                service.GoogleAccountsLoader = () => Task.FromException<GoogleIntegrationAccountsResponse>(new IOException("offline"));
            else
                service.MicrosoftAccountsLoader = () => Task.FromException<GoogleIntegrationAccountsResponse>(new IOException("offline"));
        }

        await model.LoadAsync();

        Assert.Empty(model.Integrations.SelectMany(item => item.Accounts));

        service.FailLoad = false;
        service.GoogleAccountsLoader = null;
        service.MicrosoftAccountsLoader = null;
        await model.LoadAsync();

        var restored = Assert.Single(Assert.Single(model.Integrations).Accounts);

        Assert.False(restored.GoogleCapabilities.Single(item => item.Id == "calendar.write").IsSelected);
        Assert.Contains(restored.GoogleCapabilities, item => item.HasUnsavedChanges);

        var removed = Assert.Single(response.Accounts);

        response.Accounts.Clear();
        await model.LoadAsync();
        response.Accounts.Add(removed);
        await model.LoadAsync();

        var reconnected = Assert.Single(Assert.Single(model.Integrations).Accounts);

        Assert.True(reconnected.GoogleCapabilities.Single(item => item.Id == "calendar.write").IsSelected);
        Assert.All(reconnected.GoogleCapabilities, item => Assert.False(item.HasUnsavedChanges));
    }

    [Theory]
    [InlineData("google", false)]
    [InlineData("google", true)]
    [InlineData("microsoft", false)]
    [InlineData("microsoft", true)]
    public async Task ReconnectReloadsSavedPermissionsBeforeConsentEvenWithoutACallback(string provider, bool startFails)
    {
        var response = new GoogleIntegrationAccountsResponse
        {
            Accounts = [new() { ProviderAccountId = "account", EnabledCapabilities = ["calendar.read", "calendar.write"], GrantedCapabilities = ["calendar.read", "calendar.write"] }],
        };
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = provider, Enabled = true, Capabilities = [new() { Id = "calendar.read" }, new() { Id = "calendar.write" }],
        }]);

        if (provider == "google")
            service.GoogleAccounts = response;
        else
            service.MicrosoftAccounts = response;

        service.GoogleAccountUpdater = (_, enabled) =>
        {
            response.Accounts[0].EnabledCapabilities = enabled.ToArray();

            return Task.CompletedTask;
        };
        service.GoogleStarter = (_, _) => startFails ? Task.FromException<string>(new IOException("consent unavailable")) : Task.FromResult("https://provider.example/consent");

        using var model = CreateIntegrationsViewModel(service);

        await model.LoadAsync();

        var original = Assert.Single(Assert.Single(model.Integrations).Accounts);

        original.GoogleCapabilities.Single(item => item.Id == "calendar.write").IsSelected = false;

        await original.ReconnectGoogleCommand!.ExecuteAsync(null);

        var reloaded = Assert.Single(Assert.Single(model.Integrations).Accounts);
        var write = reloaded.GoogleCapabilities.Single(item => item.Id == "calendar.write");

        Assert.False(write.IsSelected);
        Assert.False(write.HasUnsavedChanges);
        Assert.Contains("Saved access: Off", write.StatusText);

        write.IsSelected = true;
        reloaded.CancelCapabilityChangesCommand!.Execute(null);

        Assert.False(write.IsSelected);

        await reloaded.SaveGoogleCapabilitiesCommand!.ExecuteAsync(null);

        Assert.DoesNotContain("calendar.write", response.Accounts[0].EnabledCapabilities);
    }

    [Theory]
    [InlineData("google", false)]
    [InlineData("google", true)]
    [InlineData("microsoft", false)]
    [InlineData("microsoft", true)]
    public async Task FailedTopLevelRefreshRetainsTheLatestEditOrCancel(string provider, bool cancel)
    {
        var response = new GoogleIntegrationAccountsResponse
        {
            Accounts = [new() { ProviderAccountId = "account", EnabledCapabilities = ["calendar.read", "calendar.write"], GrantedCapabilities = ["calendar.read", "calendar.write"] }],
        };
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = provider, Enabled = true, Capabilities = [new() { Id = "calendar.read" }, new() { Id = "calendar.write" }],
        }]);

        if (provider == "google")
            service.GoogleAccounts = response;
        else
            service.MicrosoftAccounts = response;

        using var model = CreateIntegrationsViewModel(service);

        await model.LoadAsync();

        var account = Assert.Single(Assert.Single(model.Integrations).Accounts);
        var read = account.GoogleCapabilities.Single(item => item.Id == "calendar.read");
        var write = account.GoogleCapabilities.Single(item => item.Id == "calendar.write");

        write.IsSelected = false;

        var pending = new TaskCompletionSource<IntegrationsResponse>(TaskCreationOptions.RunContinuationsAsynchronously);

        service.AvailableLoader = () => pending.Task;

        var refresh = model.LoadAsync();

        Assert.True(model.IsLoading);

        if (cancel)
            account.CancelCapabilityChangesCommand!.Execute(null);
        else
            read.IsSelected = false;

        pending.SetException(new IOException("offline"));
        await refresh;

        Assert.Empty(model.Integrations);

        service.AvailableLoader = null;
        await model.LoadAsync();

        var restored = Assert.Single(Assert.Single(model.Integrations).Accounts);

        Assert.All(restored.GoogleCapabilities, permission => Assert.Equal(cancel, permission.IsSelected));
        Assert.Equal(!cancel, restored.GoogleCapabilities.Any(permission => permission.HasUnsavedChanges));
    }

    [Theory]
    [InlineData("google", false)]
    [InlineData("google", true)]
    [InlineData("microsoft", false)]
    [InlineData("microsoft", true)]
    public async Task ReplacementPageWaitsForFreshPermissionsAfterAnotherPagesSave(string providerKey, bool refreshFails)
    {
        var response = new GoogleIntegrationAccountsResponse
        {
            Accounts = [new() { ProviderAccountId = "account", EnabledCapabilities = ["calendar.read", "calendar.write"], GrantedCapabilities = ["calendar.read", "calendar.write"] }],
        };
        var releaseSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = new TaskCompletionSource<GoogleIntegrationAccountsResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var saved = false;
        var refreshStarted = false;
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = providerKey, Enabled = true, Capabilities = [new() { Id = "calendar.read" }, new() { Id = "calendar.write" }],
        }])
        {
            GoogleAccountUpdater = async (_, enabled) =>
            {
                await releaseSave.Task;
                response.Accounts[0].EnabledCapabilities = enabled.ToArray();
                saved = true;
            },
        };
        Task<GoogleIntegrationAccountsResponse> LoadAccounts()
        {
            if (!saved)
                return Task.FromResult(response);

            refreshStarted = true;
            return refresh.Task;
        }

        service.GoogleAccountsLoader = LoadAccounts;
        service.MicrosoftAccountsLoader = LoadAccounts;
        var coordinator = new IntegrationPermissionWrites();
        using var originalPage = CreateIntegrationsViewModel(service, permissionWrites: coordinator);
        using var replacementPage = CreateIntegrationsViewModel(service, permissionWrites: coordinator);

        await originalPage.LoadAsync();

        var original = Assert.Single(Assert.Single(originalPage.Integrations).Accounts);
        original.GoogleCapabilities.Single(item => item.Id == "calendar.write").IsSelected = false;
        var save = original.SaveGoogleCapabilitiesCommand!.ExecuteAsync(null);

        await replacementPage.LoadAsync();

        var stale = Assert.Single(Assert.Single(replacementPage.Integrations).Accounts);
        Assert.True(stale.GoogleCapabilities.Single(item => item.Id == "calendar.write").IsSelected);

        originalPage.Dispose();
        releaseSave.SetResult();
        await save;

        Assert.True(refreshStarted);
        Assert.True(stale.IsPermissionWritePending);
        Assert.False(stale.CanEditGoogleCapabilities);
        Assert.False(stale.SaveGoogleCapabilitiesCommand!.CanExecute(null));
        Assert.False(stale.ReconnectGoogleCommand!.CanExecute(null));

        await stale.SaveGoogleCapabilitiesCommand.ExecuteAsync(null);
        await stale.ReconnectGoogleCommand.ExecuteAsync(null);

        Assert.Equal(1, service.GoogleSaves);
        Assert.Equal(0, service.GoogleStarts);

        var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        replacementPage.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(replacementPage.IsLoading) && !replacementPage.IsLoading)
                refreshed.TrySetResult();
        };

        if (refreshFails)
            refresh.SetException(new IOException("offline"));
        else
            refresh.SetResult(response);

        await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var provider = Assert.Single(replacementPage.Integrations);
        if (refreshFails)
        {
            Assert.True(provider.HasAccountLoadError);
            Assert.Empty(provider.Accounts);
            Assert.True(stale.IsPermissionWritePending);

            service.GoogleAccountsLoader = () => Task.FromResult(response);
            service.MicrosoftAccountsLoader = () => Task.FromResult(response);
            await provider.RetryAccountsCommand!.ExecuteAsync(null);
        }

        var canonical = Assert.Single(Assert.Single(replacementPage.Integrations).Accounts);
        Assert.False(canonical.IsPermissionWritePending);
        Assert.False(canonical.GoogleCapabilities.Single(item => item.Id == "calendar.write").IsSelected);
        Assert.False(canonical.GoogleCapabilities.Single(item => item.Id == "calendar.write").HasUnsavedChanges);

        await canonical.SaveGoogleCapabilitiesCommand!.ExecuteAsync(null);

        Assert.DoesNotContain("calendar.write", response.Accounts[0].EnabledCapabilities);
    }

    [Theory]
    [InlineData("google", false)]
    [InlineData("google", true)]
    [InlineData("microsoft", false)]
    [InlineData("microsoft", true)]
    public async Task LeavingSettingsDuringConsentStartupDoesNotLaunchTheBrowser(string providerKey, bool reconnect)
    {
        var response = new GoogleIntegrationAccountsResponse
        {
            Accounts = [new() { ProviderAccountId = "account", EnabledCapabilities = ["calendar.read"], GrantedCapabilities = ["calendar.read"] }],
        };
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = providerKey, Enabled = true, Capabilities = [new() { Id = "calendar.read" }],
        }])
        {
            GoogleAccounts = response,
            MicrosoftAccounts = response,
            GoogleStarter = (_, _) => pending.Task,
        };
        var launcher = new NullUriLauncher();
        var coordinator = new IntegrationPermissionWrites();
        using var model = CreateIntegrationsViewModel(service, launcher, coordinator);

        await model.LoadAsync();

        var provider = Assert.Single(model.Integrations);
        Assert.Single(provider.GoogleCapabilities).IsSelected = true;
        var command = reconnect
            ? Assert.Single(provider.Accounts).ReconnectGoogleCommand!
            : provider.ConnectNewAccountCommand!;
        var startup = command.ExecuteAsync(null);

        Assert.Equal(1, service.GoogleStarts);
        Assert.False(startup.IsCompleted);

        model.Dispose();
        pending.SetResult("https://provider.example/consent");
        await startup;

        Assert.Empty(launcher.Uris);
        Assert.False(coordinator.IsPending(providerKey, "account"));

        await command.ExecuteAsync(null);

        Assert.Equal(1, service.GoogleStarts);
        Assert.Empty(launcher.Uris);
    }

    [Fact]
    public async Task IntegrationsSettings_FailureShowsInlineError()
    {
        using var viewModel = CreateIntegrationsViewModel(new FakeIntegrationsService(fail: true));

        await viewModel.LoadAsync();

        Assert.True(viewModel.HasError);
        Assert.Empty(viewModel.Integrations);
        Assert.False(viewModel.IsLoading);
    }

    [Theory]
    [InlineData("google", false, false)]
    [InlineData("google", true, false)]
    [InlineData("microsoft", false, false)]
    [InlineData("microsoft", true, false)]
    [InlineData("google", false, true)]
    [InlineData("google", true, true)]
    [InlineData("microsoft", false, true)]
    [InlineData("microsoft", true, true)]
    public async Task PermissionWritesExcludeOverlapAcrossSaveReconnectAndViewReplacement(string provider, bool reconnectFirst, bool replacePage)
    {
        var response = new GoogleIntegrationAccountsResponse
        {
            Accounts = [new() { ProviderAccountId = "account", EnabledCapabilities = ["calendar.read", "calendar.write"], GrantedCapabilities = ["calendar.read", "calendar.write"] }],
        };
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = provider, Enabled = true, Capabilities = [new() { Id = "calendar.read" }, new() { Id = "calendar.write" }],
        }]);

        if (provider == "google")
            service.GoogleAccounts = response;
        else
            service.MicrosoftAccounts = response;

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;

        service.GoogleStarter = (_, _) => Task.FromResult("https://provider.example/consent");
        service.GoogleAccountUpdater = async (_, capabilities) =>
        {
            if (++writes == 1)
                await release.Task;

            response.Accounts[0].EnabledCapabilities = capabilities.ToArray();
        };

        var coordinator = new IntegrationPermissionWrites();
        using var model = CreateIntegrationsViewModel(service, permissionWrites: coordinator);
        using var nextPage = CreateIntegrationsViewModel(service, permissionWrites: coordinator);

        await model.LoadAsync();

        var original = Assert.Single(Assert.Single(model.Integrations).Accounts);
        var first = reconnectFirst ? original.ReconnectGoogleCommand! : original.SaveGoogleCapabilitiesCommand!;
        var pending = first.ExecuteAsync(null);

        Assert.True(original.IsPermissionWritePending);
        Assert.False(original.CanEditGoogleCapabilities);

        original.GoogleCapabilities.Single(item => item.Id == "calendar.write").IsSelected = false;

        Assert.False(original.SaveGoogleCapabilitiesCommand!.CanExecute(null));
        Assert.False(original.ReconnectGoogleCommand!.CanExecute(null));

        await (reconnectFirst ? original.SaveGoogleCapabilitiesCommand : original.ReconnectGoogleCommand).ExecuteAsync(null);

        Assert.Equal(1, writes);

        var currentPage = replacePage ? nextPage : model;

        if (replacePage)
            model.Dispose();

        await currentPage.LoadAsync();

        var replacement = Assert.Single(Assert.Single(currentPage.Integrations).Accounts);

        Assert.True(replacement.IsPermissionWritePending);
        Assert.False(replacement.CanEditGoogleCapabilities);
        Assert.False(replacement.SaveGoogleCapabilitiesCommand!.CanExecute(null));
        Assert.False(replacement.ReconnectGoogleCommand!.CanExecute(null));

        await replacement.SaveGoogleCapabilitiesCommand.ExecuteAsync(null);

        Assert.Equal(1, writes);

        release.SetResult();
        await pending;

        var ready = Assert.Single(Assert.Single(currentPage.Integrations).Accounts);

        Assert.False(ready.IsPermissionWritePending);
        Assert.True(ready.CanEditGoogleCapabilities);
        Assert.True(ready.SaveGoogleCapabilitiesCommand!.CanExecute(null));
        Assert.True(ready.ReconnectGoogleCommand!.CanExecute(null));

        ready.GoogleCapabilities.Single(item => item.Id == "calendar.write").IsSelected = false;
        await (reconnectFirst ? ready.SaveGoogleCapabilitiesCommand : ready.ReconnectGoogleCommand).ExecuteAsync(null);

        Assert.Equal(2, writes);
        Assert.DoesNotContain("calendar.write", response.Accounts[0].EnabledCapabilities);
        Assert.Equal(replacePage && reconnectFirst ? 0 : 1, service.GoogleStarts);
    }

    [Fact]
    public void AutomaticSpeechPreference_IsNoLongerPartOfDesktopDefaults()
    {
        Assert.DoesNotContain("SpeechEnabled", UserSettings.Defaults.Keys);
    }

    [Fact]
    public void ChatSettingsFactory_OnlyPopulatesEnabledGaiaOverrides()
    {
        var settings = new TestSettings(new Dictionary<string, object?>
        {
            [UserSettings.MaxTokens] = 4000,
            [UserSettings.Temperature] = 0.4,
            [UserSettings.TopP] = 0.8,
            [UserSettings.FrequencyPenalty] = 0.2,
            [UserSettings.PresencePenalty] = 0.3,
            [UserSettings.ReasoningEffort] = "high",
        });
        var factory = new ChatSettingsFactory(settings);

        var backendDefaults = factory.CreateChatSettings();

        Assert.False(backendDefaults.HasOverrides);
        Assert.Null(backendDefaults.MaxTokens);
        Assert.Null(backendDefaults.Temperature);
        Assert.Null(backendDefaults.TopP);
        Assert.Null(backendDefaults.FrequencyPenalty);
        Assert.Null(backendDefaults.PresencePenalty);
        Assert.Null(backendDefaults.ReasoningEffort);

        settings.Set(UserSettings.OverrideTopP, true);
        settings.Set(UserSettings.OverrideReasoningEffort, true);

        var overrides = factory.CreateChatSettings();
        var json = System.Text.Json.JsonSerializer.Serialize(overrides, GaiaJson.Options);

        Assert.True(overrides.HasOverrides);
        Assert.Equal(0.8, overrides.TopP);
        Assert.Equal("high", overrides.ReasoningEffort);
        Assert.Contains("\"topP\":0.8", json, StringComparison.Ordinal);
        Assert.Contains("\"reasoningEffort\":\"high\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("maxTokens", json, StringComparison.Ordinal);
        Assert.DoesNotContain("temperature", json, StringComparison.Ordinal);
    }

    [Fact]
    public void IntegrationOverviewIncludesManagementForTheSelectedWebsite()
    {
        using var connected = CreateIntegrationsViewModel(new FakeIntegrationsService { SupportsMcpManagement = true });
        using var unconfigured = CreateIntegrationsViewModel(new FakeIntegrationsService());
        Assert.True(connected.ShowMcpManagement);
        Assert.False(unconfigured.ShowMcpManagement);
    }

    private static IntegrationsSettingsPageViewModel CreateIntegrationsViewModel(
        IIntegrationsService integrationsService,
        IUriLauncherService? launcher = null,
        IntegrationPermissionWrites? permissionWrites = null,
        IntegrationSession? session = null)
    {
        session ??= new IntegrationSession();

        return new IntegrationsSettingsPageViewModel(
            integrationsService,
            new ImmediateDispatcher(),
            launcher ?? new NullUriLauncher(),
            new NullLogger(),
            new RecordingNotificationService(),
            new NullGithubInstallationsDialogService(),
            new EventAggregator(),
            permissionWrites ?? new IntegrationPermissionWrites(),
            session,
            session);
    }

    private static RealtimeProviderInfoDto CreateRealtimeProvider(
        string name,
        bool enabled,
        string defaultVoice,
        params string[] voices)
    {
        return new RealtimeProviderInfoDto
        {
            Name = name,
            Enabled = enabled,
            DefaultModel = $"{name}-model",
            DefaultVoice = defaultVoice,
            Voices = voices.Select(voice => new RealtimeVoiceInfoDto
            {
                Id = voice,
                DisplayName = voice,
            }).ToList(),
        };
    }

    [Fact]
    public async Task GoogleReconnect_SavesExactSelectionBeforeConsentAndKeepsDisabledAccessAfterReload()
    {
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = "google", Enabled = true,
            Capabilities = [new() { Id = "gmail.read" }, new() { Id = "gmail.send" }, new() { Id = "drive.read" }]
        }])
        {
            GoogleAccounts = new() { Accounts = [new() { ProviderAccountId = "a", GrantedCapabilities = ["gmail.read", "gmail.send"], EnabledCapabilities = ["gmail.read", "gmail.send"] }] }
        };
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = new List<string>();
        string[] expectedSelection = ["gmail.read", "drive.read"];
        string[] expectedSave = ["save"];
        string[] expectedEvents = ["save", "consent"];

        service.GoogleAccountUpdater = async (id, selected) =>
        {
            Assert.Equal("a", id);
            Assert.Equal(expectedSelection, selected);

            events.Add("save");
            await saved.Task;
            service.GoogleAccounts.Accounts[0].EnabledCapabilities = selected.ToArray();
        };
        service.GoogleStarter = (selected, id) =>
        {
            events.Add("consent");

            Assert.Equal("a", id);
            Assert.Equal(expectedSelection, selected);
            Assert.DoesNotContain("gmail.send", service.GoogleAccounts.Accounts[0].EnabledCapabilities);

            return Task.FromResult("https://accounts.google.com/authorize");
        };

        var launcher = new NullUriLauncher();
        using var model = CreateIntegrationsViewModel(service, launcher);

        await model.LoadAsync();

        var account = Assert.Single(Assert.Single(model.Integrations).Accounts);

        account.GoogleCapabilities.Single(item => item.Id == "gmail.send").IsSelected = false;
        account.GoogleCapabilities.Single(item => item.Id == "drive.read").IsSelected = true;

        var reconnect = account.ReconnectGoogleCommand!.ExecuteAsync(null);

        Assert.Equal(expectedSave, events);
        Assert.Empty(launcher.Uris);
        // A later checkbox edit must not change the already submitted consent snapshot.
        account.GoogleCapabilities.Single(item => item.Id == "gmail.send").IsSelected = true;
        saved.SetResult();
        await reconnect;

        Assert.Equal(expectedEvents, events);
        Assert.Single(launcher.Uris);

        service.GoogleAccounts.Accounts[0].GrantedCapabilities = ["gmail.read", "gmail.send", "drive.read"];
        await model.LoadAsync();

        var reloaded = Assert.Single(Assert.Single(model.Integrations).Accounts);

        Assert.False(reloaded.GoogleCapabilities.Single(item => item.Id == "gmail.send").IsSelected);
        Assert.True(reloaded.GoogleCapabilities.Single(item => item.Id == "drive.read").IsSelected);
    }

    [Fact]
    public async Task GoogleReconnect_SaveFailureDoesNotStartConsentOrOpenBrowser()
    {
        var service = new FakeIntegrationsService(available: [new Integration
        {
            Provider = "google", Enabled = true, Capabilities = [new() { Id = "drive.read" }]
        }])
        {
            GoogleAccounts = new() { Accounts = [new() { ProviderAccountId = "a", EnabledCapabilities = ["drive.read"] }] },
            GoogleAccountUpdater = (_, _) => Task.FromException(new InvalidOperationException("Save failed")),
            GoogleStarter = (_, _) => throw new InvalidOperationException("Consent must not start")
        };
        var launcher = new NullUriLauncher();
        using var model = CreateIntegrationsViewModel(service, launcher);

        await model.LoadAsync();

        await Assert.Single(Assert.Single(model.Integrations).Accounts).ReconnectGoogleCommand!.ExecuteAsync(null);

        Assert.Equal(1, service.GoogleSaves);
        Assert.Equal(0, service.GoogleStarts);
        Assert.Empty(launcher.Uris);
    }

    [Fact]
    public async Task GoogleDisconnectFailure_ReloadsDisabledPendingAccountAndAllowsRetry()
    {
        var service = new FakeIntegrationsService(available: [new Integration { Provider = "google", Enabled = true }])
        {
            GoogleAccounts = new() { Accounts = [new() { ProviderAccountId = "a", GrantedCapabilities = ["drive.read"], EnabledCapabilities = ["drive.read"] }] },
            FailGoogleDisconnect = true
        };
        using var model = CreateIntegrationsViewModel(service);

        await model.LoadAsync();

        await model.DisconnectAccountAsync(Assert.Single(Assert.Single(model.Integrations).Accounts));

        var pending = Assert.Single(Assert.Single(model.Integrations).Accounts);

        Assert.Contains("Retry Disconnect", pending.GoogleStatus);
        Assert.Equal("Retry Disconnect", pending.DisconnectLabel);
        Assert.False(pending.ReconnectGoogleCommand!.CanExecute(null));
        Assert.False(pending.SaveGoogleCapabilitiesCommand!.CanExecute(null));
        Assert.True(pending.CanDisconnect);
        Assert.Empty(pending.GoogleCapabilities);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoogleLoads_IgnoreSupersededPreDisconnectResultsAndErrors(bool firstFails)
    {
        var firstResponse = new TaskCompletionSource<GoogleIntegrationAccountsResponse>();
        var calls = 0;
        var service = new FakeIntegrationsService(available: [new Integration { Provider = "google", Enabled = true }])
        {
            GoogleAccountsLoader = () => ++calls == 1 ? firstResponse.Task : Task.FromResult(new GoogleIntegrationAccountsResponse
            {
                Accounts = [new() { ProviderAccountId = "a", RevocationPending = true }]
            })
        };
        using var model = CreateIntegrationsViewModel(service);
        var oldLoad = model.LoadAsync();

        await model.LoadAsync();

        if (firstFails)
            firstResponse.SetException(new InvalidOperationException("stale failure"));
        else
            firstResponse.SetResult(new()
            {
                Accounts = [new() { ProviderAccountId = "a", EnabledCapabilities = ["drive.read"], GrantedCapabilities = ["drive.read"] }]
            });

        await oldLoad;

        var account = Assert.Single(Assert.Single(model.Integrations).Accounts);

        Assert.Equal("Retry Disconnect", account.DisconnectLabel);
        Assert.False(account.CanReconnectGoogle);
        Assert.False(account.SaveGoogleCapabilitiesCommand!.CanExecute(null));
        Assert.False(model.IsLoading);
        Assert.False(model.HasError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoogleAccounts_RemainVisibleForDisconnectWhenProviderDisabledOrOmitted(bool omitProvider)
    {
        var service = new FakeIntegrationsService(
            available: omitProvider ? [] : [new Integration { Provider = "google", Enabled = false }],
            connected: [new Integration { Provider = "google", AccountId = "a" }])
        {
            GoogleAccounts = new() { Accounts = [new() { ProviderAccountId = "a", RevocationPending = true }] }
        };
        using var model = CreateIntegrationsViewModel(service);

        await model.LoadAsync();

        var provider = Assert.Single(model.Integrations);
        var account = Assert.Single(provider.Accounts);

        Assert.Equal("Retry Disconnect", account.DisconnectLabel);
        Assert.True(account.CanDisconnect);
        Assert.False(provider.ConnectNewAccountCommand!.CanExecute(null));
        Assert.False(account.CanReconnectGoogle);
        Assert.False(account.SaveGoogleCapabilitiesCommand!.CanExecute(null));
    }

    [Fact]
    public async Task GoogleLookupFailure_PreservesOtherProvidersAndShowsRetryInsteadOfEmptyGoogleAccounts()
    {
        var service = new FakeIntegrationsService(
            available: [new Integration { Provider = "google", Enabled = true, Capabilities = [new() { Id = "gmail.read", Name = "Read Gmail" }] }, new Integration { Provider = "spotify", Enabled = true }],
            connected: [new Integration { Provider = "spotify", AccountId = "music" }])
        {
            GoogleAccountsLoader = () => Task.FromException<GoogleIntegrationAccountsResponse>(new InvalidOperationException("Google unavailable"))
        };
        using var model = CreateIntegrationsViewModel(service);

        await model.LoadAsync();

        var google = model.Integrations.Single(provider => provider.IsGoogle);
        var spotify = model.Integrations.Single(provider => provider.ProviderKey == "spotify");

        Assert.True(Assert.Single(spotify.Accounts).CanDisconnect);
        Assert.Equal(1, model.ConnectedAccountCount);
        Assert.False(model.HasError);
        Assert.True(google.HasAccountLoadError);
        Assert.False(google.HasNoAccounts);
        Assert.Equal("Status unavailable", google.AccountsCountLabel);
        Assert.Single(google.GoogleCapabilities).IsSelected = true;
        Assert.False(google.ConnectNewAccountCommand!.CanExecute(null));
        Assert.Empty(google.Accounts);

        service.GoogleAccountsLoader = () => Task.FromResult(new GoogleIntegrationAccountsResponse());
        await google.RetryAccountsCommand!.ExecuteAsync(null);
        google = model.Integrations.Single(provider => provider.IsGoogle);

        Assert.False(google.HasAccountLoadError);
        Assert.True(google.HasNoAccounts);
        Assert.False(google.ConnectNewAccountCommand!.CanExecute(null));
        Assert.Single(google.GoogleCapabilities).IsSelected = true;
        Assert.True(google.ConnectNewAccountCommand!.CanExecute(null));
    }

    private static ToolsResponse CreateToolsResponse()
    {
        return new ToolsResponse
        {
            TotalResults = 2,
            Tools =
            [
                new ToolInfo
                {
                    Id = "github",
                    Provider = "github",
                    Description = "GitHub tool",
                    Functions =
                    [
                        new FunctionToolSchema
                        {
                            Name = "get_repo_issues",
                            Description = "Get repository issues",
                        },
                    ],
                },
                new ToolInfo
                {
                    Id = "weather",
                    Provider = "weather",
                    Description = "Weather tool",
                    Functions =
                    [
                        new FunctionToolSchema
                        {
                            Name = "get_weather",
                            Description = "Get current weather",
                        },
                    ],
                },
            ],
        };
    }

    private sealed class FakeToolService(ToolsResponse? response) : IToolService
    {
        public Task<ToolsResponse?> ListToolsAsync() => Task.FromResult(response);

        public Task<int> GetToolCountAsync() => Task.FromResult(response?.TotalResults ?? 0);
    }

    private sealed class FakeIntegrationsService : IIntegrationsService
    {
        public bool SupportsMcpManagement { get; init; }

        public Func<IReadOnlyCollection<string>, string?, Task<string>>? GoogleStarter { get; set; }
        public Func<string, IReadOnlyCollection<string>, Task>? GoogleAccountUpdater { get; set; }
        public int GoogleStarts { get; private set; }
        public int GoogleSaves { get; private set; }
        public List<(string Provider, string AccountId, IReadOnlyCollection<string> Capabilities)> VersionedUpdates { get; } = [];

        public Task UpdateProviderCapabilitiesV2Async(string provider, string accountId, IReadOnlyCollection<string> capabilities)
        {
            VersionedUpdates.Add((provider, accountId, capabilities));
            return Task.CompletedTask;
        }

        public Task<string> StartGoogleIntegrationAsync(IReadOnlyCollection<string> capabilities, string? accountId = null)
        {
            GoogleStarts++;

            return GoogleStarter?.Invoke(capabilities, accountId) ?? throw new NotSupportedException();
        }

        public Task<GoogleIntegrationTransaction?> CompleteGoogleCallbackAsync(Uri callback) => Task.FromResult<GoogleIntegrationTransaction?>(null);

        public GoogleIntegrationAccountsResponse GoogleAccounts { get; set; } = new();
        public GoogleIntegrationAccountsResponse MicrosoftAccounts { get; set; } = new();
        public Func<Task<GoogleIntegrationAccountsResponse>>? GoogleAccountsLoader { get; set; }
        public Func<Task<GoogleIntegrationAccountsResponse>>? MicrosoftAccountsLoader { get; set; }

        public Task<GoogleIntegrationAccountsResponse> GetGoogleAccountsAsync() => GoogleAccountsLoader?.Invoke() ?? Task.FromResult(GoogleAccounts);

        public Task<GoogleIntegrationAccountsResponse> GetProviderAccountsAsync(string provider)
            => provider == "google" ? GetGoogleAccountsAsync() : MicrosoftAccountsLoader?.Invoke() ?? Task.FromResult(MicrosoftAccounts);

        public Task<string> StartProviderIntegrationAsync(string provider, IReadOnlyCollection<string> capabilities, string? accountId = null)
            => StartGoogleIntegrationAsync(capabilities, accountId);

        public Task UpdateProviderAccountAsync(string provider, string accountId, IReadOnlyCollection<string> capabilities)
            => UpdateGoogleAccountAsync(accountId, capabilities);

        public Task SetProviderDefaultAsync(string provider, string service, string accountId)
        {
            (provider == "google" ? GoogleAccounts : MicrosoftAccounts).Defaults[service] = accountId;

            return Task.CompletedTask;
        }

        public Task UpdateGoogleAccountAsync(string accountId, IReadOnlyCollection<string> enabledCapabilities)
        {
            GoogleSaves++;

            return GoogleAccountUpdater?.Invoke(accountId, enabledCapabilities) ?? Task.CompletedTask;
        }

        public Task SetGoogleDefaultAsync(string service, string accountId) => Task.CompletedTask;

        public bool FailGoogleDisconnect { get; set; }

        public Func<string, string, Task>? DisconnectProvider { get; set; }

        public Task DisconnectProviderAccountAsync(string provider, string accountId)
            => DisconnectProvider?.Invoke(provider, accountId) ?? DisconnectGoogleAccountAsync(accountId);

        public Task DisconnectGoogleAccountAsync(string accountId)
        {
            if (!FailGoogleDisconnect)
                return Task.CompletedTask;

            var account = GoogleAccounts.Accounts.Single(account => account.ProviderAccountId == accountId);

            account.EnabledCapabilities = [];
            account.RevocationPending = true;

            return Task.FromException(new InvalidOperationException("revocation unavailable"));
        }

        private readonly IReadOnlyList<Integration> _available;
        private readonly IReadOnlyList<Integration> _connected;
        private readonly bool _fail;
        public bool FailLoad { get; set; }
        public Func<Task<IntegrationsResponse>>? AvailableLoader { get; set; }

        public FakeIntegrationsService(
            IReadOnlyList<Integration>? available = null,
            IReadOnlyList<Integration>? connected = null,
            bool fail = false)
        {
            _available = available ?? [];
            _connected = connected ?? [];
            _fail = fail;
        }

        public Task<IntegrationsResponse> GetAvailableIntegrationsAsync() =>
            AvailableLoader?.Invoke() ?? (_fail || FailLoad
                ? Task.FromException<IntegrationsResponse>(new InvalidOperationException("unavailable"))
                : Task.FromResult(new IntegrationsResponse { Integrations = _available.ToList() }));

        public Task<IntegrationsResponse> GetUserConnectedIntegrationsAsync() =>
            _fail || FailLoad
                ? Task.FromException<IntegrationsResponse>(new InvalidOperationException("unavailable"))
                : Task.FromResult(new IntegrationsResponse { Integrations = _connected.ToList() });

        public Task<string> GetIntegrationAuthUrlAsync(string provider, string accountUsername) =>
            Task.FromResult("https://example.test/connect");

        public Task DisconnectIntegration(string provider, string accountUsername) => Task.CompletedTask;

        public Task SetPrimaryIntegrationAsync(string provider, string accountId) => Task.CompletedTask;

        public Task<string> GetAppInstallAuthUrlAsync(string provider) =>
            Task.FromResult("https://example.test/install");

        public Task<string> GetGithubAppOAuthAuthUrlAsync() =>
            Task.FromResult("https://example.test/discovery");

        public Task<IReadOnlyList<GithubAppInstallation>> GetGithubAppInstallationsAsync() =>
            Task.FromResult<IReadOnlyList<GithubAppInstallation>>([]);

        public Task LinkGithubAppInstallationAsync(string installationId, string accountLogin, string? accountType) =>
            Task.CompletedTask;
    }

    private sealed class TestSettings(Dictionary<string, object?> values) : IUserSettingsService
    {
        public event EventHandler<string>? SettingChanged;

        public void Set<T>(string settingKey, T value)
        {
            values[settingKey] = value;
            SettingChanged?.Invoke(this, settingKey);
        }

        public T? Get<T>(string settingKey) =>
            values.TryGetValue(settingKey, out var value) && value is T typed ? typed : default;

        public T Get<T>(string settingKey, T defaultOverride) => Get<T>(settingKey) ?? defaultOverride;

        public T? GetAndDeserialize<T>(string settingKey, JsonSerializerSettings jsonSerializerSettings) => default;

        public void SetAndSerialize<T>(string settingKey, T value, JsonSerializerSettings jsonSerializerSettings) =>
            Set(settingKey, value);
    }

    private sealed class ImmediateDispatcher : IDispatcherService
    {
        public Task RunOnUIThreadAsync(Action action)
        {
            action();

            return Task.CompletedTask;
        }
    }

    private sealed class NullNavigationService : INavigationService
    {
        public object? MainFrame { get; set; }

        public void NavigateTo(Type type)
        {
        }

        public void NavigateTo(Type type, object? parameter)
        {
        }

        public void NavigateTo(NavigationPageKeys pageKey)
        {
        }

        public void NavigateTo(NavigationPageKeys pageKey, object? parameter)
        {
        }

        public void NavigateToDefaultView()
        {
        }

        public void NavigateToSettings()
        {
        }

        public void NavigateBack()
        {
        }
    }

    private sealed class NullUriLauncher : IUriLauncherService
    {
        public List<string> Uris { get; } = [];

        public Task LaunchUriAsync(string uri)
        {
            Uris.Add(uri);

            return Task.CompletedTask;
        }
    }

    private sealed class NullGithubInstallationsDialogService : IGithubInstallationsDialogService
    {
        public Task<GithubAppInstallation?> PickInstallationAsync(
            IReadOnlyList<GithubAppInstallation> installations,
            ISet<string> linkedInstallationIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<GithubAppInstallation?>(null);
    }

    private sealed class RecordingNotificationService : IInAppNotificationService
    {
        public void Display(string message, int duration = 3000)
        {
        }
    }

    private sealed class NullLogger : ILoggerService
    {
        public void Debug(string message)
        {
        }

        public void Info(string message)
        {
        }

        public void Warn(string message)
        {
        }

        public void Error(string message)
        {
        }

        public void Error(Exception ex, string message)
        {
        }

        public void Fatal(string message)
        {
        }

        public void Fatal(Exception ex, string message)
        {
        }
    }
}
