using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GaiaDesktop.Shared.ViewModels.Media;

public sealed class LayerDraftKey(string folder, string endpoint, string userId, string mediaId)
{
    public string GetPath(string? model = null, string? documentId = null)
    {
        // The original-model route retains the existing local draft key, including Nano Banana edits.
        string[] scope = documentId != null ? [endpoint, userId, mediaId, "document", documentId]
            : model != null ? [endpoint, userId, mediaId, "model", model]
            : [endpoint, userId, mediaId];

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(scope)));
        return Path.Combine(folder, Convert.ToHexString(hash) + ".json");
    }
}
