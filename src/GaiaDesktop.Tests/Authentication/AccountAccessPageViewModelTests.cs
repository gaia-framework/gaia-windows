using Gaia.Sdk.Contracts.Dto.Auth;
using Gaia.Sdk.Contracts.Dto.Users;
using GaiaDesktop.Shared.Services.Auth;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed class AccountAccessPageViewModelTests
{
    [Fact]
    public async Task LoadAsync_SeparatesSignInMethodsAndConnectedAccountsWithIdentityDetails()
    {
        var linkedAt = new DateTimeOffset(2026, 8, 22, 12, 0, 0, TimeSpan.Zero);
        var user = new CurrentUserDto
        {
            Id = "user-1",
            Name = "Alex Example",
            Email = "alex@example.com",
            Identities =
            [
                new UserIdentityDto
                {
                    Id = "google-1",
                    Provider = "google",
                    ProviderUserId = "google-sub-1",
                    ProviderDisplayName = "Alex Work",
                    Email = "alex@work.example",
                    CreatedAt = linkedAt,
                },
                new UserIdentityDto
                {
                    Id = "google-2",
                    Provider = "google",
                    ProviderUserId = "google-sub-2",
                    ProviderUsername = "alex.personal",
                    Email = "alex@gmail.example",
                    CreatedAt = linkedAt,
                },
                new UserIdentityDto
                {
                    Id = "discord-1",
                    Provider = "discord",
                    ProviderUserId = "discord-user-1",
                    ProviderUsername = "alex_012",
                    ProviderDisplayName = "Alex",
                    CreatedAt = linkedAt,
                },
            ],
        };
        var viewModel = new AccountAccessPageViewModel(
            new AuthServiceFake(user),
            new AccountAccessServiceFake(),
            new NotificationServiceFake(),
            new LoggerServiceFake());

        await viewModel.LoadAsync();

        Assert.Equal(["email", "msentra", "apple", "google"], viewModel.SignInMethods.Select(item => item.Key));
        Assert.Equal(["discord", "slack", "telegram"], viewModel.ConnectedAccounts.Select(item => item.Key));

        var google = Assert.Single(viewModel.SignInMethods, item => item.Key == "google");
        Assert.Equal("2 linked accounts", google.StatusText);
        Assert.Equal("Alex Work", google.LinkedIdentities[0].AccountLabel);
        Assert.Equal("alex@work.example", google.LinkedIdentities[0].ReferenceLabel);

        var discord = Assert.Single(viewModel.ConnectedAccounts, item => item.Key == "discord");
        Assert.Equal("1 linked account", discord.StatusText);
        Assert.Equal("alex_012", discord.LinkedIdentities[0].ReferenceLabel);
    }

    [Fact]
    public async Task LinkProviderAsync_ShowsExpectedIdentityConflictWithoutThrowing()
    {
        var notification = new NotificationServiceFake();
        var accountAccess = new AccountAccessServiceFake(IdentityLinkResult.Failure(
            "identity_link_conflict",
            "This Apple account is already linked to another GAIA account. Sign in with that account or unlink it there before linking it here."));
        var viewModel = new AccountAccessPageViewModel(
            new AuthServiceFake(new CurrentUserDto { Id = "user-1", Name = "Alex", Email = "alex@example.com" }),
            accountAccess,
            notification,
            new LoggerServiceFake());

        await viewModel.LinkProviderAsync("apple");

        Assert.Contains("already linked to another GAIA account", viewModel.ErrorMessage, StringComparison.Ordinal);
        Assert.Null(notification.LastMessage);
        Assert.False(viewModel.IsProviderLinkActive);
    }

    [Fact]
    public async Task LinkProviderAsync_ShowsSuccessfulLinkOnlyInThePageInfoBar()
    {
        var notification = new NotificationServiceFake();
        var viewModel = new AccountAccessPageViewModel(
            new AuthServiceFake(new CurrentUserDto { Id = "user-1", Name = "Alex", Email = "alex@example.com" }),
            new AccountAccessServiceFake(IdentityLinkResult.Success),
            notification,
            new LoggerServiceFake());

        await viewModel.LinkProviderAsync("msentra");

        Assert.Equal("Microsoft linked successfully.", viewModel.SuccessMessage);
        Assert.False(viewModel.HasError);
        Assert.Null(notification.LastMessage);
    }

    internal sealed class AuthServiceFake(CurrentUserDto user) : IAuthService
    {
        public Task InitializeAsync() => Task.CompletedTask;
        public Task<string> SignInAsync(InteractiveLoginMethod? loginMethod = null) => throw new NotSupportedException();
        public void CancelSignIn() { }
        public Task<string> RefreshTokenAsync() => throw new NotSupportedException();
        public Task<IReadOnlyList<AuthorizationSessionDto>> ListAuthorizationSessionsAsync() =>
            Task.FromResult<IReadOnlyList<AuthorizationSessionDto>>([]);
        public Task RevokeAuthorizationSessionAsync(string sessionId) => throw new NotSupportedException();
        public Task<int> RevokeOtherAuthorizationSessionsAsync() => throw new NotSupportedException();
        public Task<int> RevokeAllAuthorizationSessionsAsync() => throw new NotSupportedException();
        public Task<CurrentUserDto> GetCurrentUserAsync() => Task.FromResult(user);
        public Task<AccountEmailChangeStatusDto> GetAccountEmailChangeStatusAsync() =>
            Task.FromResult(new AccountEmailChangeStatusDto());
        public Task<AccountEmailChangeStatusDto> RequestAccountEmailChangeAsync(string newEmail) => throw new NotSupportedException();
        public Task<AccountEmailChangeStatusDto> ResendAccountEmailChangeAsync() => throw new NotSupportedException();
        public Task CancelAccountEmailChangeAsync() => throw new NotSupportedException();
        public Task LogoutAsync() => throw new NotSupportedException();
    }

    private sealed class AccountAccessServiceFake(IdentityLinkResult? linkResult = null) : IAccountAccessService
    {
        public Task<IdentityLinkResult> LinkIdentityAsync(string provider, CancellationToken cancellationToken = default) =>
            Task.FromResult(linkResult ?? IdentityLinkResult.Success);
        public Task AddEmailSignInMethodAsync(string email, string password, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AccountEmailChangeStatusDto> RequestAccountEmailChangeAsync(string newEmail, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UnlinkIdentityAsync(string identityId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RevokeAuthenticatorAsync(string authenticatorId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task EnrollPasskeyAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TotpStatusDto> GetTotpStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(new TotpStatusDto());
        public Task<StartTotpEnrollmentDto> StartTotpEnrollmentAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CompleteTotpEnrollmentDto> CompleteTotpEnrollmentAsync(string challengeToken, string code, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DisableTotpAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RegenerateTotpRecoveryCodesDto> RegenerateTotpRecoveryCodesAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class NotificationServiceFake : IInAppNotificationService
    {
        public string? LastMessage { get; private set; }
        public void Display(string message, int duration = 3000) => LastMessage = message;
    }

    private sealed class LoggerServiceFake : ILoggerService
    {
        public void Debug(string message) { }
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message) { }
        public void Error(Exception ex, string message) { }
        public void Fatal(string message) { }
        public void Fatal(Exception ex, string message) { }
    }
}
