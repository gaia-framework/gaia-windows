using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Models.Prompts;
using Gaia.Sdk.Contracts.Models.Prompts.Api;
using GaiaDesktop.Shared.Models.Prompts.Api;
using GaiaDesktop.Shared.Models.Settings;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Prompts;
using System.Net;
using System.Text.Json;

namespace GaiaDesktop.Services.Prompts
{
    public sealed class DefaultPromptResolver : IDefaultPromptResolver
    {
        private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
        private readonly IUserSettingsService _userSettingsService;
        private readonly IPromptsService _promptsService;
        private readonly ILoggerService _loggerService;

        public DefaultPromptResolver(
            IUserSettingsService userSettingsService,
            IPromptsService promptsService,
            ILoggerService loggerService)
        {
            _userSettingsService = userSettingsService ?? throw new ArgumentNullException(nameof(userSettingsService));
            _promptsService = promptsService ?? throw new ArgumentNullException(nameof(promptsService));
            _loggerService = loggerService ?? throw new ArgumentNullException(nameof(loggerService));
        }

        public string? ConfiguredPromptId =>
            _userSettingsService.Get<string>(UserSettings.DefaultPromptId);

        public IReadOnlyDictionary<string, string> GetConfiguredVariables()
        {
            var serialized = _userSettingsService.Get<string>(UserSettings.DefaultPromptVariables);
            if (string.IsNullOrWhiteSpace(serialized))
                return new Dictionary<string, string>(StringComparer.Ordinal);

            try
            {
                return JsonSerializer.Deserialize<Dictionary<string, string>>(serialized, SerializerOptions)
                    ?? new Dictionary<string, string>(StringComparer.Ordinal);
            }
            catch (JsonException exception)
            {
                _loggerService.Warn($"Ignoring invalid saved default-prompt variables: {exception.Message}");
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }
        }

        public void SaveConfiguration(string promptId, IReadOnlyDictionary<string, string> variables)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(promptId);
            ArgumentNullException.ThrowIfNull(variables);

            var savedValues = new Dictionary<string, string>(variables, StringComparer.Ordinal);
            _userSettingsService.Set(UserSettings.DefaultPromptId, promptId);
            _userSettingsService.Set(
                UserSettings.DefaultPromptVariables,
                JsonSerializer.Serialize(savedValues, SerializerOptions));
        }

        public void ClearConfiguration()
        {
            _userSettingsService.Set<string?>(UserSettings.DefaultPromptId, null);
            _userSettingsService.Set(UserSettings.DefaultPromptVariables, "{}");
        }

        public async Task<DefaultPromptResolution> ResolveAsync()
        {
            var promptId = ConfiguredPromptId;
            if (string.IsNullOrWhiteSpace(promptId))
                return new DefaultPromptResolution(DefaultPromptResolutionStatus.None);

            ApiPrompt prompt;
            try
            {
                prompt = await _promptsService.GetPromptAsync(promptId);
            }
            catch (GaiaApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
            {
                ClearConfiguration();
                return new DefaultPromptResolution(DefaultPromptResolutionStatus.Deleted);
            }
            catch (Exception exception)
            {
                _loggerService.Error(exception, "Failed to resolve the configured default prompt.");
                return new DefaultPromptResolution(DefaultPromptResolutionStatus.Unavailable);
            }

            var configuredValues = GetConfiguredVariables();
            var currentVariables = PromptTemplate.ExtractVariables(prompt.Content);
            var retainedValues = currentVariables
                .Where(configuredValues.ContainsKey)
                .ToDictionary(name => name, name => configuredValues[name], StringComparer.Ordinal);

            if (!DictionaryEquals(configuredValues, retainedValues))
                SaveConfiguration(prompt.Id, retainedValues);

            var rendered = PromptTemplate.Render(prompt.Content, retainedValues);
            if (!rendered.IsComplete)
            {
                return new DefaultPromptResolution(
                    DefaultPromptResolutionStatus.MissingVariables,
                    promptName: prompt.Name,
                    missingVariables: rendered.MissingVariables);
            }

            return new DefaultPromptResolution(
                DefaultPromptResolutionStatus.Resolved,
                rendered.Text,
                prompt.Name);
        }

        private static bool DictionaryEquals(
            IReadOnlyDictionary<string, string> left,
            Dictionary<string, string> right) =>
            left.Count == right.Count
            && left.All(pair => right.TryGetValue(pair.Key, out var value)
                && string.Equals(pair.Value, value, StringComparison.Ordinal));
    }
}
