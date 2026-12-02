using System;
using GaiaDesktop.Shared.Factories.Interfaces;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Common;

namespace GaiaDesktop.Shared.Factories
{
    public class ChatSettingsFactory : IChatSettingsFactory
    {
        private readonly IUserSettingsService _userSettingsService;

        public ChatSettingsFactory(IUserSettingsService userSettingsService)
        {
            _userSettingsService = userSettingsService;
        }

        public DefaultChatSettings CreateChatSettings()
        {
            return new DefaultChatSettings
            {
                MaxTokens = GetValueOverride<int>(UserSettings.OverrideMaxTokens, UserSettings.MaxTokens),
                Temperature = GetValueOverride<double>(UserSettings.OverrideTemperature, UserSettings.Temperature),
                TopP = GetValueOverride<double>(UserSettings.OverrideTopP, UserSettings.TopP),
                FrequencyPenalty = GetValueOverride<double>(UserSettings.OverrideFrequencyPenalty, UserSettings.FrequencyPenalty),
                PresencePenalty = GetValueOverride<double>(UserSettings.OverridePresencePenalty, UserSettings.PresencePenalty),
                ReasoningEffort = GetStringOverride(UserSettings.OverrideReasoningEffort, UserSettings.ReasoningEffort),
            };
        }

        private T? GetValueOverride<T>(string enabledSettingKey, string valueSettingKey)
            where T : struct
        {
            if (!_userSettingsService.Get<bool>(enabledSettingKey))
            {
                return null;
            }

            return _userSettingsService.Get<T>(valueSettingKey);
        }

        private string? GetStringOverride(string enabledSettingKey, string valueSettingKey)
        {
            return _userSettingsService.Get<bool>(enabledSettingKey)
                ? _userSettingsService.Get<string>(valueSettingKey)
                : null;
        }
    }
}
