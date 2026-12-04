using Gaia.Sdk.Contracts.Dto.Chat;

using Gaia.Sdk.Contracts.Models.Chat;

namespace GaiaDesktop.Shared.Models.Chat
{
    public class DefaultChatRequest : ChatRequest<DefaultChatSettings, ChatMessageDto>
    {
        // Client execution context only; never overrides an assistant's server-owned tool policy.
        public bool SuppressClientTools { get; set; }
        public bool SuppressImageEditing { get; set; }
        public ImageEditSelection? ImageEditSelection { get; set; }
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
