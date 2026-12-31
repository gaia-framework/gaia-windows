using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Linq;

namespace GaiaDesktop.Shared.ViewModels
{
    public partial class IntegrationAccountViewModel : ObservableObject
    {
        public IntegrationAccountViewModel()
        {
            GoogleCapabilities.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CapabilityGroups));
        }

        [ObservableProperty] private string providerKey = string.Empty;
        [ObservableProperty] private string accountUsername = string.Empty;
        [ObservableProperty] private string accountId = string.Empty;
        [ObservableProperty] private bool isPrimary;

        [ObservableProperty] private string connectedAt = string.Empty;
        [ObservableProperty] private string[] scopes = Array.Empty<string>();

        [ObservableProperty] private string authType = string.Empty; // "oauth" | "app_installation" | "app_oauth"
        [ObservableProperty] private string accountType = string.Empty; // "Organization" or "User" (from metadata)

        // UI state
        [ObservableProperty] private bool isDisconnecting;
        [ObservableProperty] private bool isSettingPrimary;

        // Discovery UI state (only used for app_oauth rows)
        [ObservableProperty] private bool isListingInstallations;

        // Commands (assigned by SettingsPageViewModel)
        public IAsyncRelayCommand? SetPrimaryCommand { get; set; }

        // NEW: assigned for GitHub discovery (app_oauth) rows
        private IAsyncRelayCommand? _listInstallationsCommand;
        public IAsyncRelayCommand? ListInstallationsCommand
        {
            get => _listInstallationsCommand;
            set
            {
                SetProperty(ref _listInstallationsCommand, value);
                OnPropertyChanged(nameof(CanListInstallations));
            }
        }

        public string Initials => MakeInitials(AccountUsername);

        public string ConnectedAtShortLabel
        {
            get
            {
                if (string.IsNullOrWhiteSpace(ConnectedAt))
                    return "Connected —";

                if (DateTimeOffset.TryParse(ConnectedAt, out var dto))
                    return $"Connected {dto:MMM dd, yyyy}";

                return $"Connected {ConnectedAt}";
            }
        }

        public string[] TopScopes => (Scopes ?? Array.Empty<string>()).Take(3).ToArray();

        public int MoreScopesCount => Math.Max(0, (Scopes?.Length ?? 0) - 3);

        public bool HasMoreScopes => MoreScopesCount > 0;

        public string MoreScopesLabel => $"+{MoreScopesCount} more";

        public string ScopesTooltipString => (Scopes == null || Scopes.Length == 0)
            ? ""
            : string.Join(", ", Scopes);

        public bool IsGoogle => ProviderKey == "google";
        public bool IsManagedProvider => ProviderKey is "google" or "microsoft";
        public bool ShowPrimaryBadge => !IsManagedProvider && IsPrimary;
        public bool ShowSetPrimary => !IsManagedProvider && !IsPrimary;
        public System.Collections.ObjectModel.ObservableCollection<GoogleCapabilityViewModel> GoogleCapabilities { get; } = [];
        public System.Collections.Generic.IReadOnlyList<IntegrationCapabilityGroup> CapabilityGroups => IntegrationCapabilityGroup.Create(GoogleCapabilities);
        public string MailServiceName => ProviderKey == "microsoft" ? "Outlook" : "Gmail";
        public string FileServiceName => ProviderKey == "microsoft" ? "OneDrive" : "Drive";
        public string UseForMailLabel => $"Use for {MailServiceName}";
        public string UseForFilesLabel => $"Use for {FileServiceName}";
        public bool SupportsContacts => GoogleCapabilities.Any(item => item.Id is "contacts.read" or "contacts.write");
        public string ContactsDefaultStatus { get; set; } = string.Empty;
        public IAsyncRelayCommand? DefaultContactsCommand { get; set; }
        public string CalendarDefaultStatus { get; set; } = string.Empty;
        public string PreferredCalendarStatus { get; set; } = string.Empty;
        public IAsyncRelayCommand? DefaultCalendarCommand { get; set; }
        public IAsyncRelayCommand? LoadCalendarsCommand { get; set; }
        public IAsyncRelayCommand? SaveDefaultCalendarCommand { get; set; }
        public IRelayCommand? CancelCapabilityChangesCommand { get; set; }
        public System.Collections.ObjectModel.ObservableCollection<IntegrationCalendarChoice> Calendars { get; } = [];
        [ObservableProperty] private IntegrationCalendarChoice? selectedCalendar;
        public string GrantedAccessStatus { get; set; } = string.Empty;
        public string EnabledAccessStatus { get; set; } = string.Empty;
        public string MissingConsentStatus { get; set; } = string.Empty;
        public string GoogleStatus { get; set; } = string.Empty;
        public string GmailDefaultStatus { get; set; } = string.Empty;
        public string DriveDefaultStatus { get; set; } = string.Empty;
        public bool ReconnectRequired { get; set; }
        public bool CanReconnectGoogle { get; set; } = true;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanEditGoogleCapabilities), nameof(CanDisconnect))]
        private bool isPermissionWritePending;
        public bool CanEditGoogleCapabilities => CanReconnectGoogle && !IsPermissionWritePending;
        public string DisconnectLabel { get; set; } = "Disconnect";
        public bool CanDefaultGmail { get; set; }
        public bool CanDefaultDrive { get; set; }
        public IAsyncRelayCommand? SaveGoogleCapabilitiesCommand { get; set; }
        public IAsyncRelayCommand? ReconnectGoogleCommand { get; set; }
        public IAsyncRelayCommand? DefaultGmailCommand { get; set; }
        public IAsyncRelayCommand? DefaultDriveCommand { get; set; }

        public bool CanDisconnect => !IsDisconnecting && !IsPermissionWritePending;

        public bool IsAppInstallation => string.Equals(AuthType, "app_installation", StringComparison.OrdinalIgnoreCase);

        public bool IsAppOAuth => string.Equals(AuthType, "app_oauth", StringComparison.OrdinalIgnoreCase);

        public bool IsOAuth =>
            string.IsNullOrEmpty(AuthType) ||
            string.Equals(AuthType, "oauth", StringComparison.OrdinalIgnoreCase) ||
            IsAppOAuth;

        public string AccountTypeBadge => AccountType == "Organization" ? "Org" : "Personal";
        public string AccountTypeTooltip => AccountType == "Organization" ? "Organization account" : "Personal account";
        public bool HasAccountType => !string.IsNullOrEmpty(AccountType);

        public string AuthTypeBadge
        {
            get
            {
                if (IsAppInstallation)
                    return "App Installation";

                if (IsAppOAuth)
                    return "App OAuth";

                return "OAuth";
            }
        }

        public string AuthTypeTooltip
        {
            get
            {
                if (IsAppInstallation)
                    return "Installed via GitHub App";

                if (IsAppOAuth)
                    return "GitHub App OAuth (used to discover installations)";

                return "Connected via OAuth";
            }
        }

        // UPDATED: also requires ListInstallationsCommand to exist
        public bool CanListInstallations => !IsListingInstallations && ListInstallationsCommand != null;

        partial void OnAccountUsernameChanged(string value)
        {
            OnPropertyChanged(nameof(Initials));
        }

        partial void OnConnectedAtChanged(string value)
        {
            OnPropertyChanged(nameof(ConnectedAtShortLabel));
        }

        partial void OnScopesChanged(string[] value)
        {
            OnPropertyChanged(nameof(TopScopes));
            OnPropertyChanged(nameof(MoreScopesCount));
            OnPropertyChanged(nameof(HasMoreScopes));
            OnPropertyChanged(nameof(MoreScopesLabel));
            OnPropertyChanged(nameof(ScopesTooltipString));
        }

        partial void OnIsPrimaryChanged(bool value)
        {
            OnPropertyChanged(nameof(ShowPrimaryBadge));
            OnPropertyChanged(nameof(ShowSetPrimary));
        }

        partial void OnIsDisconnectingChanged(bool value)
        {
            OnPropertyChanged(nameof(CanDisconnect));
        }

        partial void OnIsListingInstallationsChanged(bool value)
        {
            OnPropertyChanged(nameof(CanListInstallations));
        }

        private static string MakeInitials(string username)
        {
            if (string.IsNullOrWhiteSpace(username))
                return "AC";

            username = username.Trim();

            if (username.Contains('@'))
                username = username.Split('@')[0];

            var chars = username.Where(char.IsLetterOrDigit).Take(2).ToArray();

            if (chars.Length == 0)
                return username.Substring(0, Math.Min(2, username.Length)).ToUpperInvariant();

            return new string(chars).ToUpperInvariant();
        }
    }
}
