using System.Net;
using System.Reflection;
using Gaia.Sdk.Auth;
using Gaia.Sdk.Core;
using GaiaDesktop.Services.Authentication;
using GaiaDesktop.Services.Common;
using Gaia.Sdk.Contracts.Dto.Auth;
using GaiaDesktop.Shared.Services.Authentication;
using Gaia.Sdk.Contracts.Services.Common;

namespace GaiaDesktop.Tests;

public sealed class AuthorizationStateTests
{
    [Fact]
    public async Task ConcurrentRefreshesShareOneCommittedRotation()
    {
        var f = new Fixture();
        var first = f.Handler.RefreshTokenAsync();
        var second = f.Handler.RefreshTokenAsync();
        f.Response.SetResult(Tokens("next"));

        Assert.Equal("next", await first);
        Assert.Equal("next", await second);
        Assert.Equal(1, f.Calls);
        Assert.Equal("next-refresh", f.Storage.GetRefreshToken());
        Assert.Equal(1, f.Notifications);
    }

    [Fact]
    public async Task LogoutWinsOverLateRefreshCompletion()
    {
        var f = new Fixture();
        var refreshing = f.Handler.RefreshTokenAsync();
        f.State.Clear();
        f.Response.SetResult(Tokens("late"));

        Assert.Null(await refreshing);
        Assert.Empty(f.Storage.GetToken());
        Assert.Empty(f.Storage.GetRefreshToken());
        Assert.Equal(1, f.Notifications);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewAccountWinsOverOldRefreshSuccessOrRejection(bool rejected)
    {
        var f = new Fixture();
        var refreshing = f.Handler.RefreshTokenAsync();

        Assert.True(f.State.CommitSignIn(f.State.BeginSignIn(), Tokens("new-account")));

        if (rejected)
            f.Response.SetException(new GaiaApiException("expired", HttpStatusCode.Unauthorized));
        else
            f.Response.SetResult(Tokens("old-account"));

        Assert.Null(await refreshing);
        Assert.Equal("new-account", f.Storage.GetToken());
        Assert.Equal("new-account-refresh", f.Storage.GetRefreshToken());
        Assert.Equal(1, f.Notifications);
    }

    [Fact]
    public async Task DisposingDuringRefreshCancelsActiveQueuedAndLateRequestsWithoutCommitting()
    {
        var f = new Fixture();
        var refreshing = f.Handler.RefreshTokenAsync();
        var queued = f.Handler.RefreshTokenAsync();

        f.Handler.Dispose();
        f.Handler.Dispose();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(TimeSpan.FromSeconds(5)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Handler.RefreshTokenAsync().WaitAsync(TimeSpan.FromSeconds(5)));
        f.Response.SetResult(Tokens("late"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refreshing);

        Assert.Equal(1, f.Calls);
        Assert.Equal("original", f.Storage.GetToken());
        Assert.Equal("original-refresh", f.Storage.GetRefreshToken());
        Assert.Equal(0, f.Notifications);
    }

    [Fact]
    public async Task CancelingAQueuedRefreshLeavesTheActiveRotationAndOtherWaitersIntact()
    {
        var f = new Fixture();
        using var cancellation = new CancellationTokenSource();
        var active = f.Handler.RefreshTokenAsync();
        var leaving = f.Handler.RefreshTokenAsync(cancellation.Token);
        var staying = f.Handler.RefreshTokenAsync();

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving.WaitAsync(TimeSpan.FromSeconds(5)));
        f.Response.SetResult(Tokens("next"));

        Assert.Equal("next", await active);
        Assert.Equal("next", await staying);
        Assert.Equal(1, f.Calls);
        Assert.Equal("next-refresh", f.Storage.GetRefreshToken());
        Assert.Equal(1, f.Notifications);
    }

    [Fact]
    public void CancelledSignInAndOldSignInCompletionCannotReplaceCurrentAuthority()
    {
        var f = new Fixture();
        var cancelled = f.State.BeginSignIn();
        f.State.CancelSignIn();

        Assert.False(f.State.CommitSignIn(cancelled, Tokens("cancelled")));

        var old = f.State.BeginSignIn();
        var latest = f.State.BeginSignIn();

        Assert.True(f.State.CommitSignIn(latest, Tokens("latest")));
        Assert.False(f.State.CommitSignIn(old, Tokens("old")));
        Assert.Equal("latest", f.Storage.GetToken());
    }

    [Fact]
    public async Task LogoutClearsLocalAuthorityBeforeWaitingForRemoteRevocation()
    {
        var f = new Fixture();
        var revoke = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var auth = DispatchProxy.Create<IAuthClient, ChatImageDraftSettingsTests.InterfaceStub>();
        ((ChatImageDraftSettingsTests.InterfaceStub)(object)auth).Handler = (method, _) => method.Name == "RevokeTokenAsync" ? revoke.Task : ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);

        using var login = new OAuthDesktopLoginService(auth, new DesktopServerSelection(Path.GetRandomFileName(), ServerDiscovery.ConfirmAsync));
        using var service = new AuthService(login, f.Storage, auth, f.Handler, null!, null!, f.Logger, f.State, null!);
        var logout = service.LogoutAsync();

        Assert.False(logout.IsCompleted);
        Assert.Empty(f.Storage.GetToken());
        f.State.CommitSignIn(f.State.BeginSignIn(), Tokens("next-account"));
        revoke.SetException(new HttpRequestException("offline"));
        await logout;

        Assert.Equal("next-account", f.Storage.GetToken());
    }

    [Fact]
    public async Task FailedRefreshPersistenceInvalidatesThePartialCredentialAndNotifiesSockets()
    {
        var f = new Fixture();
        f.Storage.FailSave = true;

        var refreshing = f.Handler.RefreshTokenAsync();
        f.Response.SetResult(Tokens("next"));

        Assert.Null(await refreshing);
        Assert.Empty(f.Storage.GetToken());
        Assert.Empty(f.Storage.GetRefreshToken());
        Assert.Equal(1, f.Notifications);
        Assert.Equal(1, f.State.Generation);
    }

    private static AuthResponseDto Tokens(string value) => new()
    {
        AccessToken = value,
        RefreshToken = value + "-refresh",
        ExpiresIn = 300
    };

    private sealed class Fixture
    {
        public Storage Storage { get; } = new();

        public AuthorizationState State { get; }

        public GaiaSdkAuthRefreshHandler Handler { get; }

        public ILoggerService Logger { get; } = DispatchProxy.Create<ILoggerService, ChatImageDraftSettingsTests.InterfaceStub>();

        public TaskCompletionSource<AuthResponseDto?> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls, Notifications;

        public Fixture()
        {
            State = new(Storage);
            State.Changed += () => Notifications++;

            var auth = DispatchProxy.Create<IAuthClient, ChatImageDraftSettingsTests.InterfaceStub>();
            ((ChatImageDraftSettingsTests.InterfaceStub)(object)auth).Handler = (method, _) =>
            {
                if (method.Name == "RefreshTokenAsync")
                {
                    Calls++;

                    return Response.Task;
                }

                return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            };
            Handler = new(auth, State, Logger);
        }
    }

    internal sealed class Storage : ITokenStorageService
    {
        public bool FailSave;
        private string access = "original", refresh = "original-refresh";

        public void SaveToken(string token, DateTime expiresAt) => access = token;

        public void SaveRefreshToken(string token)
        {
            refresh = token;

            if (FailSave)
                throw new IOException("storage unavailable");
        }

        public string GetToken() => access;

        public string GetRefreshToken() => refresh;

        public void DeleteToken() => access = "";

        public void DeleteRefreshToken() => refresh = "";

        public bool IsTokenExpired() => false;

        public bool IsCloseToExpiry() => false;
    }
}
