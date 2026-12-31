using System.Reflection;
using Gaia.Sdk.Auth;
using Gaia.Sdk.Contracts.Dto.Auth;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Services.Authentication;
using GaiaDesktop.Services.Common;
using Stub = GaiaDesktop.Tests.ChatImageDraftSettingsTests.InterfaceStub;

namespace GaiaDesktop.Tests.Authentication;

public sealed class SessionRefreshResponseTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task MissingAccessTokenLeavesTheCurrentSessionIntact(string? access)
    {
        var storage = new AuthorizationStateTests.Storage();
        var state = new AuthorizationState(storage);
        var before = state.Capture();
        var notifications = 0;
        state.Changed += () => notifications++;

        var response = access == null ? null : new AuthResponseDto
        {
            AccessToken = access,
            RefreshToken = "unexpected",
            ExpiresIn = 300
        };

        var auth = DispatchProxy.Create<IAuthClient, Stub>();
        ((Stub)auth).Handler = (_, _) => Task.FromResult(response);
        var logger = DispatchProxy.Create<ILoggerService, Stub>();
        using var refresh = new GaiaSdkAuthRefreshHandler(auth, state, logger);

        Assert.Null(await refresh.RefreshTokenAsync());
        Assert.True(state.IsCurrent(before));
        Assert.Equal(0, notifications);
    }
}
