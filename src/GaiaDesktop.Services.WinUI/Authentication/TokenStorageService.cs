using GaiaDesktop.Shared.Services.Authentication;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GaiaDesktop.Services.WinUI.Authentication
{
    public partial class TokenStorageService : ITokenStorageService
    {
        private static readonly byte[] AdditionalEntropy = Encoding.UTF8.GetBytes("GaiaFrameworkDesktop.TokenStorage.v1");

        private readonly global::System.Threading.Lock _syncRoot = new();
        private readonly ILogger<TokenStorageService> _logger;
        private readonly string _authStatePath;

        private string _accessToken = string.Empty;
        private DateTime? _accessTokenExpiryUtc;
        private PersistedAuthState _persistedAuthState = new();

        [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Access token cached in memory. Expires at {ExpiresAtUtc}")]
        private static partial void LogAccessTokenCached(ILogger logger, DateTime expiresAtUtc);

        [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Refresh token stored in protected local storage.")]
        private static partial void LogRefreshTokenStored(ILogger logger);

        [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "Access token not present in memory. Assuming expired.")]
        private static partial void LogAccessTokenMissingExpired(ILogger logger);

        [LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "Access token is expired.")]
        private static partial void LogAccessTokenExpired(ILogger logger);

        [LoggerMessage(EventId = 5, Level = LogLevel.Warning, Message = "Access token not present in memory. Assuming close to expiry.")]
        private static partial void LogAccessTokenMissingCloseToExpiry(ILogger logger);

        [LoggerMessage(EventId = 6, Level = LogLevel.Warning, Message = "Access token is close to expiry.")]
        private static partial void LogAccessTokenCloseToExpiry(ILogger logger);

        [LoggerMessage(EventId = 7, Level = LogLevel.Information, Message = "In-memory access token cleared.")]
        private static partial void LogAccessTokenCleared(ILogger logger);

        [LoggerMessage(EventId = 8, Level = LogLevel.Information, Message = "Stored refresh token cleared.")]
        private static partial void LogRefreshTokenCleared(ILogger logger);

        [LoggerMessage(EventId = 9, Level = LogLevel.Information, Message = "Protected refresh token loaded from local storage.")]
        private static partial void LogRefreshTokenLoaded(ILogger logger);

        [LoggerMessage(EventId = 10, Level = LogLevel.Warning, Message = "Failed to load protected auth state. Removing corrupt persisted state.")]
        private static partial void LogAuthStateLoadFailed(ILogger logger, Exception exception);

        [LoggerMessage(EventId = 11, Level = LogLevel.Warning, Message = "Failed to delete persisted auth state file.")]
        private static partial void LogAuthStateDeleteFailed(ILogger logger, Exception exception);

        public TokenStorageService(ILogger<TokenStorageService> logger, GaiaDesktop.Services.Authentication.DesktopServerSelection selection)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _authStatePath = Path.Combine(Path.GetDirectoryName(BuildAuthStatePath())!, "SelfHosted",
                    (selection.Current?.Generation.ToString("N") ?? "unconfigured") + ".bin");

            InitializeState();
        }

        public void SaveToken(string token, DateTime expiresAt)
        {
            var expiresAtUtc = expiresAt.ToUniversalTime();
            lock (_syncRoot)
            {
                _accessToken = token ?? string.Empty;
                _accessTokenExpiryUtc = expiresAtUtc;
            }

            LogAccessTokenCached(_logger, expiresAtUtc);
        }

        public void SaveRefreshToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                DeleteRefreshToken();
                return;
            }

            lock (_syncRoot)
            {
                _persistedAuthState = new PersistedAuthState
                {
                    Version = 1,
                    RefreshToken = token,
                    StoredAtUtc = DateTime.UtcNow,
                };

                PersistAuthState(_persistedAuthState);
            }

            LogRefreshTokenStored(_logger);
        }

        public string GetToken()
        {
            lock (_syncRoot)
            {
                return _accessToken;
            }
        }

        public string GetRefreshToken()
        {
            lock (_syncRoot)
            {
                return _persistedAuthState.RefreshToken;
            }
        }

        public DateTime? GetTokenExpiry()
        {
            lock (_syncRoot)
            {
                return _accessTokenExpiryUtc;
            }
        }

        public bool IsTokenExpired()
        {
            lock (_syncRoot)
            {
                if (string.IsNullOrWhiteSpace(_accessToken) || !_accessTokenExpiryUtc.HasValue)
                {
                    LogAccessTokenMissingExpired(_logger);
                    return true;
                }

                var isExpired = DateTime.UtcNow >= _accessTokenExpiryUtc.Value;
                if (isExpired)
                {
                    LogAccessTokenExpired(_logger);
                }

                return isExpired;
            }
        }

        public bool IsCloseToExpiry()
        {
            lock (_syncRoot)
            {
                if (string.IsNullOrWhiteSpace(_accessToken) || !_accessTokenExpiryUtc.HasValue)
                {
                    LogAccessTokenMissingCloseToExpiry(_logger);
                    return true;
                }

                var isCloseToExpiry = DateTime.UtcNow.AddMinutes(10) >= _accessTokenExpiryUtc.Value;
                if (isCloseToExpiry)
                {
                    LogAccessTokenCloseToExpiry(_logger);
                }

                return isCloseToExpiry;
            }
        }

        public void DeleteToken()
        {
            lock (_syncRoot)
            {
                _accessToken = string.Empty;
                _accessTokenExpiryUtc = null;
            }

            LogAccessTokenCleared(_logger);
        }

        public void DeleteRefreshToken()
        {
            lock (_syncRoot)
            {
                _persistedAuthState = new PersistedAuthState();
                DeletePersistedAuthState();
            }

            LogRefreshTokenCleared(_logger);
        }

        public void ResetStoredCredentials()
        {
            DeleteToken();
            DeleteRefreshToken();
        }

        private void InitializeState()
        {
            TryLoadPersistedAuthState();
        }

        private bool TryLoadPersistedAuthState()
        {
            if (!File.Exists(_authStatePath))
            {
                return false;
            }

            try
            {
                var protectedBytes = File.ReadAllBytes(_authStatePath);
                var payloadBytes = ProtectedData.Unprotect(protectedBytes, AdditionalEntropy, DataProtectionScope.CurrentUser);
                var authState = JsonSerializer.Deserialize<PersistedAuthState>(payloadBytes);

                if (authState == null || string.IsNullOrWhiteSpace(authState.RefreshToken))
                {
                    DeletePersistedAuthState();
                    return false;
                }

                lock (_syncRoot)
                {
                    _persistedAuthState = authState;
                }

                LogRefreshTokenLoaded(_logger);
                return true;
            }
            catch (Exception ex)
            {
                LogAuthStateLoadFailed(_logger, ex);
                DeletePersistedAuthState();
                return false;
            }
        }

        private void PersistAuthState(PersistedAuthState authState)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_authStatePath)!);

            var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(authState);
            var protectedBytes = ProtectedData.Protect(payloadBytes, AdditionalEntropy, DataProtectionScope.CurrentUser);
            var tempPath = _authStatePath + ".tmp";

            File.WriteAllBytes(tempPath, protectedBytes);
            File.Move(tempPath, _authStatePath, true);
        }

        private void DeletePersistedAuthState()
        {
            try
            {
                if (File.Exists(_authStatePath))
                {
                    File.Delete(_authStatePath);
                }
            }
            catch (Exception ex)
            {
                LogAuthStateDeleteFailed(_logger, ex);
            }
        }

        private static string BuildAuthStatePath()
        {
            var appDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(appDataPath, "GaiaFramework", "Desktop", "auth-state.bin");
        }

        private sealed class PersistedAuthState
        {
            public int Version { get; set; } = 1;
            public string RefreshToken { get; set; } = string.Empty;
            public DateTime StoredAtUtc { get; set; } = DateTime.UtcNow;
        }
    }
}
