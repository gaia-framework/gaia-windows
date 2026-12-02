using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.Models.Chat
{
    public static class ChatContentText
    {
        public static string CombineText(IEnumerable<MessageContentItem>? content, string? separator = null)
        {
            if (content == null)
            {
                return string.Empty;
            }

            return string.Join(
                separator ?? Environment.NewLine,
                content
                    .Where(item => string.Equals(item.Type, "text", StringComparison.OrdinalIgnoreCase))
                    .Select(item => item.Text)
                    .Where(text => !string.IsNullOrWhiteSpace(text)));
        }
    }
}
