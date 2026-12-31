using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Core;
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
        private const string GoogleLabel = "Google";
        private const string GoogleProvider = "google";
        private const string MicrosoftProvider = "microsoft";

        private readonly IIntegrationsService _integrationsService;
        private readonly IGaiaEndpointProvider _endpoint;
        private readonly IGaiaAuthorizationNotifications? _authority;
        private readonly string _server;
        private readonly long? _generation;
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
        private Task _permissionReload = Task.CompletedTask;
        private sealed record PermissionChoiceSnapshot(bool Saved, bool Selected);
        private readonly Dictionary<(string Provider, string Account, string Username), Dictionary<string, PermissionChoiceSnapshot>> _permissionDrafts = [];
        private readonly IntegrationPermissionWrites _permissionWrites;
        private string? _detailProvider;

        public bool ShowMcpManagement => _integrationsService.SupportsMcpManagement && !IsProviderDetail;
        public bool IsProviderDetail => _detailProvider != null;
        public string PageTitle
        {
            get
            {
                if (_detailProvider == null)
                    return "Integrations";

                return $"{(_detailProvider == GoogleProvider ? GoogleLabel : "Microsoft")} integrations";
            }
        }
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
            IntegrationPermissionWrites permissionWrites,
            IGaiaEndpointProvider endpoint,
            IGaiaTokenProvider tokens)
        {
            _integrationsService = integrationsService ?? throw new ArgumentNullException(nameof(integrationsService));
            _dispatcherService = dispatcherService ?? throw new ArgumentNullException(nameof(dispatcherService));
            _uriLauncherService = uriLauncherService ?? throw new ArgumentNullException(nameof(uriLauncherService));
            _loggerService = loggerService ?? throw new ArgumentNullException(nameof(loggerService));
            _notificationService = notificationService ?? throw new ArgumentNullException(nameof(notificationService));
            _githubInstallationsDialogService = githubInstallationsDialogService ?? throw new ArgumentNullException(nameof(githubInstallationsDialogService));
            _eventAggregator = eventAggregator ?? throw new ArgumentNullException(nameof(eventAggregator));
            _permissionWrites = permissionWrites ?? throw new ArgumentNullException(nameof(permissionWrites));

            _endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
            _authority = tokens as IGaiaAuthorizationNotifications;
            _server = endpoint.ApiBaseUrl;
            _generation = _authority?.AuthorizationGeneration;

            LoadCommand = new AsyncRelayCommand(LoadAsync, () => CanRefresh);
            RetryCommand = LoadCommand;
            _eventAggregator.OAuthCallbackReceived += EventAggregator_OAuthCallbackReceived;
            _permissionWrites.Changed += PermissionWritesChanged;

            if (_authority != null)
                _authority.AuthorizationChanged += AuthorizationChanged;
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

        public bool CanRefresh => Current;

        public bool IsEmpty => !IsLoading && !HasError && !_integrationsService.SupportsMcpManagement && Integrations.Count == 0;

        public string ConnectedAccountCountText => ConnectedAccountCount switch
        {
            0 => "No accounts connected",
            1 => "1 account connected",
            _ => $"{ConnectedAccountCount} accounts connected",
        };

        private async Task<(GoogleIntegrationAccountsResponse? Accounts, string Error)> LoadAccountsAsync(
            string provider, bool available)
        {
            if (!available)
                return (null, string.Empty);

            try
            {
                var accounts = await _integrationsService.GetProviderAccountsAsync(provider)
                    .WaitAsync(TimeSpan.FromSeconds(10));
                return (accounts, string.Empty);
            }
            catch (Exception ex)
            {
                var name = provider == GoogleProvider ? GoogleLabel : "Microsoft";
                _loggerService.Error(ex, $"Failed to load {name} integration accounts.");
                return (null, $"{name} account status could not be refreshed. Retry to load current permissions.");
            }
        }

        private bool Current => !_isDisposed && _server == _endpoint.ApiBaseUrl && _generation == _authority?.AuthorizationGeneration;

        private bool IsCurrentProvider(IntegrationProviderViewModel provider) => Current && Integrations.Contains(provider);

        // AsyncRelayCommand.ExecuteAsync can be called programmatically without first querying CanExecute.
        private static AsyncRelayCommand GuardedCommand(Func<Task> execute, Func<bool> allowed)
            => new(() => allowed() ? execute() : Task.CompletedTask, allowed);

        private bool IsCurrentRow(IntegrationAccountViewModel account)
            => Current && Integrations.Any(provider => provider.Accounts.Contains(account) || provider.DiscoveryAccounts.Contains(account));

        private bool IsLatestLoad(long generation) => Current && generation == Volatile.Read(ref _loadGeneration);

        public Task LoadAsync() => ReloadAsync();

        private async Task<bool> ReloadAsync()
        {
            if (!Current)
                return false;

            var generation = Interlocked.Increment(ref _loadGeneration);
            var refreshed = false;

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (!IsLatestLoad(generation))
                    return;

                CapturePermissionDrafts();
                IsLoading = true;
                ErrorMessage = string.Empty;
            });

            try
            {
                if (!IsLatestLoad(generation))
                    return false;

                var availableTask = _integrationsService.GetAvailableIntegrationsAsync();
                var connectedTask = _integrationsService.GetUserConnectedIntegrationsAsync();

                await Task.WhenAll(availableTask, connectedTask);

                if (!IsLatestLoad(generation))
                    return false;

                var available = (await availableTask).Integrations;
                var connected = (await connectedTask).Integrations;
                var googleAvailable = available.FirstOrDefault(item => item.Provider == GoogleProvider);
                var hasGoogleConnections = connected.Any(item => item.Provider == GoogleProvider);
                var microsoftAvailable = available.FirstOrDefault(item => item.Provider == MicrosoftProvider);
                var hasMicrosoftConnections = connected.Any(item => item.Provider == MicrosoftProvider);
                var googleTask = LoadProviderAccountsAsync(GoogleProvider, googleAvailable, hasGoogleConnections);
                var microsoftTask = LoadProviderAccountsAsync(MicrosoftProvider, microsoftAvailable, hasMicrosoftConnections);

                var (google, googleLoadError) = await googleTask;
                var (microsoft, microsoftLoadError) = await microsoftTask;
                var connectedByProvider = connected
                    .GroupBy(item => item.Provider, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

                var providers = VisibleProviders(available, connectedByProvider, hasGoogleConnections, hasMicrosoftConnections);

                ApplyProviderAccounts(providers, connectedByProvider, GoogleProvider, googleAvailable, google, googleLoadError);
                ApplyProviderAccounts(providers, connectedByProvider, MicrosoftProvider, microsoftAvailable, microsoft, microsoftLoadError);

                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (!IsLatestLoad(generation))
                        return;

                    CapturePermissionDrafts();
                    RestorePermissionDrafts(providers, googleLoadError.Length == 0, microsoftLoadError.Length == 0);
                    Integrations = new ObservableCollection<IntegrationProviderViewModel>(providers);
                    UpdateProviderNavigation();
                    ConnectedAccountCount = providers.Sum(provider => provider.Accounts.Count);
                    refreshed = true;
                });
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to load integration settings.");
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (!IsLatestLoad(generation))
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

            return refreshed && IsLatestLoad(generation);
        }

        private Task<(GoogleIntegrationAccountsResponse? Accounts, string Error)> LoadProviderAccountsAsync(
            string provider, Integration? available, bool connected)
        {
            return LoadAccountsAsync(provider, available?.Enabled == true || connected);
        }

        private List<IntegrationProviderViewModel> VisibleProviders(IEnumerable<Integration> available,
            Dictionary<string, List<Integration>> connectedByProvider, bool hasGoogleConnections, bool hasMicrosoftConnections)
        {
            return available
                .Where(integration => integration.Enabled || integration.Provider == GoogleProvider && hasGoogleConnections || integration.Provider == MicrosoftProvider && hasMicrosoftConnections)
                .OrderBy(integration => IntegrationProviderCatalog.Get(integration.Provider).DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .Select(integration => BuildProvider(integration, connectedByProvider))
                .ToList();
        }

        private void ApplyProviderAccounts(List<IntegrationProviderViewModel> providers,
            Dictionary<string, List<Integration>> connections, string key, Integration? available,
            GoogleIntegrationAccountsResponse? accounts, string error)
        {
            if (accounts == null && string.IsNullOrEmpty(error))
                return;

            if (available == null)
                providers.Add(BuildProvider(new Integration { Provider = key }, connections));

            var provider = providers.Single(item => item.ProviderKey == key);
            provider.AccountLoadError = error;
            provider.RetryAccountsCommand = LoadCommand;
            provider.Accounts.Clear();

            if (accounts != null)
            {
                foreach (var account in accounts.Accounts)
                    provider.Accounts.Add(BuildGoogleAccount(account, available?.Capabilities ?? [], accounts.Defaults, available?.Enabled == true, key));
            }

            provider.RaiseComputed();
        }

        private void CapturePermissionDrafts()
        {
            foreach (var account in Integrations.Where(provider => provider.IsManagedProvider).SelectMany(provider => provider.Accounts))
            {
                var key = (account.ProviderKey, account.AccountId, account.AccountUsername);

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
                verified.Add(GoogleProvider);

            if (microsoftVerified)
                verified.Add(MicrosoftProvider);

            var accounts = providers.Where(provider => provider.IsManagedProvider).SelectMany(provider => provider.Accounts).ToArray();
            var keys = accounts.Select(account => (account.ProviderKey, account.AccountId, account.AccountUsername)).ToHashSet();

            foreach (var key in _permissionDrafts.Keys.Where(key => verified.Contains(key.Provider) && !keys.Contains(key)).ToArray())
                _permissionDrafts.Remove(key);

            foreach (var account in accounts)
            {
                var key = (account.ProviderKey, account.AccountId, account.AccountUsername);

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

        private void AuthorizationChanged()
        {
            if (Current)
                return;

            _ = _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (_isDisposed || Current)
                    return;

                _permissionDrafts.Clear();
                Integrations = [];
                ConnectedAccountCount = 0;
                IsLoading = false;
                OnPropertyChanged(nameof(CanRefresh));
                LoadCommand.NotifyCanExecuteChanged();
                ErrorMessage = "Your session changed. Reopen Integrations to review this account.";
            });
        }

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

            if (_authority != null)
                _authority.AuthorizationChanged -= AuthorizationChanged;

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

            provider.ConnectNewAccountCommand = GuardedCommand(() => ConnectAccountAsync(provider),
                () => IsCurrentProvider(provider) && (!provider.IsManagedProvider || integration.Enabled && provider.GoogleCapabilities.Any(item => item.IsSelected)) && !provider.HasAccountLoadError);
            provider.InstallAppCommand = GuardedCommand(() => InstallAppAsync(provider), () => IsCurrentProvider(provider));
            provider.EnableDiscoveryCommand = GuardedCommand(() => EnableDiscoveryAsync(provider), () => IsCurrentProvider(provider));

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

        private IntegrationAccountViewModel BuildGoogleAccount(GoogleIntegrationAccount account, List<IntegrationCapability> capabilities, Dictionary<string, string> defaults, bool authorizationEnabled, string provider = GoogleProvider)
        {
            var permissionStateVersion = Volatile.Read(ref _permissionStateVersion);
            var mail = provider == GoogleProvider ? "gmail" : "outlook";
            var files = provider == GoogleProvider ? "drive" : "onedrive";
            var providerName = provider == GoogleProvider ? GoogleLabel : "Microsoft";
            var model = CreateProviderAccount(account, defaults, authorizationEnabled, provider, mail, files);
            BindCapabilityChoices(model, capabilities, account, provider, providerName);

            bool CanWritePermissions() => IsCurrentRow(model) && authorizationEnabled && !account.RevocationPending
                && permissionStateVersion == Volatile.Read(ref _permissionStateVersion)
                && !model.IsPermissionWritePending && !model.IsDisconnecting && !_permissionWrites.IsPending(provider, model.AccountId);

            bool CanSetDefault() => CanWritePermissions() && !model.GoogleCapabilities.Any(item => item.HasUnsavedChanges);

            model.SaveGoogleCapabilitiesCommand = GuardedCommand(() => UpdatePermissionsAsync(model, reconnect: false), CanWritePermissions);
            model.ReconnectGoogleCommand = GuardedCommand(() => UpdatePermissionsAsync(model, reconnect: true), CanWritePermissions);
            model.DefaultGmailCommand = GuardedCommand(() => SetProviderDefaultAsync(provider, mail, model.AccountId),
                () => model.CanDefaultGmail && CanSetDefault());
            model.DefaultDriveCommand = GuardedCommand(() => SetProviderDefaultAsync(provider, files, model.AccountId),
                () => model.CanDefaultDrive && CanSetDefault());
            var contactsAvailable = CanDefaultService(account, authorizationEnabled, "contacts");
            model.DefaultContactsCommand = GuardedCommand(() => SetProviderDefaultAsync(provider, "contacts", model.AccountId),
                () => contactsAvailable && CanSetDefault());
            model.GoogleStatus = model.GoogleStatus.Replace(GoogleLabel, providerName, StringComparison.Ordinal);
            model.CalendarDefaultStatus = DefaultStatus("Calendar", defaults.GetValueOrDefault("calendar"), account.ProviderAccountId);
            model.PreferredCalendarStatus = "Preferred calendar: " + (account.PreferredCalendarId ?? "Not selected");

            BindCalendarCommands(model, account, provider, authorizationEnabled, CanSetDefault);
            model.CancelCapabilityChangesCommand = new RelayCommand(() =>
            {
                foreach (var choice in model.GoogleCapabilities)
                    choice.IsSelected = account.EnabledCapabilities.Contains(choice.Id);
            });

            return model;
        }

        private IntegrationAccountViewModel CreateProviderAccount(
            GoogleIntegrationAccount account,
            Dictionary<string, string> defaults,
            bool authorizationEnabled,
            string provider,
            string mail,
            string files)
        {
            var missing = account.EnabledCapabilities.Except(account.GrantedCapabilities, StringComparer.Ordinal).ToArray();
            return new IntegrationAccountViewModel
            {
                ProviderKey = provider,
                AccountId = account.ProviderAccountId,
                AccountUsername = account.Email ?? account.ProviderAccountUsername,
                GrantedAccessStatus = "Provider grants: " + string.Join(", ", account.GrantedCapabilities),
                EnabledAccessStatus = "Saved access: " + string.Join(", ", account.EnabledCapabilities),
                MissingConsentStatus = missing.Length == 0 ? "No missing consent" : "Consent needed: " + string.Join(", ", missing),
                AccountType = account.AccountKind switch
                {
                    "organization" => "Organization",
                    "personal" => "User",
                    _ => string.Empty
                },
                ReconnectRequired = account.ReconnectRequired || missing.Length > 0,
                CanReconnectGoogle = authorizationEnabled && !account.RevocationPending,
                IsPermissionWritePending = _permissionWrites.IsPending(provider, account.ProviderAccountId),
                DisconnectLabel = account.RevocationPending ? "Retry Disconnect" : "Disconnect",
                GoogleStatus = account switch
                {
                    { RevocationPending: true } => "Google revocation is pending. Retry Disconnect before reconnecting.",
                    { ReconnectRequired: true } => "Reconnect required: Google authorization expired or was revoked.",
                    _ when missing.Length > 0 => "Some enabled access needs Google permission. Select the access you want and reconnect.",
                    _ => "Connected. GAIA can use access that is both enabled and granted by Google."
                },
                GmailDefaultStatus = DefaultStatus(provider == GoogleProvider ? "Gmail" : "Outlook", defaults.GetValueOrDefault(mail), account.ProviderAccountId),
                DriveDefaultStatus = DefaultStatus(provider == GoogleProvider ? "Drive" : "OneDrive", defaults.GetValueOrDefault(files), account.ProviderAccountId),
                CanDefaultGmail = CanDefaultService(account, authorizationEnabled, mail),
                CanDefaultDrive = CanDefaultService(account, authorizationEnabled, files),
                ContactsDefaultStatus = DefaultStatus("Contacts", defaults.GetValueOrDefault("contacts"), account.ProviderAccountId),
            };
        }

        private static bool CanDefaultService(GoogleIntegrationAccount account, bool authorizationEnabled, string service) =>
            authorizationEnabled && !account.RevocationPending && !account.ReconnectRequired
            && account.EnabledCapabilities.Intersect(account.GrantedCapabilities)
                .Any(item => item.StartsWith(service + ".", StringComparison.Ordinal));

        private static void BindCapabilityChoices(
            IntegrationAccountViewModel model,
            List<IntegrationCapability> capabilities,
            GoogleIntegrationAccount account,
            string provider,
            string providerName)
        {
            foreach (var capability in capabilities.Where(item => IsCapability(provider, item.Id)))
            {
                var choice = new GoogleCapabilityViewModel(capability, account.EnabledCapabilities.Contains(capability.Id), account.GrantedCapabilities.Contains(capability.Id), providerName);

                choice.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(GoogleCapabilityViewModel.IsSelected))
                    {
                        NotifyDefaultCommands(model);
                    }
                };
                model.GoogleCapabilities.Add(choice);
            }
        }

        private void BindCalendarCommands(
            IntegrationAccountViewModel model,
            GoogleIntegrationAccount account,
            string provider,
            bool authorizationEnabled,
            Func<bool> canSetDefault)
        {
            var calendarAvailable = CanDefaultService(account, authorizationEnabled, "calendar");

            bool CanCalendar() => calendarAvailable && canSetDefault();
            model.DefaultCalendarCommand = GuardedCommand(() => SetProviderDefaultAsync(provider, "calendar", model.AccountId), CanCalendar);
            model.LoadCalendarsCommand = GuardedCommand(() => GoogleActionAsync(async () =>
            {
                var calendars = await _integrationsService.GetProviderCalendarsAsync(provider, model.AccountId);

                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (!IsCurrentRow(model))
                        return;

                    model.Calendars.Clear();

                    foreach (var calendar in calendars)
                        model.Calendars.Add(new(calendar.Id, calendar.Label));

                    model.SelectedCalendar = model.Calendars.FirstOrDefault(item => item.Id == account.PreferredCalendarId);
                });
            }), CanCalendar);
            model.SaveDefaultCalendarCommand = GuardedCommand(() => GoogleActionAsync(async () =>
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
        }

        private static void NotifyDefaultCommands(IntegrationAccountViewModel model)
        {
            model.DefaultGmailCommand?.NotifyCanExecuteChanged();
            model.DefaultDriveCommand?.NotifyCanExecuteChanged();
            model.DefaultContactsCommand?.NotifyCanExecuteChanged();
            model.DefaultCalendarCommand?.NotifyCanExecuteChanged();
            model.LoadCalendarsCommand?.NotifyCanExecuteChanged();
            model.SaveDefaultCalendarCommand?.NotifyCanExecuteChanged();
        }

        private static bool IsCapability(string provider, string id) => WorkspaceCapabilities.Supports(provider, id);

        private Task SetProviderDefaultAsync(string provider, string service, string accountId) => GoogleActionAsync(async () =>
        {
            await _integrationsService.SetProviderDefaultAsync(provider, service, accountId);
            await LoadAsync();
        });

        private static string DefaultStatus(string service, string? defaultAccountId, string accountId)
        {
            if (string.IsNullOrEmpty(defaultAccountId))
                return $"{service}: no default set";

            var label = defaultAccountId == accountId ? "default account" : "another account is the default";
            return $"{service}: {label}";
        }

        private static string[] SelectedCapabilities(IntegrationAccountViewModel account) => account.GoogleCapabilities.Where(item => item.IsSelected).Select(item => item.Id).ToArray();

        private async Task UpdatePermissionsAsync(IntegrationAccountViewModel model, bool reconnect)
        {
            if (!IsCurrentRow(model) || model.IsPermissionWritePending || model.IsDisconnecting)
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
                    // Removing the last saved Desk permission also needs v2. Older servers reject that field.
                    if (model.GoogleCapabilities.Any(choice => (choice.IsSelected || choice.SavedEnabled)
                        && WorkspaceCapabilities.RequiresV2(choice.Id)))
                        await _integrationsService.UpdateProviderCapabilitiesV2Async(model.ProviderKey, model.AccountId, selected);
                    else
                        await _integrationsService.UpdateProviderAccountAsync(model.ProviderKey, model.AccountId, selected);

                    if (await ReloadAsync() && reconnect)
                        await ReconnectAsync(model, selected);
                });
            }
            finally
            {
                _permissionWrites.Complete(model.ProviderKey, model.AccountId);
            }
        }

        private async Task ReconnectAsync(IntegrationAccountViewModel original, string[] selected)
        {
            if (!Current)
                return;

            var account = Integrations.FirstOrDefault(provider => provider.ProviderKey == original.ProviderKey)?
                .Accounts.SingleOrDefault(row => row.AccountId == original.AccountId);

            // The write lock remains held through consent. Verify the server's saved choices, not a restored UI draft.
            if (account is not { CanReconnectGoogle: true } || account.AccountUsername != original.AccountUsername
                || !account.GoogleCapabilities.Where(choice => choice.SavedEnabled).Select(choice => choice.Id)
                    .ToHashSet(StringComparer.Ordinal).SetEquals(selected))
            {
                _notificationService.Display("Could not confirm the saved permissions. Refresh the account before reconnecting.");
                return;
            }

            var url = await _integrationsService.StartProviderIntegrationAsync(account.ProviderKey, selected, account.AccountId);

            if (IsCurrentRow(account))
                await _uriLauncherService.LaunchUriAsync(url);
        }

        private void PermissionWritesChanged(object? sender, IntegrationPermissionWriteChangedEventArgs args)
        {
            // A replacement page may have loaded the old baseline while another page was saving.
            // Only a successful canonical reload may replace its latched, disabled account controls.
            if (!Current)
                return;

            if (args.IsPending)
            {
                _ = NotifyPermissionWritesAsync(args.Provider, args.Account);
                return;
            }

            // Invalidate old command closures before awaiting the queued UI refresh.
            Interlocked.Increment(ref _permissionStateVersion);
            _permissionReload = SafeReloadAsync();
        }

        private async Task NotifyPermissionWritesAsync(string provider, string account)
        {
            try
            {
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (!Current)
                        return;

                    foreach (var model in Integrations.SelectMany(item => item.Accounts))
                    {
                        if (model.ProviderKey == provider && model.AccountId == account)
                            model.IsPermissionWritePending = true;

                        model.SaveGoogleCapabilitiesCommand?.NotifyCanExecuteChanged();
                        model.ReconnectGoogleCommand?.NotifyCanExecuteChanged();
                        NotifyDefaultCommands(model);
                    }
                });
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to refresh integration permission controls.");
            }
        }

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

                if (IsCurrentProvider(provider))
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

                if (IsCurrentProvider(provider))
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

                if (IsCurrentProvider(provider))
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
            if (!IsCurrentRow(account) || !account.CanDisconnect)
                return;

            var managed = account.IsManagedProvider;
            if (managed && !_permissionWrites.TryBegin(account.ProviderKey, account.AccountId))
                return;

            account.IsDisconnecting = true;

            try
            {
                if (managed)
                    await _integrationsService.DisconnectProviderAccountAsync(account.ProviderKey, account.AccountId);
                else
                {
                    await _integrationsService.DisconnectIntegration(account.ProviderKey, account.AccountUsername);
                    await LoadAsync();
                }
            }
            catch (Exception ex)
            {
                ReportActionFailure(ex, "Could not disconnect the account.");
            }
            finally
            {
                if (managed)
                {
                    // Even a failed revoke can disable access. Completion reloads every open page.
                    _permissionWrites.Complete(account.ProviderKey, account.AccountId);
                    await _permissionReload;
                }

                account.IsDisconnecting = false;
            }
        }

        private async Task SetPrimaryAccountAsync(IntegrationAccountViewModel account)
        {
            if (!IsCurrentRow(account))
                return;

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
            if (!IsCurrentRow(discoveryAccount) || !string.Equals(discoveryAccount.ProviderKey, "github", StringComparison.OrdinalIgnoreCase)
                || discoveryAccount.IsListingInstallations)
            {
                return;
            }

            discoveryAccount.IsListingInstallations = true;

            try
            {
                var installations = await _integrationsService.GetGithubAppInstallationsAsync();
                if (!IsCurrentRow(discoveryAccount))
                    return;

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

                if (selected == null || !IsCurrentRow(discoveryAccount))
                {
                    return;
                }

                await _integrationsService.LinkGithubAppInstallationAsync(
                    selected.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    selected.AccountLogin ?? string.Empty,
                    selected.AccountType);
                if (!Current)
                    return;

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
            if (!Current)
                return;

            if (e.Provider is GoogleProvider or MicrosoftProvider)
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

            if (Current)
                _notificationService.Display(message);
        }
    }
}
