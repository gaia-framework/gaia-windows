using System;
using Newtonsoft.Json;
using Windows.Storage;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Common;
using Newtonsoft.Json.Serialization;
using GaiaDesktop.WinUI.Services.System;

namespace GaiaDesktop.Services.WinUI.Settings
{
    public class UserSettingsService : IUserSettingsService
    {
        public event EventHandler<string>? SettingChanged;

        public T? Get<T>(string settingKey)
        {
            object? result = ApplicationData.Current.LocalSettings.Values[settingKey];
            if (result is T typedResult)
            {
                return typedResult;
            }

            return UserSettings.Defaults[settingKey] is T typedDefault ? typedDefault : default;
        }

        public T Get<T>(string settingKey, T defaultOverride)
        {
            object? result = ApplicationData.Current.LocalSettings.Values[settingKey];
            return result is T typedResult ? typedResult : defaultOverride;
        }

        public T? GetAndDeserialize<T>(string settingKey, JsonSerializerSettings jsonSerializerSettings)
        {
            object? result = ApplicationData.Current.LocalSettings.Values[settingKey];
            if (result is string serialized)
            {
                var deserializedResult = JsonConvert.DeserializeObject<T>(serialized, jsonSerializerSettings);
                if (deserializedResult is not null)
                {
                    return deserializedResult;
                }
            }

            return UserSettings.Defaults[settingKey] is T typedDefault ? typedDefault : default;
        }

        public void Set<T>(string settingKey, T value)
        {
            ApplicationData.Current.LocalSettings.Values[settingKey] = value;
            SettingChanged?.Invoke(this, settingKey);
        }

        public void SetAndSerialize<T>(string settingKey, T value, JsonSerializerSettings jsonSerializerSettings)
        {
            var serialized = JsonService.SafeSerialize(value);
            Set(settingKey, serialized);
        }
    }
}
