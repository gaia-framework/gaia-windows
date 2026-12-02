namespace Gaia.Sdk.Contracts.Dto.Chat
{
    public class ChatErrorMessageDto : ChatMessageDto
    {
        public string ErrorMessage { get; set; } = string.Empty;
        public string ErrorCode { get; set; } = "ai_execution_failed";
        public bool ErrorRetryable { get; set; }
    }
}
