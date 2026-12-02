namespace GaiaDesktop.Shared.Services.Common
{
    public interface IAppSettingsService
    {
        /// <summary>
        /// Gets the API Base URL.
        /// </summary>
        string ApiBaseUrl { get; }

        string LocalAgentWebSocketUrl { get; }

        /// <summary>
        /// Gets a setting with a fallback default value.
        /// </summary>
        string GetSetting(string key, string defaultValue = "");
    }
}
