using System.Net;
using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Auth;
using Gaia.Sdk.Contracts.Services.Common;
using Gaia.Sdk.Auth;
using Gaia.Sdk.Users;
using Gaia.Sdk.Core;
using GaiaDesktop.Services.Authentication;
using Xunit;

namespace GaiaDesktop.Tests;

public sealed class AccountStepUpTests : IDisposable
{
    private const string Website = "https://chat.example.test";
    private readonly string profilePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");

    private DesktopServerSelection Selection(bool connected)
    {
        if (connected)
        {
            var profile = new ServerProfile(Website, Website, Website + "/api/v1");
            File.WriteAllText(profilePath, JsonSerializer.Serialize(new DesktopServerSelection.SelectedServer(profile, Guid.NewGuid())));
        }
        return new DesktopServerSelection(profilePath, ServerDiscovery.ConfirmAsync);
    }

    public void Dispose() => File.Delete(profilePath);

    [Fact]
    public async Task MissingServerStopsLoginAndMicrosoftLinkingBeforeNetworkOrBrowser()
    {
        var selection = Selection(false);
        using var service = new AccountAccessService(null!, null!, null!, selection);
        var result = await service.LinkIdentityAsync("msentra");
        Assert.False(result.Succeeded);
        Assert.Equal("server_required", result.ErrorCode);
        using var login = new OAuthDesktopLoginService(null!, selection);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => login.SignInAsync());
        Assert.Contains("server", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("msentra", true)]
    [InlineData(null, true)]
    [InlineData("google", false)]
    public async Task MicrosoftLinkChecksTheProviderOnTheLoopbackReturn(string? returnedProvider, bool shouldSucceed)
    {
        var account = DispatchProxy.Create<IAccountAccessClient, ChatImageDraftSettingsTests.InterfaceStub>();
        string? callback = null;
        ((ChatImageDraftSettingsTests.InterfaceStub)(object)account).Handler = (method, args) =>
        {
            Assert.Equal(nameof(IAccountAccessClient.StartIdentityLinkAsync), method.Name);
            Assert.Equal("msentra", args![0]);
            callback = Assert.IsType<string>(args[1]);
            var uri = new Uri(callback);
            Assert.True(uri.IsLoopback);
            Assert.Equal("/account-access/callback", uri.AbsolutePath);
            Assert.Contains("native_mode=self_hosted", uri.Query);
            Assert.Contains("client_state=", uri.Query);
            return Task.FromResult(new IdentityLinkStartDto { Provider = "msentra", Flow = "hosted_provider", AuthorizationUrl = Website + "/account-access/microsoft/link" });
        };

        using var browser = new HttpClient();
        Task<HttpResponseMessage>? response = null;
        void Open(string address)
        {
            Assert.Equal(Website + "/account-access/microsoft/link", address);
            var providerQuery = returnedProvider is null ? string.Empty : "&linkProvider=" + returnedProvider;
            response = browser.GetAsync(callback + providerQuery + "&linkStatus=success");
        }
        var logger = DispatchProxy.Create<ILoggerService, ChatImageDraftSettingsTests.InterfaceStub>();
        using var service = new AccountAccessService(account, null!, logger, Selection(true), null, Open);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        if (shouldSucceed)
            Assert.True((await service.LinkIdentityAsync("msentra", timeout.Token)).Succeeded);
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.LinkIdentityAsync("msentra", timeout.Token));

        using var page = await response!;
        Assert.Equal(shouldSucceed ? HttpStatusCode.OK : HttpStatusCode.BadRequest, page.StatusCode);
    }

    [Theory]
    [InlineData("msentra", "native_credential", Website)]
    [InlineData("msentra", "provider_redirect", Website)]
    [InlineData("google", "hosted_provider", Website)]
    [InlineData("msentra", "hosted_provider", "https://other.example.test")]
    public async Task MicrosoftLinkRejectsAnUnexpectedFlowOrHostBeforeOpeningTheBrowser(string provider, string flow, string url)
    {
        var account = DispatchProxy.Create<IAccountAccessClient, ChatImageDraftSettingsTests.InterfaceStub>();
        ((ChatImageDraftSettingsTests.InterfaceStub)(object)account).Handler = (method, _) =>
        {
            Assert.Equal(nameof(IAccountAccessClient.StartIdentityLinkAsync), method.Name);
            return Task.FromResult(new IdentityLinkStartDto { Provider = provider, Flow = flow, AuthorizationUrl = url });
        };
        var logger = DispatchProxy.Create<ILoggerService, ChatImageDraftSettingsTests.InterfaceStub>();
        using var service = new AccountAccessService(account, null!, logger, Selection(true), null, _ => Assert.Fail("Unexpected browser launch"));
        var error = await Record.ExceptionAsync(() => service.LinkIdentityAsync("msentra"));
        Assert.True(error is InvalidOperationException or InvalidDataException);
    }

    [Fact]
    public async Task RetriesOnlyTheChallengedActionWithTheReturnedProof()
    {
        var attempts = new List<string?>();
        var result = await AccountStepUp.RunAsync(proof =>
        {
            attempts.Add(proof);
            return proof == null ? Task.FromException<int>(Challenge()) : Task.FromResult(42);
        }, () => Task.FromResult("single-use-proof"), default);
        Assert.Equal(42, result);
        Assert.Equal(new string?[] { null, "single-use-proof" }, attempts);
    }

    [Fact]
    public async Task ASecondChallengeIsReturnedWithoutAnotherBrowserAttempt()
    {
        var attempts = 0;
        await Assert.ThrowsAsync<GaiaApiException>(() => AccountStepUp.RunAsync(
            _ => Task.FromException(Challenge()),
            () => { attempts++; return Task.FromResult("proof"); }, default));
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task NormalSuccessAndUnrelatedDenialsNeverOpenTheBrowser()
    {
        static Task<string> Unexpected() => throw new InvalidOperationException();
        await AccountStepUp.RunAsync(_ => Task.CompletedTask, Unexpected, default);
        var forbidden = new GaiaApiException("Denied", HttpStatusCode.Forbidden, "permission_denied");
        Assert.Same(forbidden, await Assert.ThrowsAsync<GaiaApiException>(() =>
            AccountStepUp.RunAsync(_ => Task.FromException(forbidden), Unexpected, default)));
    }

    [Fact]
    public async Task CancelingVerificationDoesNotRepeatTheMutation()
    {
        using var cancellation = new CancellationTokenSource();
        var attempts = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AccountStepUp.RunAsync(
            _ => { attempts++; return Task.FromException(Challenge()); },
            () => { cancellation.Cancel(); return Task.FromResult("proof"); }, cancellation.Token));
        Assert.Equal(1, attempts);
    }

    [Theory]
    [InlineData("identity_linking", nameof(IUsersClient.UnlinkIdentityAsync))]
    [InlineData("account_email_change", nameof(IUsersClient.RequestAccountEmailChangeAsync))]
    [InlineData("totp_disable", nameof(IAccountAccessClient.DisableTotpAsync))]
    [InlineData("totp_recovery_codes_regeneration", nameof(IAccountAccessClient.RegenerateTotpRecoveryCodesAsync))]
    public async Task DesktopRequestsTheMatchingActionAndStopsWhenVerificationIsUnavailable(string action, string operation)
    {
        var calls = new List<string>();
        var unavailable = new GaiaApiException("Passkeys unavailable", HttpStatusCode.Forbidden, "passkeys_disabled");
        object? Handle(MethodInfo method, object?[]? args)
        {
            calls.Add(method.Name);
            if (method.Name == nameof(IAccountAccessClient.StartHostedPasskeyAccountAccessAsync))
            {
                Assert.Equal(action, args![0]);
                var callback = new Uri(Assert.IsType<string>(args[1]));
                Assert.True(callback.IsLoopback);
                Assert.Equal("/account-access/callback", callback.AbsolutePath);
                throw unavailable;
            }
            Assert.Equal(operation, method.Name);
            throw Challenge();
        }

        var account = DispatchProxy.Create<IAccountAccessClient, ChatImageDraftSettingsTests.InterfaceStub>();
        var users = DispatchProxy.Create<IUsersClient, ChatImageDraftSettingsTests.InterfaceStub>();
        ((ChatImageDraftSettingsTests.InterfaceStub)(object)account).Handler = Handle;
        ((ChatImageDraftSettingsTests.InterfaceStub)(object)users).Handler = Handle;
        using var service = new AccountAccessService(account, users, null!, Selection(true));
        var error = await Assert.ThrowsAsync<GaiaApiException>(() => action switch
        {
            "identity_linking" => service.UnlinkIdentityAsync("identity"),
            "account_email_change" => service.RequestAccountEmailChangeAsync("new@example.test"),
            "totp_disable" => service.DisableTotpAsync(),
            _ => service.RegenerateTotpRecoveryCodesAsync()
        });
        Assert.Same(unavailable, error);
        Assert.Equal(new[] { operation, nameof(IAccountAccessClient.StartHostedPasskeyAccountAccessAsync) }, calls);
    }

    private static GaiaApiException Challenge() => new("Verify", HttpStatusCode.Forbidden, "assurance_required");
}
