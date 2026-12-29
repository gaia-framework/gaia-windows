using Gaia.Sdk.Core;
using Gaia.Sdk.ConnectedDevices;
using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Contracts.Services.Tasks;
using Gaia.Sdk.Media;
using GaiaDesktop.Shared.Models.Tasks;
using System.Text.Json;

namespace GaiaDesktop.Services.Chat;

public sealed record AnswerResource(string Label, string Status, string? Chat = null, Uri? Source = null);
public sealed record AnswerPage(AnswerResource[] Rows, string? Cursor = null, bool Partial = false);

// No tool-authored URL, reference, filter, or task configuration crosses this boundary.
public sealed class AnswerResources(HttpClient http, IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokens,
    IGaiaAuthRefreshHandler refresh, IScheduledTasksService tasks, IMediaClient media, IConnectedDevicesClient devices)
    : GaiaApiClient(http, endpoint, tokens, refresh)
{
    private const string ImageKind = "image";

    private readonly AnswerRequestScope scope = new(endpoint, tokens);

    public static bool Playable(MediaDto item, bool imageOnly)
    {
        if (item.Status != "ready" || item.Type is not (ImageKind or "video" or "audio") ||
            imageOnly && item.Type != ImageKind || !item.MimeType.StartsWith(item.Type + "/", StringComparison.OrdinalIgnoreCase) ||
            !Uri.TryCreate(item.SignedUrl, UriKind.Absolute, out var url) || url.UserInfo.Length > 0 ||
            !(url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp && url.IsLoopback)) return false;

        return item.Type != ImageKind || item.MimeType.ToUpperInvariant() is
            "IMAGE/PNG" or "IMAGE/JPEG" or "IMAGE/JPG" or "IMAGE/WEBP" or "IMAGE/GIF" or "IMAGE/AVIF";
    }

    public Task<AnswerPage> ReadAsync(string kind, string? cursor, CancellationToken cancellationToken) =>
        scope.RunAsync(token => ReadPageAsync(kind, cursor, token), cancellationToken);

    private async Task<AnswerPage> ReadPageAsync(string kind, string? cursor, CancellationToken cancellationToken)
    {
        var query = cursor == null ? "" : "&cursor=" + Uri.EscapeDataString(cursor);
        switch (kind)
        {
            case "tasks":
                var list = await tasks.ListAsync(cancellationToken);
                return new([.. list.Select(t => new AnswerResource(t.Text, $"{t.Status} · {t.NextTriggerAt?.ToLocalTime() ?? t.LastTriggeredAt?.ToLocalTime():g}"))]);
            case "devices":
                var fleet = await devices.ListDevicesAsync(cancellationToken);
                return new([.. fleet.Select(d => new AnswerResource(d.Label ?? d.DeviceName ?? d.DeviceKind ?? "Connected device", $"{d.Status} · {d.Platform}"))]);
            case ImageKind:
            case "media":
                var page = await media.ListMediaAsync(new() { Type = kind == ImageKind ? ImageKind : null, Limit = 25, Cursor = cursor }, cancellationToken);
                return new([.. page.Items.Where(i => Playable(i, kind == ImageKind)).Select(i =>
                    new AnswerResource(i.FileName, i.Type, Source: new(i.SignedUrl)))], page.NextCursor);
            case "workflows":
                var flow = await GetJsonAsync<Workflows>("/workflows?limit=25" + query, cancellationToken);
                return new([.. flow.WorkflowsList.Select(f => new AnswerResource(f.Name,
                    f.Status switch
                    {
                        "archived" => "Archived",
                        _ when f.PublishedVersion.HasValue => "Published",
                        _ => "Draft"
                    }))], flow.NextCursor);
            case "approvals":
                var activity = await GetJsonAsync<Activity>("/me/activity?section=now" + query, cancellationToken);
                return new([.. activity.Items.Where(a => a.Source == "run" && a.Status == "waiting_for_approval" &&
                    !string.IsNullOrEmpty(a.SourceId) && Guid.TryParse(a.ConversationId, out _))
                    .Select(a => new AnswerResource(a.Title, "Pending", a.ConversationId))], activity.NextCursor, activity.Partial?.Length > 0);
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    public Task SaveReminderAsync(string text, DateTime when)
    {
        if (when <= DateTime.Now || string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Choose a future time and a message.");
        var draft = new ScheduledTaskDraft { Text = text, LocalDateTime = when, Kind = "message", Repeat = "once" };
        return scope.RunAsync(token => tasks.CreateAsync(draft.CreateRequest(), token));
    }

    private sealed record Flow(string Name, string? Status, JsonElement? PublishedVersion);

    private sealed record Workflows([property: System.Text.Json.Serialization.JsonPropertyName("workflows")] Flow[] WorkflowsList, string? NextCursor);

    private sealed record ActivityRow(string Source, string Status, string Title, string? SourceId, string? ConversationId);

    private sealed record Activity(ActivityRow[] Items, string? NextCursor, JsonElement[]? Partial);
}
