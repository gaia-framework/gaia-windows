using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using Gaia.Sdk.Media;

namespace GaiaDesktop.Shared.Models.Chat
{
    public class DefaultChatRequest : ChatRequest<DefaultChatSettings, ChatMessageDto>
    {
        // Client execution context only; never overrides an assistant's server-owned tool policy.
        [System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public bool Interactive { get; set; }

        [System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public string[] CodeTools { get; set; } = [];

        [System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public Func<Task<string[]>>? ConfirmCodeToolsAsync { get; set; }

        public bool SuppressClientTools { get; set; }
        public bool SuppressImageEditing { get; set; }
        public ImageEditSelection? ImageEditSelection { get; set; }

        public VideoUnderstandingOptions? VideoUnderstanding { get; set; }

        public AudioUnderstandingOptions? AudioUnderstanding { get; set; }

        public bool FastMode { get; set; }

        [System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public IProgress<MediaUploadProgress>? UploadProgress { get; set; }

        [System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public CancellationToken UploadCancellation { get; set; }

        [System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public Func<Task>? OnUploadsFinished { get; set; }

        public string? ComputerId { get; set; }
        public IReadOnlyList<string>? WorkspaceIds { get; set; }
        [System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public bool RunAccepted { get; set; }
        [System.Text.Json.Serialization.JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public Func<Task>? OnRunAccepted { get; set; }

        public DefaultChatRequest() { }

        public DefaultChatRequest(List<ChatMessageDto> messages, DefaultChatSettings chatSettings)
        {
            Messages = messages;
            Settings = chatSettings;
        }
    }
}
