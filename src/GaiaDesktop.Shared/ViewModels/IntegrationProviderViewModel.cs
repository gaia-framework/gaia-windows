using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;

namespace GaiaDesktop.Shared.ViewModels
{
    public partial class IntegrationProviderViewModel : ObservableObject
    {
        public IntegrationProviderViewModel()
        {
            Accounts.CollectionChanged += Accounts_CollectionChanged;
            DiscoveryAccounts.CollectionChanged += DiscoveryAccounts_CollectionChanged;
            GoogleCapabilities.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CapabilityGroups));
        }

        [ObservableProperty] private string providerKey = string.Empty;
        [ObservableProperty] private string displayName = string.Empty;
        [ObservableProperty] private string description = string.Empty;

        // Brand styling as hex so Shared project stays UI-agnostic
        [ObservableProperty] private string brandHex = string.Empty;
        [ObservableProperty] private string providerInitials = string.Empty;

        [ObservableProperty] private bool isConnecting;
        [ObservableProperty] private bool isInstallingApp;

        // GitHub App Discovery state
        [ObservableProperty] private bool isEnablingDiscovery;

        public ObservableCollection<IntegrationAccountViewModel> Accounts { get; } = new();

        // app_oauth credentials live here (NOT shown in main accounts list)
        public ObservableCollection<IntegrationAccountViewModel> DiscoveryAccounts { get; } = new();

        public IAsyncRelayCommand? ConnectNewAccountCommand { get; set; }

        public IAsyncRelayCommand? InstallAppCommand { get; set; }

        public IAsyncRelayCommand? EnableDiscoveryCommand { get; set; }
        public string AccountLoadError { get; set; } = string.Empty;
        public bool HasAccountLoadError => !string.IsNullOrEmpty(AccountLoadError);
        public IAsyncRelayCommand? RetryAccountsCommand { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowDetails))]
        [NotifyPropertyChangedFor(nameof(ShowSummary))]
        [NotifyPropertyChangedFor(nameof(ShowSummaryStatus))]
        private bool isDetailOpen;

        [ObservableProperty] private bool isVisibleInNavigation = true;

        public bool ShowDetails => !IsManagedProvider || IsDetailOpen;
        public bool ShowSummary => IsManagedProvider && !IsDetailOpen;
        public string HeaderLabel
        {
            get
            {
                if (IsManagedProvider)
                {
                    if (IsGoogle)
                        return "Google";

                    return "Microsoft";
                }

                return DisplayName;
            }
        }
        public string ManageLabel => $"{(HasAccounts || HasAccountLoadError ? "Manage" : "Connect")} {(IsGoogle ? "Google" : "Microsoft")}";
        public string SummaryStatus
        {
            get
            {
                if (HasAccountLoadError)
                    return "Account status unavailable";

                if (ManagedAuthorizationUnavailable)
                    return "New authorization is unavailable. Existing connections can still be managed.";

                if (Accounts.Any(account => account.ReconnectRequired))
                    return "Reconnect required";

                return string.Empty;
            }
        }
        public bool HasSummaryStatus => SummaryStatus.Length > 0;
        public bool ShowSummaryStatus => ShowSummary && HasSummaryStatus;

        public bool AuthorizationEnabled { get; set; }
        public bool ManagedAuthorizationUnavailable => IsManagedProvider && !AuthorizationEnabled;
        public bool IsGoogle => ProviderKey == "google";
        public bool IsManagedProvider => ProviderKey is "google" or "microsoft";
        public bool IsNotGoogle => !IsManagedProvider;
        public ObservableCollection<GoogleCapabilityViewModel> GoogleCapabilities { get; } = [];
        public System.Collections.Generic.IReadOnlyList<IntegrationCapabilityGroup> CapabilityGroups => IntegrationCapabilityGroup.Create(GoogleCapabilities);
        public const string GooglePrivacyDisclosure = "Google integrations are separate from signing in to GAIA. Select only the access you want. When you use Gmail or Drive tools, requested content is sent to your selected AI provider and retained in conversation history. It may be saved as memory or recalled in later chats according to your existing memory and conversation recall settings. Every Gmail send requires your approval. Google credentials stay on GAIA’s backend. Disconnect to remove GAIA’s access. Disconnecting does not delete previous conversation history or saved memories.";
        public string PrivacyDisclosure
        {
            get
            {
                if (IsManagedProvider)
                    return $"{DisplayName} connections are separate from signing in to GAIA. Requested email, files and calendar content goes to your selected AI provider and remains in conversation history. Existing memory and recall settings apply. Every email send and calendar change requires approval of exact details. Credentials stay on the backend. Disconnect removes future access; previous history and saved memories remain. Calendar changes require review of identity, before and after values, recurrence and notification choices." + (IsGoogle ? " Google revocation may also affect other grants in the same GAIA Google project." : " Personal and work or school Microsoft accounts are supported; organization consent policies apply.");

                return string.Empty;
            }
        }

        public bool HasAccounts => Accounts.Count > 0;
        public bool HasNoAccounts => !HasAccountLoadError && Accounts.Count == 0;

        public string AccountsCountLabel
        {
            get
            {
                if (HasAccountLoadError)
                    return "Status unavailable";

                if (Accounts.Count == 1)
                    return "1 account";

                return $"{Accounts.Count} accounts";
            }
        }

        public bool HasPrimary => Accounts.Any(a => a.IsPrimary);
        public string? PrimaryAccountUsername => Accounts.FirstOrDefault(a => a.IsPrimary)?.AccountUsername;

        public bool IsInstallAppSupported => string.Equals(ProviderKey, "github", System.StringComparison.OrdinalIgnoreCase);

        public bool IsDiscoverySupported => string.Equals(ProviderKey, "github", System.StringComparison.OrdinalIgnoreCase);

        public bool HasDiscoveryAccounts => DiscoveryAccounts.Count > 0;

        private void Accounts_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            // Track IsPrimary changes so chips update without requiring reload
            if (e.OldItems != null)
            {
                foreach (var item in e.OldItems.OfType<IntegrationAccountViewModel>())
                    item.PropertyChanged -= Account_PropertyChanged;
            }

            if (e.NewItems != null)
            {
                foreach (var item in e.NewItems.OfType<IntegrationAccountViewModel>())
                    item.PropertyChanged += Account_PropertyChanged;
            }

            RaiseComputed();
        }

        private void DiscoveryAccounts_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            RaiseComputed();
        }

        private void Account_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IntegrationAccountViewModel.IsPrimary))
                RaiseComputed();
        }

        public void RaiseComputed()
        {
            OnPropertyChanged(nameof(HasAccounts));
            OnPropertyChanged(nameof(HasNoAccounts));
            OnPropertyChanged(nameof(AccountsCountLabel));
            OnPropertyChanged(nameof(HasPrimary));
            OnPropertyChanged(nameof(PrimaryAccountUsername));
            OnPropertyChanged(nameof(HasDiscoveryAccounts));
            OnPropertyChanged(nameof(ManageLabel));
            OnPropertyChanged(nameof(SummaryStatus));
            OnPropertyChanged(nameof(HasSummaryStatus));
            OnPropertyChanged(nameof(ShowSummaryStatus));
        }
    }
}
