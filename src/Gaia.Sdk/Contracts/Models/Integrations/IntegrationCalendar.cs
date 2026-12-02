using System.Text.Json.Serialization;
namespace Gaia.Sdk.Contracts.Models.Integrations;

public sealed class IntegrationCalendar
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("timeZone")]
    public string? TimeZone { get; set; }
    [JsonPropertyName("primary")]
    public bool Primary { get; set; }
    [JsonPropertyName("canWrite")]
    public bool CanWrite { get; set; }
    public string Label => $"{Name} · {TimeZone ?? "Time zone unavailable"} · {(CanWrite ? "Can edit" : "Read only")}{(Primary ? " · Primary" : "")}";
}
public sealed class IntegrationCalendarsResponse
{
    [JsonPropertyName("calendars")] public List<IntegrationCalendar> Calendars { get; set; } = [];
    [JsonPropertyName("preferredCalendarId")]
    public string? PreferredCalendarId { get; set; }
    [JsonPropertyName("nextPageToken")]
    public string? NextPageToken { get; set; }
}
