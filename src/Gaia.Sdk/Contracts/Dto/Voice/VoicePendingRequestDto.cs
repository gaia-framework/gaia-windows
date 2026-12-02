using System.Text.Json;

namespace Gaia.Sdk.Contracts.Dto.Voice;
/// <summary>Authoritative optional request presentation; never authorizes a task action.</summary>
public sealed class VoicePendingRequestDto
{
    public string Id { get; set; } = string.Empty;

    public long Revision { get; set; } = -1;

    public string? RunId { get; set; }

    public string? DisplayName { get; set; }

    public string? State { get; set; }

    public string? Summary { get; set; }

    public static VoicePendingRequestDto? FromJson(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
            return null;

        try
        {
            var request = value.Deserialize<VoicePendingRequestDto>(JsonSerializerOptions.Web);

            return request != null && !string.IsNullOrWhiteSpace(request.Id) && request.Revision >= 0 ? request : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
