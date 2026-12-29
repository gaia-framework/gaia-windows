using System.Collections.Generic;

using Gaia.Sdk.Contracts.Models.Model;

namespace GaiaDesktop.Shared.Models.Settings
{
    public static class UserSettings
    {
        public const string SessionDeviceId = "SessionDeviceId";
        public const string LocalAgentAccessMode = "LocalAgentAccessMode";
        public const string LocalAgentSelectedRoot = "LocalAgentSelectedRoot";
        public const string LocalAgentAllowRead = "LocalAgentAllowRead";
        public const string LocalAgentAllowWrite = "LocalAgentAllowWrite";
        public const string LocalAgentAllowShell = "LocalAgentAllowShell";
        public const string LocalAgentAllowGui = "LocalAgentAllowGui";
        public const string LocalAgentDeviceIdsByUser = "LocalAgentDeviceIdsByUser";
        public const string LocalAgentStartAtWindowsLogin = "LocalAgentStartAtWindowsLogin";

        // Chat Settings
        public const string StreamReply = "StreamReply";
        public const string ShowIntermediateMessages = "ShowIntermediateMessages";
        public const string ShowRunStatusAndDuration = "ShowRunStatusAndDuration";
        public const string ChatModel = "ChatModel";
        public const string MaxTokens = "MaxTokens";
        public const string Temperature = "Temperature";
        public const string TopP = "TopP";
        public const string FrequencyPenalty = "FrequencyPenalty";
        public const string PresencePenalty = "PresencePenalty";
        public const string ReasoningEffort = "ReasoningEffort";
        public const string OverrideMaxTokens = "OverrideMaxTokens";
        public const string OverrideTemperature = "OverrideTemperature";
        public const string OverrideTopP = "OverrideTopP";
        public const string OverrideFrequencyPenalty = "OverrideFrequencyPenalty";
        public const string OverridePresencePenalty = "OverridePresencePenalty";
        public const string OverrideReasoningEffort = "OverrideReasoningEffort";
        public const string DefaultPromptId = "DefaultPromptId";
        public const string DefaultPromptVariables = "DefaultPromptVariables";

        // Image Settings
        public const string ImageModel = "ImageModel";

        // Speech Settings
        public const string VoiceName = "VoiceName";
        public const string SpeechProvider = "SpeechProvider"; // "Azure" or "OpenAI" or "ElevenLabs"
        public const string SpeechModel = "SpeechModel";
        public static string TtsModelKey(string provider) => $"TtsModel:{provider.ToLowerInvariant()}";
        public static string? FindLegacyTtsModel(IEnumerable<ModelInfo> catalog, string provider, string? legacy) =>
            catalog.FirstOrDefault(model => model.Type == "text_to_speech" &&
                string.Equals(model.Provider, provider, StringComparison.OrdinalIgnoreCase) &&
                (model.Id == legacy || model.ProviderModel == legacy))?.Id;
        public const string SpeechToTextEnabled = "SpeechToTextEnabled";

        // Realtime Voice Settings
        public const string RealtimeProvider = "RealtimeProvider";
        public const string RealtimeModel = "RealtimeModel";
        public const string RealtimeVoice = "RealtimeVoice";

        // Function Settings
        public const string ToolsEnabled = "ToolsEnabled";
        public const string ShowToolInvocations = "ShowToolInvocations";
        public const string SelectedTools = "FunctionSelected";

        public static IReadOnlyDictionary<string, object?> Defaults { get; } = new Dictionary<string, object?>()
        {
            { SessionDeviceId, "" },
            { LocalAgentAccessMode, "UserProfile" },
            { LocalAgentSelectedRoot, "" },
            { LocalAgentAllowRead, true },
            { LocalAgentAllowWrite, true },
            { LocalAgentAllowShell, true },
            { LocalAgentAllowGui, true },
            { LocalAgentDeviceIdsByUser, "{}" },
            { LocalAgentStartAtWindowsLogin, false },
            // Chat
            { StreamReply, true },
            { ShowIntermediateMessages, false },
            { ShowRunStatusAndDuration, true },
            { ChatModel, Gaia.Sdk.Contracts.Resources.ModelConstants.DefaultChatModel },
            { MaxTokens, 2000 },
            { Temperature, 0.9 },
            { TopP, 1.0 },
            { FrequencyPenalty, 0.0 },
            { PresencePenalty, 0.6 },
            { ReasoningEffort, "medium" },
            { OverrideMaxTokens, false },
            { OverrideTemperature, false },
            { OverrideTopP, false },
            { OverrideFrequencyPenalty, false },
            { OverridePresencePenalty, false },
            { OverrideReasoningEffort, false },
            {
                DefaultPromptId,
                null
            },
            { DefaultPromptVariables, "{}" },
            // Image
            { ImageModel, "dall-e-3" },
            // Speech
            { SpeechProvider, "openai" },
            { SpeechModel, "tts-1" },
            { VoiceName, "alloy" },
            { SpeechToTextEnabled, false },
            { RealtimeProvider, "openai" },
            { RealtimeModel, "" },
            { RealtimeVoice, "marin" },
            // Functions
            { ToolsEnabled, false },
            { ShowToolInvocations, true },
            { SelectedTools, "" },
        };
    }
}
