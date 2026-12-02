using GaiaDesktop.Shared.Services.Common;
using Microsoft.Extensions.Configuration;

namespace GaiaDesktop.Services.WinUI.Settings
{
    public class AppSettingsService : IAppSettingsService
    {
        private readonly IConfiguration _configuration;
        private readonly GaiaDesktop.Services.Authentication.DesktopServerSelection _selection;

        public AppSettingsService(IConfiguration configuration, GaiaDesktop.Services.Authentication.DesktopServerSelection selection)
        {
            _configuration = configuration;
            _selection = selection;
        }

        public string ApiBaseUrl => _selection.Current?.Profile.ApiBase ?? string.Empty;

        public string LocalAgentWebSocketUrl
        {
            get
            {
                var issuer = _selection.Current?.Profile.Issuer ?? throw new InvalidOperationException("Select a GAIA server first.");
                return new UriBuilder(issuer) { Scheme = "wss", Path = "/local-agent" }.Uri.AbsoluteUri;
            }
        }

        /// <summary>
        /// Gets a setting with a fallback default value.
        /// </summary>
        public string GetSetting(string key, string defaultValue = "")
        {
            return _configuration[key] ?? defaultValue;
        }
    }
}
