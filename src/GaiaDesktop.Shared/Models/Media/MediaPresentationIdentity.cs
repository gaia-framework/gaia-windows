using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.Models.Media;

public static class MediaPresentationIdentity
{
    public static object? Resolve(object? value)
    {
        if (value is MessageContentItem item)
        {
            if (!string.IsNullOrWhiteSpace(item.MediaId)) return item.MediaId;
            if (!string.IsNullOrWhiteSpace(item.ContentItemId)) return item.ContentItemId;
        }
        return value;
    }
}
