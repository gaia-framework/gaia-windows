using Gaia.Sdk.Contracts.Dto.Auth;
using GaiaDesktop.Shared.Services.Authentication;

namespace GaiaDesktop.Services.Authentication;
/// <summary>Serializes commits to the existing token store. Network operations never hold this lock.</summary>
public sealed class AuthorizationState(ITokenStorageService storage)
{
    private readonly System.Threading.Lock gate = new();
    private long generation, loginAttempt;

    public event Action? Changed;

    public long Generation
    {
        get
        {
            lock (gate)
                return generation;
        }
    }

    public sealed class Snapshot
    {
        internal Snapshot(long generation, string access, string refresh)
        {
            Generation = generation;
            Access = access;
            Refresh = refresh;
        }

        public long Generation { get; }

        internal string Access { get; }

        internal string Refresh { get; }
    }

    public Snapshot Capture()
    {
        lock (gate)
            return new(generation, storage.GetToken(), storage.GetRefreshToken());
    }

    public string AccessToken
    {
        get
        {
            lock (gate)
                return storage.GetToken();
        }
    }

    public long BeginSignIn()
    {
        lock (gate)
            return ++loginAttempt;
    }

    public void CancelSignIn()
    {
        lock (gate)
            loginAttempt++;
    }

    private bool Matches(Snapshot expected) => generation == expected.Generation && storage.GetToken() == expected.Access && storage.GetRefreshToken() == expected.Refresh;

    public bool IsCurrent(Snapshot expected)
    {
        lock (gate)
            return Matches(expected);
    }

    public string? CurrentFor(Snapshot expected)
    {
        lock (gate)
            return generation == expected.Generation ? storage.GetToken() : null;
    }

    public bool CommitRefresh(Snapshot expected, AuthResponseDto response)
    {
        var changed = false;

        try
        {
            lock (gate)
            {
                if (!Matches(expected))
                    return false;

                changed = true;
                Save(response, expected.Refresh);
            }

            return true;
        }
        finally
        {
            if (changed)
                Notify();
        }
    }

    public bool CommitSignIn(long attempt, AuthResponseDto response)
    {
        var changed = false;

        try
        {
            lock (gate)
            {
                if (attempt != loginAttempt)
                    return false;

                changed = true;
                generation++;
                Save(response, string.Empty);
            }

            return true;
        }
        finally
        {
            if (changed)
                Notify();
        }
    }

    private void Save(AuthResponseDto response, string previousRefresh)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(response.AccessToken))
                throw new InvalidOperationException("Missing access credential.");

            // Persist rotation before publishing the new in-memory access token.
            storage.SaveRefreshToken(string.IsNullOrWhiteSpace(response.RefreshToken) ? previousRefresh : response.RefreshToken);
            storage.SaveToken(response.AccessToken, DateTime.UtcNow.AddSeconds(response.ExpiresIn));
        }
        catch
        {
            generation++;
            loginAttempt++;
            storage.DeleteToken();
            storage.DeleteRefreshToken();
            throw;
        }
    }

    public string Clear(Snapshot? expected = null)
    {
        var changed = false;

        try
        {
            lock (gate)
            {
                if (expected != null && !Matches(expected))
                    return string.Empty;

                var revoked = storage.GetRefreshToken();
                generation++;
                loginAttempt++;
                changed = true;
                storage.DeleteToken();
                storage.DeleteRefreshToken();

                return revoked;
            }
        }
        finally
        {
            if (changed)
                Notify();
        }
    }

    private void Notify()
    {
        // A failing observer must not roll back an already committed credential change.
        foreach (var listener in Changed?.GetInvocationList() ?? [])
            try
            {
                ((Action)listener)();
            }
            catch
            {
                // One failing subscriber must not prevent other listeners from seeing the authorization change.
            }
    }
}
