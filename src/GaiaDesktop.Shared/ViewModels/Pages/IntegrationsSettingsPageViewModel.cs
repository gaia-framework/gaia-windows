using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Models.Integrations;
using Gaia.Sdk.Contracts.Models.Integrations;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Integrations;
using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.Pages
{
    public sealed class IntegrationsSettingsPageViewModel : ObservableObject, IDisposable
    {
        private readonly IIntegrationsService _integrationsService;
        private readonly IDispatcherService _dispatcherService;
        private readonly IUriLauncherService _uriLauncherService;
        private readonly ILoggerService _loggerService;
        private readonly IInAppNotificationService _notificationService;
        private readonly IGithubInstallationsDialogService _githubInstallationsDialogService;
        private readonly IEventAggregator _eventAggregator;
        private ObservableCollection<IntegrationProviderViewModel> _integrations = [];
        private string _errorMessage = string.Empty;
        private bool _isLoading;
        private int _connectedAccountCount;
        private bool _isDisposed;
        private long _loadGeneration;
        private long _permissionStateVersion;
        private sealed record PermissionChoiceSnapshot(bool Saved, bool Selected);
        private readonly Dictionary<(string Provider, string Account), Dictionary<string, PermissionChoiceSnapshot>> _permissionDrafts = [];
        private readonly IntegrationPermissionWrites _permissionWrites;
        private string? _detailProvider;

        public bool ShowMcpManagement => _integrationsService.SupportsMcpManagement && !IsProviderDetail;
        public bool IsProviderDetail => _detailProvider != null;
        public string PageTitle => _detailProvider == null ? "Integrations" : $"{(_detailProvider == "google" ? "Google" : "Microsoft")} integrations";
        public string BackLabel => IsProviderDetail ? "Back to integrations" : "Back to Settings";

        public void OpenProvider(IntegrationProviderViewModel provider)
        {
            if (!provider.IsManagedProvider || !Integrations.Contains(provider))
                return;

            _detailProvider = provider.ProviderKey;
            UpdateProviderNavigation();
        }

        public void ShowOverview()
        {
            _detailProvider = null;
            UpdateProviderNavigation();
        }

        private void UpdateProviderNavigation()
        {
            if (_detailProvider != null && !Integrations.Any(provider => provider.ProviderKey == _detailProvider))
                _detailProvider = null;

            foreach (var provider in Integrations)
            {
                provider.IsDetailOpen = provider.ProviderKey == _detailProvider;
                provider.IsVisibleInNavigation = _detailProvider == null || provider.IsDetailOpen;
            }

            OnPropertyChanged(nameof(IsProviderDetail));
            OnPropertyChanged(nameof(ShowMcpManagement));
            OnPropertyChanged(nameof(PageTitle));
            OnPropertyChanged(nameof(BackLabel));
        }

        public IntegrationsSettingsPageViewModel(
            IIntegrationsService integrationsService,
            IDispatcherService dispatcherService,
            IUriLauncherService uriLauncherService,
            ILoggerService loggerService,
            IInAppNotificationService notificationService,
            IGithubInstallationsDialogService githubInstallationsDialogService,
            IEventAggregator eventAggregator,
            IntegrationPermissionWrites permissionWrites)
        {
            _integrationsService = integrationsService ?? throw new ArgumentNullException(nameof(integrationsService));
            _dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));
            _uriLauncherService = uriLauncherService ?? throw new ArgumentNullException(nameof(uriLauncherService));
            _loggerService = loggerService ?? throw new ArgumentNullException(nameof(loggerService));
            _notificationService = notificationService ?? throw new ArgumentNullException(nameof(notificationService));
            _githubInstallationsDialogService = githubInstallationsDialogService ?? throw new ArgumentNullException(nameof(githubInstallationsDialogService));
            _eventAggregator = eventAggregator ?? throw new ArgumentNullException(nameof(eventAggregator));
            _permissionWrites = permissionWrites ?? throw new ArgumentNullException(nameof(permissionWrites));

            LoadCommand = new AsyncRelayCommand(LoadAsync);
            RetryCommand = LoadCommand;
            _eventAggregator.OAuthCallbackReceived += EventAggregator_OAuthCallbackReceived;
            _permissionWrites.Changed += PermissionWritesChanged;
        }

        public IAsyncRelayCommand LoadCommand { get; }

        public IAsyncRelayCommand RetryCommand { get; }

        public ObservableCollection<IntegrationProviderViewModel> Integrations
        {
            get => _integrations;
            private set
            {
                if (SetProperty(ref _integrations, value))
                {
                    OnPropertyChanged(nameof(IsEmpty));
                }
            }
        }

        public string ErrorMessage
        {
            get => _errorMessage;
            private set
            {
                if (SetProperty(ref _errorMessage, value))
                {
                    OnPropertyChanged(nameof(HasError));
                    OnPropertyChanged(nameof(IsEmpty));
                }
            }
        }

        public bool IsLoading
        {
            get => _isLoading;
            private set
            {
                if (SetProperty(ref _isLoading, value))
                {
                    OnPropertyChanged(nameof(IsEmpty));
                }
            }
        }

        public int ConnectedAccountCount
        {
            get => _connectedAccountCount;
            private set
            {
                if (SetProperty(ref _connectedAccountCount, value))
                {
                    OnPropertyChanged(nameof(ConnectedAccountCountText));
                }
            }
        }

        public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

        public bool IsEmpty => !IsLoading && !HasError && !_integrationsService.SupportsMcpManagement && Integrations.Count == 0;

        public string ConnectedAccountCountText => ConnectedAccountCount switch
        {
            0 => "No accounts connected",
            1 => "1 account connected",
            _ => $"{ConnectedAccountCount} accounts connected",
        };

        public async Task LoadAsync()
        {
            var generation = Interlocked.Increment(ref _loadGeneration);

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (generation != Volatile.Read(ref _loadGeneration) || _isDisposed)
                    return;

                CapturePermissionDrafts();
                IsLoading = true;
                ErrorMessage = string.Empty;
            });

            try
            {
                var availableTask = _integrationsService.GetAvailableIntegrationsAsync();
                var connectedTask = _integrationsService.GetUserConnectedIntegrationsAsync();

                await Task.WhenAll(availableTask, connectedTask);

                var available = (await availableTask).Integrations;
                var connected = (await connectedTask).Integrations;
                var googleAvailable = available.FirstOrDefault(item => item.Provider == "google");
                var hasGoogleConnections = connected.Any(item => item.Provider == "google");
                GoogleIntegrationAccountsResponse? google = null;
                var googleLoadError = string.Empty;

                if (googleAvailable?.Enabled == true || hasGoogleConnections)
                {
                    try
                    {
                        google = await _integrationsService.GetGoogleAccountsAsync();
                    }
                    catch (Exception ex)
                    {
                        _loggerService.Error(ex, "Failed to load Google integration accounts.");
                        googleLoadError = "Google account status could not be refreshed. Retry to load its current accounts and permissions.";
                    }
                }

                var microsoftAvailable = available.FirstOrDefault(item => item.Provider == "microsoft");
                var hasMicrosoftConnections = connected.Any(item => item.Provider == "microsoft");
                GoogleIntegrationAccountsResponse? microsoft = null;
                var microsoftLoadError = string.Empty;

                if (microsoftAvailable?.Enabled == true || hasMicrosoftConnections)
                {
                    try
                    {
                        microsoft = await _integrationsService.GetProviderAccountsAsync("microsoft");
                    }
                    catch (Exception ex)
                    {
                        _loggerService.Error(ex, "Failed to load Microsoft accounts.");
                        microsoftLoadError = "Microsoft account status could not be refreshed. Retry to load current permissions.";
                    }
                }

                var connectedByProvider = connected
                    .GroupBy(item => item.Provider, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

                var providers = available
                    .Where(integration => integration.Enabled || integration.Provider == "google" && hasGoogleConnections || integration.Provider == "microsoft" && hasMicrosoftConnections)
                    .OrderBy(integration => IntegrationProviderCatalog.Get(integration.Provider).DisplayName, StringComparer.CurrentCultureIgnoreCase)
                    .Select(integration => BuildProvider(integration, connectedByProvider))
                    .ToList();

                if (google != null || !string.IsNullOrEmpty(googleLoadError))
                {
                    if (googleAvailable == null)
                        providers.Add(BuildProvider(new Integration { Provider = "google" }, connectedByProvider));

                    var provider = providers.Single(item => item.ProviderKey == "google");

                    provider.AccountLoadError = googleLoadError;
                    provider.RetryAccountsCommand = LoadCommand;
                    provider.Accounts.Clear();

                    if (google != null)
                    {
                        foreach (var account in google.Accounts)
                            provider.Accounts.Add(BuildGoogleAccount(account, googleAvailable?.Capabilities ?? [], google.Defaults, googleAvailable?.Enabled == true));
                    }

                    provider.RaiseComputed();
                }

                if (microsoft != null || !string.IsNullOrEmpty(microsoftLoadError))
                {
                    if (microsoftAvailable == null)
                        providers.Add(BuildProvider(new Integration { Provider = "microsoft" }, connectedByProvider));

                    var provider = providers.Single(item => item.ProviderKey == "microsoft");

                    provider.AccountLoadError = microsoftLoadError;
                    provider.RetryAccountsCommand = LoadCommand;
                    provider.Accounts.Clear();

                    if (microsoft != null)
                        foreach (var account in microsoft.Accounts)
                            provider.Accounts.Add(BuildGoogleAccount(account, microsoftAvailable?.Capabilities ?? [], microsoft.Defaults, microsoftAvailable?.Enabled == true, "microsoft"));

                    provider.RaiseComputed();
                }

                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (generation != Volatile.Read(ref _loadGeneration) || _isDisposed)
                        return;

                    CapturePermissionDrafts();
                    RestorePermissionDrafts(providers, googleLoadError.Length == 0, microsoftLoadError.Length == 0);
                    Integrations = new ObservableCollection<IntegrationProviderViewModel>(providers);
                    UpdateProviderNavigation();
                    ConnectedAccountCount = providers.Sum(provider => provider.Accounts.Count);
                });
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to load integration settings.");
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (generation != Volatile.Read(ref _loadGeneration) || _isDisposed)
                        return;

                    CapturePermissionDrafts();
                    Integrations = [];
                    ConnectedAccountCount = 0;
                    ErrorMessage = "Integrations are unavailable. Check your connection and try again.";
                });
            }
            finally
            {
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (generation == Volatile.Read(ref _loadGeneration) && !_isDisposed)
                        IsLoading = false;
                });
            }
        }

        private void CapturePermissionDrafts()
        {
            foreach (var account in Integrations.Where(provider => provider.IsManagedProvider).SelectMany(provider => provider.Accounts))
            {
                var key = (account.ProviderKey, account.AccountId);

                if (account.GoogleCapabilities.Any(capability => capability.HasUnsavedChanges))
                    _permissionDrafts[key] = account.GoogleCapabilities.ToDictionary(capability => capability.Id,
                        capability => new PermissionChoiceSnapshot(capability.SavedEnabled, capability.IsSelected), StringComparer.Ordinal);
                else
                    _permissionDrafts.Remove(key);
            }
        }

        private void RestorePermissionDrafts(IEnumerable<IntegrationProviderViewModel> providers, bool googleVerified, bool microsoftVerified)
        {
            var verified = new HashSet<string>(StringComparer.Ordinal);

            if (googleVerified)
                verified.Add("google");

            if (microsoftVerified)
                verified.Add("microsoft");

            var accounts = providers.Where(provider => provider.IsManagedProvider).SelectMany(provider => provider.Accounts).ToArray();
            var keys = accounts.Select(account => (account.ProviderKey, account.AccountId)).ToHashSet();

            foreach (var key in _permissionDrafts.Keys.Where(key => verified.Contains(key.Provider) && !keys.Contains(key)).ToArray())
                _permissionDrafts.Remove(key);

            foreach (var account in accounts)
            {
                var key = (account.ProviderKey, account.AccountId);

                if (!_permissionDrafts.TryGetValue(key, out var draft))
                    continue;

                if (!MatchesSavedPermissions(account, draft))
                {
                    _permissionDrafts.Remove(key);
                    continue;
                }

                foreach (var capability in account.GoogleCapabilities)
                    capability.IsSelected = draft[capability.Id].Selected;
            }
        }

        private static bool MatchesSavedPermissions(IntegrationAccountViewModel account, IReadOnlyDictionary<string, PermissionChoiceSnapshot> draft)
            => draft.Count == account.GoogleCapabilities.Count
                && account.GoogleCapabilities.All(capability => draft.TryGetValue(capability.Id, out var saved)
                    && saved.Saved == capability.SavedEnabled);

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _permissionDrafts.Clear();
            Interlocked.Increment(ref _loadGeneration);
            _eventAggregator.OAuthCallbackReceived -= EventAggregator_OAuthCallbackReceived;
            _permissionWrites.Changed -= PermissionWritesChanged;
            GC.SuppressFinalize(this);
        }

        private IntegrationProviderViewModel BuildProvider(
            Integration integration,
            Dictionary<string, List<Integration>> connectedByProvider)
        {
            var metadata = IntegrationProviderCatalog.Get(integration.Provider);
            var provider = new IntegrationProviderViewModel
            {
                ProviderKey = integration.Provider,
                DisplayName = metadata.DisplayName,
                BrandHex = metadata.BrandHex,
                ProviderInitials = metadata.Initials,
                Description = integration.Description,
                AuthorizationEnabled = integration.Enabled,
            };

            foreach (var capability in integration.Capabilities.Where(item => IsCapability(integration.Provider, item.Id)))
            {
                var choice = new GoogleCapabilityViewModel(capability);

                choice.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(GoogleCapabilityViewModel.IsSelected))
                        provider.ConnectNewAccountCommand?.NotifyCanExecuteChanged();
                };
                provider.GoogleCapabilities.Add(choice);
            }

            provider.ConnectNewAccountCommand = new AsyncRelayCommand(() => ConnectAccountAsync(provider),
                () => (!provider.IsManagedProvider || integration.Enabled && provider.GoogleCapabilities.Any(item => item.IsSelected)) && !provider.HasAccountLoadError);
            provider.InstallAppCommand = new AsyncRelayCommand(() => InstallAppAsync(provider));
            provider.EnableDiscoveryCommand = new AsyncRelayCommand(() => EnableDiscoveryAsync(provider));

            if (provider.IsManagedProvider || !connectedByProvider.TryGetValue(integration.Provider, out var accounts))
            {
                provider.RaiseComputed();

                return provider;
            }

            foreach (var account in accounts
                         .Where(account => !string.Equals(account.AuthType, "app_oauth", StringComparison.OrdinalIgnoreCase))
                         .OrderByDescending(account => account.IsPrimary)
                         .ThenBy(account => account.AccountUsername, StringComparer.CurrentCultureIgnoreCase))
            {
                provider.Accounts.Add(BuildAccount(account));
            }

            foreach (var account in accounts
                         .Where(account => string.Equals(account.AuthType, "app_oauth", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(account => account.AccountUsername, StringComparer.CurrentCultureIgnoreCase))
            {
                var discoveryAccount = BuildAccount(account);

                discoveryAccount.ListInstallationsCommand = new AsyncRelayCommand(
                    () => ListGithubInstallationsAsync(discoveryAccount));
                provider.DiscoveryAccounts.Add(discoveryAccount);
            }

            provider.RaiseComputed();

            return provider;
        }

        private IntegrationAccountViewModel BuildAccount(Integration account)
        {
            var accountViewModel = new IntegrationAccountViewModel
            {
                ProviderKey = account.Provider,
                AccountUsername = account.AccountUsername,
                AccountId = account.AccountId,
                IsPrimary = account.IsPrimary,
                ConnectedAt = account.ConnectedAt,
                Scopes = account.Scopes ?? [],
                AuthType = account.AuthType,
                AccountType = account.Metadata.TryGetValue("accountType", out var accountType)
                    ? accountType?.ToString() ?? string.Empty
                    : string.Empty,
            };

            accountViewModel.SetPrimaryCommand = new AsyncRelayCommand(
                () => SetPrimaryAccountAsync(accountViewModel));

            return accountViewModel;
        }

        private IntegrationAccountViewModel BuildGoogleAccount(GoogleIntegrationAccount account, List<IntegrationCapability> capabilities, Dictionary<string, string> defaults, bool authorizationEnabled, string provider = "google")
        {
            var permissionStateVersion = Volatile.Read(ref _permissionStateVersion);
            var mail = provider == "google" ? "gmail" : "outlook";
            var files = provider == "google" ? "drive" : "onedrive";
            var providerName = provider == "google" ? "Google" : "Microsoft";
            var missing = account.EnabledCapabilities.Except(account.GrantedCapabilities, StringComparer.Ordinal).ToArray();
            var model = new IntegrationAccountViewModel
            {
                ProviderKey = provider,
                AccountId = account.ProviderAccountId,
                AccountUsername = account.Email ?? account.ProviderAccountUsername,
                GrantedAccessStatus = "Provider grants: " + string.Join(", ", account.GrantedCapabilities),
                EnabledAccessStatus = "Saved access: " + string.Join(", ", account.EnabledCapabilities),
                MissingConsentStatus = missing.Length == 0 ? "No missing consent" : "Consent needed: " + string.Join(", ", missing),
                AccountType = account.AccountKind == "organization" ? "Organization" : account.AccountKind == "personal" ? "User" : string.Empty,
                ReconnectRequired = account.ReconnectRequired || missing.Length > 0,
                CanReconnectGoogle = authorizationEnabled && !account.RevocationPending,
                IsPermissionWritePending = _permissionWrites.IsPending(provider, account.ProviderAccountId),
                DisconnectLabel = account.RevocationPending ? "Retry Disconnect" : "Disconnect",
                GoogleStatus = account.RevocationPending
                    ? "Google revocation is pending. Retry Disconnect before reconnecting."
                    : account.ReconnectRequired
                        ? "Reconnect required: Google authorization expired or was revoked."
                        : missing.Length > 0
                            ? "Some enabled access needs Google permission. Select the access you want and reconnect."
                            : "Connected. GAIA can use access that is both enabled and granted by Google.",
                GmailDefaultStatus = DefaultStatus(provider == "google" ? "Gmail" : "Outlook", defaults.GetValueOrDefault(mail), account.ProviderAccountId),
                DriveDefaultStatus = DefaultStatus(provider == "google" ? "Drive" : "OneDrive", defaults.GetValueOrDefault(files), account.ProviderAccountId),
                CanDefaultGmail = authorizationEnabled && !account.RevocationPending && !account.ReconnectRequired && account.EnabledCapabilities.Intersect(account.GrantedCapabilities).Any(item => item.StartsWith(mail + ".", StringComparison.Ordinal)),
                CanDefaultDrive = authorizationEnabled && !account.RevocationPending && !account.ReconnectRequired
                    && account.EnabledCapabilities.Intersect(account.GrantedCapabilities).Any(item => item.StartsWith(files + ".", StringComparison.Ordinal)),
                ContactsDefaultStatus = DefaultStatus("Contacts", defaults.GetValueOrDefault("contacts"), account.ProviderAccountId),
            };

            foreach (var capability in capabilities.Where(item => IsCapability(provider, item.Id)))
            {
                var choice = new GoogleCapabilityViewModel(capability, account.EnabledCapabilities.Contains(capability.Id), account.GrantedCapabilities.Contains(capability.Id), providerName);

                choice.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(GoogleCapabilityViewModel.IsSelected))
                    {
                        model.DefaultGmailCommand?.NotifyCanExecuteChanged();
                        model.DefaultDriveCommand?.NotifyCanExecuteChanged();
                        model.DefaultContactsCommand?.NotifyCanExecuteChanged();
                        model.DefaultCalendarCommand?.NotifyCanExecuteChanged();
                        model.LoadCalendarsCommand?.NotifyCanExecuteChanged();
                        model.SaveDefaultCalendarCommand?.NotifyCanExecuteChanged();
                    }
                };
                model.GoogleCapabilities.Add(choice);
            }

            bool CanWritePermissions() => !_isDisposed && authorizationEnabled && !account.RevocationPending
                && permissionStateVersion == Volatile.Read(ref _permissionStateVersion)
                && !model.IsPermissionWritePending && !_permissionWrites.IsPending(provider, model.AccountId);
            model.SaveGoogleCapabilitiesCommand = new AsyncRelayCommand(
                () => CanWritePermissions() ? UpdatePermissionsAsync(model, reconnect: false) : Task.CompletedTask, CanWritePermissions);
            model.ReconnectGoogleCommand = new AsyncRelayCommand(
                () => CanWritePermissions() ? UpdatePermissionsAsync(model, reconnect: true) : Task.CompletedTask, CanWritePermissions);
            model.DefaultGmailCommand = new AsyncRelayCommand(() => SetProviderDefaultAsync(provider, mail, model.AccountId),
                () => model.CanDefaultGmail && !model.GoogleCapabilities.Any(item => item.HasUnsavedChanges));
            model.DefaultDriveCommand = new AsyncRelayCommand(() => SetProviderDefaultAsync(provider, files, model.AccountId),
                () => model.CanDefaultDrive && !model.GoogleCapabilities.Any(item => item.HasUnsavedChanges));
            var contactsAvailable = authorizationEnabled && !account.ReconnectRequired && !account.RevocationPending
                && account.EnabledCapabilities.Intersect(account.GrantedCapabilities).Any(item => item.StartsWith("contacts.", StringComparison.Ordinal));
            model.DefaultContactsCommand = new AsyncRelayCommand(() => SetProviderDefaultAsync(provider, "contacts", model.AccountId),
                () => contactsAvailable && !model.GoogleCapabilities.Any(item => item.HasUnsavedChanges));
            model.GoogleStatus = model.GoogleStatus.Replace("Google", providerName, StringComparison.Ordinal);
            model.CalendarDefaultStatus = DefaultStatus("Calendar", defaults.GetValueOrDefault("calendar"), account.ProviderAccountId);
            model.PreferredCalendarStatus = "Preferred calendar: " + (account.PreferredCalendarId ?? "Not selected");

            var calendarAvailable = authorizationEnabled && !account.ReconnectRequired && !account.RevocationPending && account.EnabledCapabilities.Intersect(account.GrantedCapabilities).Any(value => value.StartsWith("calendar.", StringComparison.Ordinal));

            bool CanCalendar() => calendarAvailable && !model.GoogleCapabilities.Any(item => item.HasUnsavedChanges);
            model.DefaultCalendarCommand = new AsyncRelayCommand(() => SetProviderDefaultAsync(provider, "calendar", model.AccountId), CanCalendar);
            model.LoadCalendarsCommand = new AsyncRelayCommand(() => GoogleActionAsync(async () =>
            {
                var calendars = await _integrationsService.GetProviderCalendarsAsync(provider, model.AccountId);

                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    model.Calendars.Clear();

                    foreach (var calendar in calendars)
                        model.Calendars.Add(new(calendar.Id, calendar.Label));

                    model.SelectedCalendar = model.Calendars.FirstOrDefault(item => item.Id == account.PreferredCalendarId);
                });
            }), CanCalendar);
            model.SaveDefaultCalendarCommand = new AsyncRelayCommand(() => GoogleActionAsync(async () =>
            {
                if (model.SelectedCalendar == null)
                    return;

                await _integrationsService.SetProviderDefaultCalendarAsync(provider, model.AccountId, model.SelectedCalendar.Id);
                await LoadAsync();
            }), () => CanCalendar() && model.SelectedCalendar != null);
            model.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(model.SelectedCalendar))
                    model.SaveDefaultCalendarCommand.NotifyCanExecuteChanged();
            };
            model.CancelCapabilityChangesCommand = new RelayCommand(() =>
            {
                foreach (var choice in model.GoogleCapabilities)
                    choice.IsSelected = account.EnabledCapabilities.Contains(choice.Id);
            });

            return model;
        }

        private static bool IsCapability(string provider, string id) => WorkspaceCapabilities.Supports(provider, id);

        private Task SetProviderDefaultAsync(string provider, string service, string accountId) => GoogleActionAsync(async () =>
        {
            await _integrationsService.SetProviderDefaultAsync(provider, service, accountId);
            await LoadAsync();
        });

        private static string DefaultStatus(string service, string? defaultAccountId, string accountId)
            => $"{service}: {(string.IsNullOrEmpty(defaultAccountId) ? "no default set" : defaultAccountId == accountId ? "default account" : "another account is the default")}";

        private static string[] SelectedCapabilities(IntegrationAccountViewModel account) => account.GoogleCapabilities.Where(item => item.IsSelected).Select(item => item.Id).ToArray();

        private async Task UpdatePermissionsAsync(IntegrationAccountViewModel model, bool reconnect)
        {
            if (_isDisposed || model.IsPermissionWritePending)
                return;

            if (!_permissionWrites.TryBegin(model.ProviderKey, model.AccountId))
            {
                _notificationService.Display("Wait for the current permission update to finish before saving or reconnecting again.");

                return;
            }

            var selected = SelectedCapabilities(model);

            try
            {
                await GoogleActionAsync(async () =>
                {
                    if (reconnect && selected.Length == 0)
                    {
                        _notificationService.Display("Choose at least one access permission before reconnecting.");

                        return;
                    }
                    // Incremental consent adds grants; persist disabled access before requesting more.
                    if (model.GoogleCapabilities.Any(choice => WorkspaceCapabilities.RequiresV2(choice.Id)))
                        await _integrationsService.UpdateProviderCapabilitiesV2Async(model.ProviderKey, model.AccountId, selected);
                    else
                        await _integrationsService.UpdateProviderAccountAsync(model.ProviderKey, model.AccountId, selected);

                    if (_isDisposed)
                        return;

                    await LoadAsync();

                    if (!reconnect || _isDisposed)
                        return;

                    var url = await _integrationsService.StartProviderIntegrationAsync(model.ProviderKey, selected, model.AccountId);

                    if (_isDisposed)
                        return;

                    await _uriLauncherService.LaunchUriAsync(url);
                });
            }
            finally
            {
                _permissionWrites.Complete(model.ProviderKey, model.AccountId);
            }
        }

        private void PermissionWritesChanged(object? sender, IntegrationPermissionWriteChangedEventArgs args)
        {
            // A replacement page may have loaded the old baseline while another page was saving.
            // Only a successful canonical reload may replace its latched, disabled account controls.
            if (args.IsPending)
            {
                _ = NotifyPermissionWritesAsync(args.Provider, args.Account);
                return;
            }

            // Invalidate old command closures before awaiting the queued UI refresh.
            Interlocked.Increment(ref _permissionStateVersion);
            _ = SafeReloadAsync();
        }

        private async Task NotifyPermissionWritesAsync(string provider, string account)
        {
            try
            {
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (_isDisposed)
                        return;

                    foreach (var model in Integrations.SelectMany(item => item.Accounts))
                    {
                        if (model.ProviderKey == provider && model.AccountId == account)
                            model.IsPermissionWritePending = true;

                        model.SaveGoogleCapabilitiesCommand?.NotifyCanExecuteChanged();
                        model.ReconnectGoogleCommand?.NotifyCanExecuteChanged();
                    }
                });
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to refresh integration permission controls.");
            }
        }

        private Task SetGoogleDefaultAsync(string service, string accountId) => GoogleActionAsync(async () =>
        {
            await _integrationsService.SetGoogleDefaultAsync(service, accountId);
            await LoadAsync();
        });

        private async Task GoogleActionAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                ReportActionFailure(ex, "Could not update integration. Refresh and try again.");
            }
        }

        private async Task ConnectAccountAsync(IntegrationProviderViewModel provider)
        {
            if (_isDisposed)
                return;

            if (provider.IsManagedProvider && !provider.GoogleCapabilities.Any(item => item.IsSelected))
            {
                _notificationService.Display("Choose at least one access permission before connecting.");

                return;
            }

            provider.IsConnecting = true;

            try
            {
                var authUrl = provider.IsManagedProvider
                    ? await _integrationsService.StartProviderIntegrationAsync(provider.ProviderKey, provider.GoogleCapabilities.Where(item => item.IsSelected).Select(item => item.Id).ToArray())
                    : await _integrationsService.GetIntegrationAuthUrlAsync(provider.ProviderKey, string.Empty);

                if (_isDisposed)
                    return;

                await _uriLauncherService.LaunchUriAsync(authUrl);
            }
            catch (Exception ex)
            {
                ReportActionFailure(ex, $"Could not connect {provider.DisplayName}.");
            }
            finally
            {
                provider.IsConnecting = false;
            }
        }

        private async Task InstallAppAsync(IntegrationProviderViewModel provider)
        {
            provider.IsInstallingApp = true;

            try
            {
                var installUrl = await _integrationsService.GetAppInstallAuthUrlAsync(provider.ProviderKey);

                await _uriLauncherService.LaunchUriAsync(installUrl);
            }
            catch (Exception ex)
            {
                ReportActionFailure(ex, $"Could not install the {provider.DisplayName} app.");
            }
            finally
            {
                provider.IsInstallingApp = false;
            }
        }

        private async Task EnableDiscoveryAsync(IntegrationProviderViewModel provider)
        {
            if (!string.Equals(provider.ProviderKey, "github", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            provider.IsEnablingDiscovery = true;

            try
            {
                var authUrl = await _integrationsService.GetGithubAppOAuthAuthUrlAsync();

                await _uriLauncherService.LaunchUriAsync(authUrl);
            }
            catch (Exception ex)
            {
                ReportActionFailure(ex, "Could not enable GitHub repository discovery.");
            }
            finally
            {
                provider.IsEnablingDiscovery = false;
            }
        }

        public async Task DisconnectAccountAsync(IntegrationAccountViewModel account)
        {
            account.IsDisconnecting = true;

            try
            {
                if (account.IsManagedProvider)
                    await _integrationsService.DisconnectProviderAccountAsync(account.ProviderKey, account.AccountId);
                else
                    await _integrationsService.DisconnectIntegration(account.ProviderKey, account.AccountUsername);

                await LoadAsync();
            }
            catch (Exception ex)
            {
                // A failed Google revoke still disables local access on the backend.
                if (account.IsManagedProvider)
                    await LoadAsync();

                ReportActionFailure(ex, "Could not disconnect the account.");
            }
            finally
            {
                account.IsDisconnecting = false;
            }
        }

        private async Task SetPrimaryAccountAsync(IntegrationAccountViewModel account)
        {
            account.IsSettingPrimary = true;

            try
            {
                await _integrationsService.SetPrimaryIntegrationAsync(account.ProviderKey, account.AccountId);
                await LoadAsync();
            }
            catch (Exception ex)
            {
                ReportActionFailure(ex, "Could not change the primary account.");
            }
            finally
            {
                account.IsSettingPrimary = false;
            }
        }

        private async Task ListGithubInstallationsAsync(IntegrationAccountViewModel discoveryAccount)
        {
            if (!string.Equals(discoveryAccount.ProviderKey, "github", StringComparison.OrdinalIgnoreCase)
                || discoveryAccount.IsListingInstallations)
            {
                return;
            }

            discoveryAccount.IsListingInstallations = true;

            try
            {
                var installations = await _integrationsService.GetGithubAppInstallationsAsync();
                var linkedIds = Integrations
                    .FirstOrDefault(provider => string.Equals(provider.ProviderKey, "github", StringComparison.OrdinalIgnoreCase))?
                    .Accounts
                    .Where(account => string.Equals(account.AuthType, "app_installation", StringComparison.OrdinalIgnoreCase))
                    .Select(account => account.AccountId)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase)
                    ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                var selected = await _githubInstallationsDialogService.PickInstallationAsync(
                    installations.ToList(),
                    linkedIds);

                if (selected == null)
                {
                    return;
                }

                await _integrationsService.LinkGithubAppInstallationAsync(
                    selected.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    selected.AccountLogin ?? string.Empty,
                    selected.AccountType);
                _notificationService.Display("GitHub installation linked.");
                await LoadAsync();
            }
            catch (Exception ex)
            {
                ReportActionFailure(ex, "Could not load or link GitHub installations.");
            }
            finally
            {
                discoveryAccount.IsListingInstallations = false;
            }
        }

        private void EventAggregator_OAuthCallbackReceived(object? sender, OAuthCallbackReceivedEvent e)
        {
            if (e.Provider is "google" or "microsoft")
            {
                _notificationService.Display(e.Status switch
                {
                    "connected" => $"{e.Provider} account connected. Review enabled capabilities and service defaults.",
                    "failed" => $"{e.Provider} connection was not completed. Try connecting again.",
                    _ => $"{e.Provider} connection is still pending. Complete it in your browser.",
                });
            }

            _ = SafeReloadAsync();
        }

        private async Task SafeReloadAsync()
        {
            try
            {
                await LoadAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to refresh integrations after an external state change.");
            }
        }

        private void ReportActionFailure(Exception exception, string message)
        {
            _loggerService.Error(exception, message);
            _notificationService.Display(message);
        }
    }
}
