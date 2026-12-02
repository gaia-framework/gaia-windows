using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.ConnectedDevices;

namespace GaiaDesktop.Services.ConnectedDevices
{
    public sealed class LocalAgentStartOptionsProvider : ILocalAgentStartOptionsProvider
    {
        private readonly IUserSettingsService _userSettingsService;

        public LocalAgentStartOptionsProvider(IUserSettingsService userSettingsService)
        {
            _userSettingsService = userSettingsService;
        }

        public LocalAgentStartOptions GetSavedOptions()
        {
            return new LocalAgentStartOptions
            {
                AccessMode = _userSettingsService.Get<string>(UserSettings.LocalAgentAccessMode) ?? "UserProfile",
                SelectedRoot = _userSettingsService.Get<string>(UserSettings.LocalAgentSelectedRoot),
                AllowRead = _userSettingsService.Get<bool>(UserSettings.LocalAgentAllowRead),
                AllowWrite = _userSettingsService.Get<bool>(UserSettings.LocalAgentAllowWrite),
                AllowShell = _userSettingsService.Get<bool>(UserSettings.LocalAgentAllowShell),
                AllowGui = _userSettingsService.Get<bool>(UserSettings.LocalAgentAllowGui),
            };
        }
    }
}
