using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Auth;
using Gaia.Sdk.Contracts.Dto.Users;
using GaiaDesktop.Shared.Services.Auth;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed class AccountAccessPageViewModel : ObservableObject, IDisposable
{
    private static readonly (string Key, string Label, string Description, bool External)[] ProviderCatalog =
    [
        ("email", "Email and password", "A verified email identity managed directly by GAIA.", false),
        ("msentra", "Microsoft", "Microsoft identities that can sign in to this GAIA account.", false),
        ("apple", "Apple", "Apple identities that can sign in to this GAIA account.", false),
        ("google", "Google", "Google identities that can sign in to this GAIA account.", false),
        ("discord", "Discord", "Discord accounts connected for GAIA tools and integrations.", true),
        ("slack", "Slack", "Slack accounts connected for GAIA tools and integrations.", true),
        ("telegram", "Telegram", "Telegram accounts connected for GAIA tools and integrations.", true),
    ];

    private readonly IAuthService _authService;
    private readonly IAccountAccessService _accountAccessService;
    private readonly IInAppNotificationService _notifications;
    private readonly ILoggerService _logger;
    private bool _isLoading;
    private bool _isBusy;
    private string _errorMessage = string.Empty;
    private string _successMessage = string.Empty;
    private string _accountName = "Loading...";
    private string _accountEmail = "";
    private string _authenticationLabel = "Authentication unavailable";
    private TotpStatusDto? _totpStatus;
    private AccountEmailChangeStatusDto? _emailChangeStatus;
    private AccountEmailChangeEligibleEmailDto? _selectedEmail;
    private CancellationTokenSource? _providerLinkCancellation;
    private bool _isProviderLinkActive;

    public AccountAccessPageViewModel(IAuthService authService, IAccountAccessService accountAccessService, IInAppNotificationService notifications, ILoggerService logger)
    {
        _authService = authService;
        _accountAccessService = accountAccessService;
        _notifications = notifications;
        _logger = logger;
        SignInMethods = new ObservableCollection<AccountAccessProviderViewModel>();
        ConnectedAccounts = new ObservableCollection<AccountAccessProviderViewModel>();
        Passkeys = new ObservableCollection<UserAuthenticatorDto>();
        Sessions = new ObservableCollection<AuthorizationSessionDto>();
        EligibleEmails = new ObservableCollection<AccountEmailChangeEligibleEmailDto>();
        LoadCommand = new AsyncRelayCommand(LoadAsync);
    }

    public IAsyncRelayCommand LoadCommand { get; }
    public ObservableCollection<AccountAccessProviderViewModel> SignInMethods { get; }
    public ObservableCollection<AccountAccessProviderViewModel> ConnectedAccounts { get; }
    public ObservableCollection<UserAuthenticatorDto> Passkeys { get; }
    public ObservableCollection<AuthorizationSessionDto> Sessions { get; }
    public ObservableCollection<AccountEmailChangeEligibleEmailDto> EligibleEmails { get; }

    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
    public string ErrorMessage { get => _errorMessage; private set { if (SetProperty(ref _errorMessage, value)) OnPropertyChanged(nameof(HasError)); } }
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public string SuccessMessage { get => _successMessage; private set { if (SetProperty(ref _successMessage, value)) OnPropertyChanged(nameof(HasSuccess)); } }
    public bool HasSuccess => !string.IsNullOrWhiteSpace(SuccessMessage);
    public bool IsProviderLinkActive { get => _isProviderLinkActive; private set => SetProperty(ref _isProviderLinkActive, value); }
    public string AccountName { get => _accountName; private set => SetProperty(ref _accountName, value); }
    public string AccountEmail { get => _accountEmail; private set => SetProperty(ref _accountEmail, value); }
    public string AuthenticationLabel { get => _authenticationLabel; private set => SetProperty(ref _authenticationLabel, value); }
    public TotpStatusDto? TotpStatus { get => _totpStatus; private set { if (SetProperty(ref _totpStatus, value)) { OnPropertyChanged(nameof(TotpSummary)); OnPropertyChanged(nameof(IsTotpEnrolled)); } } }
    public bool IsTotpEnrolled => TotpStatus?.Enrolled == true;
    public string TotpSummary => IsTotpEnrolled ? $"Enabled - {TotpStatus!.BackupCodesRemaining} recovery codes remaining" : "Not enabled";
    public AccountEmailChangeStatusDto? EmailChangeStatus { get => _emailChangeStatus; private set { if (SetProperty(ref _emailChangeStatus, value)) OnPropertyChanged(nameof(AccountEmailSummary)); } }
    public AccountEmailChangeEligibleEmailDto? SelectedEmail { get => _selectedEmail; set => SetProperty(ref _selectedEmail, value); }
    public string AccountEmailSummary => EmailChangeStatus?.IsPending == true ? $"Waiting for confirmation: {EmailChangeStatus.Email}" : "No pending change";

    public async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = string.Empty;
        SuccessMessage = string.Empty;
        try
        {
            var userTask = _authService.GetCurrentUserAsync();
            var sessionsTask = _authService.ListAuthorizationSessionsAsync();
            var totpTask = _accountAccessService.GetTotpStatusAsync();
            var emailTask = _authService.GetAccountEmailChangeStatusAsync();
            await Task.WhenAll(userTask, sessionsTask, totpTask, emailTask);

            var user = await userTask;
            AccountName = string.IsNullOrWhiteSpace(user.Name) ? "Name not set" : user.Name;
            AccountEmail = string.IsNullOrWhiteSpace(user.Email) ? "Email unavailable" : user.Email;
            Passkeys.ReplaceWith(user.Authenticators.Where(item =>
                string.Equals(item.Type, "webauthn", StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.Type, "passkey", StringComparison.OrdinalIgnoreCase)));
            Sessions.ReplaceWith(await sessionsTask);
            TotpStatus = await totpTask;
            EmailChangeStatus = await emailTask;
            EligibleEmails.ReplaceWith(EmailChangeStatus.EligibleEmails);
            SelectedEmail = EligibleEmails.FirstOrDefault();
            var current = Sessions.FirstOrDefault(item => item.Current);
            AuthenticationLabel = current?.AuthenticationLabel ?? "Authentication unavailable";
            RebuildProviderGroups(user.Identities);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to load Account Access.");
            ErrorMessage = "Account Access is unavailable. Check your connection and try again.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task LinkProviderAsync(string provider)
    {
        if (IsBusy) return;
        IsBusy = true;
        IsProviderLinkActive = true;
        ErrorMessage = string.Empty;
        SuccessMessage = string.Empty;
        _providerLinkCancellation = new CancellationTokenSource();
        try
        {
            var result = await _accountAccessService.LinkIdentityAsync(provider, _providerLinkCancellation.Token);
            if (!result.Succeeded)
            {
                ErrorMessage = result.Message ?? $"{FormatProvider(provider)} could not be linked.";
                return;
            }
            await LoadAsync();
            SuccessMessage = $"{FormatProvider(provider)} linked successfully.";
        }
        catch (OperationCanceledException)
        {
            _notifications.Display("Account linking canceled.");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Account Access provider linking failed.");
            ErrorMessage = ex.Message;
        }
        finally
        {
            _providerLinkCancellation.Dispose();
            _providerLinkCancellation = null;
            IsProviderLinkActive = false;
            IsBusy = false;
        }
    }

    public void CancelProviderLink() => _providerLinkCancellation?.Cancel();

    public Task AddEmailSignInMethodAsync(string email, string password) =>
        RunMutationAsync(async () =>
        {
            await _accountAccessService.AddEmailSignInMethodAsync(email, password);
            _notifications.Display("Confirmation sent. Verify the address before using email sign-in.");
        });

    public Task UnlinkIdentityAsync(string identityId) => RunMutationAsync(() => _accountAccessService.UnlinkIdentityAsync(identityId));
    public Task RevokePasskeyAsync(string authenticatorId) => RunMutationAsync(() => _accountAccessService.RevokeAuthenticatorAsync(authenticatorId));
    public Task EnrollPasskeyAsync() => RunMutationAsync(async () =>
    {
        await _accountAccessService.EnrollPasskeyAsync();
        _notifications.Display("Passkey added successfully.");
    });
    public Task RevokeSessionAsync(string sessionId) => RunMutationAsync(() => _authService.RevokeAuthorizationSessionAsync(sessionId));

    public Task<StartTotpEnrollmentDto> StartTotpEnrollmentAsync() => _accountAccessService.StartTotpEnrollmentAsync();

    public async Task<CompleteTotpEnrollmentDto> CompleteTotpEnrollmentAsync(string challengeToken, string code)
    {
        var result = await _accountAccessService.CompleteTotpEnrollmentAsync(challengeToken, code);
        await LoadAsync();
        return result;
    }

    public Task DisableTotpAsync() => RunMutationAsync(() => _accountAccessService.DisableTotpAsync());

    public Task RequestEmailChangeAsync() => SelectedEmail is null
        ? Task.CompletedTask
        : RunMutationAsync(() => _authService.RequestAccountEmailChangeAsync(SelectedEmail.Email));

    public Task ResendEmailChangeAsync() => RunMutationAsync(() => _authService.ResendAccountEmailChangeAsync());

    public Task CancelEmailChangeAsync() => RunMutationAsync(() => _authService.CancelAccountEmailChangeAsync());

    public async Task<RegenerateTotpRecoveryCodesDto?> RegenerateRecoveryCodesAsync()
    {
        RegenerateTotpRecoveryCodesDto? result = null;
        await RunMutationAsync(async () => { result = await _accountAccessService.RegenerateTotpRecoveryCodesAsync(); });
        return result;
    }

    private async Task RunMutationAsync(Func<Task> action)
    {
        if (IsBusy) return;
        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            await action();
            await LoadAsync();
        }
        catch (OperationCanceledException)
        {
            _notifications.Display("Account Access action canceled.");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Account Access action failed.");
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RebuildProviderGroups(IReadOnlyList<UserIdentityDto> identities)
    {
        SignInMethods.Clear();
        ConnectedAccounts.Clear();
        foreach (var provider in ProviderCatalog)
        {
            var linked = identities.Where(item => string.Equals(item.Provider, provider.Key, StringComparison.OrdinalIgnoreCase)).ToList();
            var item = new AccountAccessProviderViewModel(provider.Key, provider.Label, provider.Description, provider.External, linked);
            (provider.External ? ConnectedAccounts : SignInMethods).Add(item);
        }
    }

    private static string FormatProvider(string provider) => ProviderCatalog.FirstOrDefault(item => item.Key == provider).Label ?? provider;

    public void Dispose()
    {
        _providerLinkCancellation?.Cancel();
        _providerLinkCancellation?.Dispose();
        _providerLinkCancellation = null;
    }
}

public sealed record AccountAccessProviderViewModel(
    string Key,
    string Label,
    string Description,
    bool IsExternal,
    IReadOnlyList<UserIdentityDto> LinkedIdentities)
{
    public int LinkedCount => LinkedIdentities.Count;
    public bool IsLinked => LinkedCount > 0;
    public bool HasNoLinkedIdentities => !IsLinked;
    public string StatusText
    {
        get
        {
            if (IsLinked)
                return (LinkedCount == 1 ? "1 linked account" : $"{LinkedCount} linked accounts");

            return "Not linked";
        }
    }
    public string ActionLabel
    {
        get
        {
            if (Key == "email")
                return (IsLinked ? "Linked" : "Add email sign-in");

            if (IsLinked)
                return "Link another";

            return "Link account";
        }
    }
    public bool CanLink => Key != "email" || !IsLinked;
}

internal static class ObservableCollectionExtensions
{
    public static void ReplaceWith<T>(this ObservableCollection<T> target, IEnumerable<T> source)
    {
        target.Clear();
        foreach (var item in source) target.Add(item);
    }
}
