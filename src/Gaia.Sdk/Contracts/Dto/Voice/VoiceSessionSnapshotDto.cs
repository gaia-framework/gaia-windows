using System.Text.Json;

namespace Gaia.Sdk.Contracts.Dto.Voice;
/// <summary>Session history parsed one record at a time, without cloning the complete JSON document.</summary>
public sealed class VoiceSessionSnapshotDto
{
    public JsonElement Session { get; set; }

    public List<JsonElement> Entries { get; set; } = [];

    public List<JsonElement> Tasks { get; set; } = [];

    public List<VoicePendingRequestDto> PendingRequests { get; set; } = [];

    public static List<VoicePendingRequestDto> ReadPendingRequests(JsonElement value) => value.TryGetProperty("pendingRequests", out var requests) && requests.ValueKind == JsonValueKind.Array ? requests.EnumerateArray().Select(VoicePendingRequestDto.FromJson).OfType<VoicePendingRequestDto>().ToList() : [];

    public static VoiceSessionSnapshotDto FromJson(JsonElement value) => new()
    {
        Session = value.TryGetProperty("session", out var session) ? session.Clone() : default,
        Entries = value.TryGetProperty("entries", out var entries) ? entries.EnumerateArray().Select(entry => entry.Clone()).ToList() : [],
        PendingRequests = ReadPendingRequests(value),
        Tasks = value.TryGetProperty("tasks", out var tasks) ? tasks.EnumerateArray().Select(task => task.Clone()).ToList() : [],
    };
}
