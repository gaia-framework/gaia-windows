using Gaia.Sdk.Auth;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Auth;
using GaiaDesktop.Shared.Services.Auth;
using GaiaDesktop.Shared.Services.Authentication;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using System.Net;
using GaiaDesktop.Services.Authentication;

namespace GaiaDesktop.Services.Common;

public sealed class GaiaSdkEndpointProvider : IGaiaEndpointProvider
{
    private readonly IAppSettingsService _appSettingsService;

    private readonly DesktopServerSelection _selection;

    public GaiaSdkEndpointProvider(IAppSettingsService appSettingsService, DesktopServerSelection selection)
    {
        _appSettingsService = appSettingsService;
        _selection = selection;
    }

    public string? ConfirmedIssuer => _selection.Current?.Profile.Issuer;

    public string ApiBaseUrl => _appSettingsService.ApiBaseUrl;
}

public sealed class GaiaSdkTokenProvider : IGaiaTokenProvider, IGaiaAuthorizationNotifications
{
    private readonly AuthorizationState state;

    public GaiaSdkTokenProvider(AuthorizationState state)
    {
        this.state = state;
    }

    public string? GetAccessToken() => state.AccessToken;

    public long AuthorizationGeneration => state.Generation;

    public event Action? AuthorizationChanged
    {
        add => state.Changed += value;
        remove => state.Changed -= value;
    }
}

public sealed class GaiaSdkAuthRefreshHandler : IGaiaAuthRefreshHandler, IDisposable
{
    private readonly IAuthClient _authClient;
    private readonly DesktopServerSelection? _selection;
    private readonly AuthorizationState _authorization;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _lifetimeToken;
    private readonly ILoggerService _loggerService;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private int _disposed;

    public GaiaSdkAuthRefreshHandler(IAuthClient authClient, AuthorizationState authorization, ILoggerService loggerService,
        DesktopServerSelection? selection = null)
    {
        _authClient = authClient;
        _lifetimeToken = _lifetime.Token;
        _selection = selection;
        _authorization = authorization;
        _loggerService = loggerService;
    }

    public async Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default)
    {
        // Late callers observe cancellation even after the source has been disposed.
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetimeToken);
        var expected = _authorization.Capture();
        await _refreshGate.WaitAsync(lifetime.Token);

        try
        {
            // Concurrent requests waiting on one refresh reuse its committed result.
            if (!_authorization.IsCurrent(expected))
                return _authorization.CurrentFor(expected);

            if (string.IsNullOrWhiteSpace(expected.Refresh))
                return null;

            var selected = _selection?.Current;
            AuthResponseDto? response;
            try
            {
                response = await _authClient.RefreshTokenAsync(expected.Refresh, lifetime.Token);
            }
            catch (GaiaApiException ex) when (selected != null && ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                var verified = await _selection!.RevalidateAsync(lifetime.Token);
                if (verified.Generation != selected.Generation || verified.Profile.ApiBase == selected.Profile.ApiBase)
                    throw;
                if (!_authorization.IsCurrent(expected))
                    return _authorization.CurrentFor(expected);
                response = await _authClient.RefreshTokenAsync(expected.Refresh, lifetime.Token);
            }
            lifetime.Token.ThrowIfCancellationRequested();

            return CommitRefresh(expected, response);
        }
        catch (GaiaApiException ex) when (ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
        {
            _authorization.Clear(expected);
            _loggerService.Warn("GAIA authorization session is no longer valid.");

            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _loggerService.Error(ex, "Failed to refresh the GAIA authorization session.");

            return null;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private string? CommitRefresh(AuthorizationState.Snapshot expected, AuthResponseDto? response)
    {
        if (response == null || string.IsNullOrWhiteSpace(response.AccessToken))
            return null;

        return _authorization.CommitRefresh(expected, response) ? response.AccessToken : _authorization.CurrentFor(expected);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // In-flight refreshes still own the gate until their finally blocks finish.
        try
        {
            _lifetime.Cancel();
        }
        finally
        {
            _lifetime.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
