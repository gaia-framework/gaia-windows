using GaiaDesktop.Shared.Models.Integrations;
using Gaia.Sdk.Contracts.Dto.Chat;
using System.Text.Json;

namespace GaiaDesktop.Shared.ViewModels.Voice;

public sealed class VoiceApprovalCallViewModel
{
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true
    };

    public string ToolName { get; }

    public string Summary { get; }

    public string ArgumentsJson { get; }

    public CalendarApprovalReview? CalendarReview { get; }
    public bool HasCalendarReview => CalendarReview != null;
    public string? MailPreviewError { get; }
    public bool HasMailPreviewError => MailPreviewError != null;
    public string? ApprovalError => CalendarReview?.Error ?? MailPreviewError;

    public IReadOnlyList<VoiceArgumentRow> Arguments { get; }

    public VoiceApprovalCallViewModel(RunApprovalGatedToolCallDto tool)
        : this(tool, null)
    {
    }

    internal VoiceApprovalCallViewModel(RunApprovalGatedToolCallDto tool, VerifiedMailSchedules? schedules)
    {
        ToolName = tool.ToolName ?? string.Empty;
        var tracking = MailTrackingReview.Create(tool, schedules);
        Summary = tracking?.Summary ?? tool.Summary;
        CalendarReview = CalendarApprovalReview.Create(ToolName, tool.RequestedPayloadPreview);
        MailPreviewError = tracking?.Error ?? IntegrationApprovalPolicy.MailPreviewError(ToolName, tool.RequestedPayloadPreview);

        var value = IntegrationApprovalPolicy.RequiresFullPreview(ToolName)
            ? tool.RequestedPayloadPreview
            : tool.DisplayArguments?.Value ?? tool.RequestedPayloadPreview;

        if (value is { ValueKind: not JsonValueKind.Undefined } details && tracking?.Error == null)
        {
            ArgumentsJson = JsonSerializer.Serialize(details, Indented);
            Arguments = tracking == null ? Rows(details)
                : tracking.Fields.Select(field => new VoiceArgumentRow(field.Label, field.Value)).ToArray();
        }
        else
        {
            ArgumentsJson = tracking?.Error ?? "No arguments supplied";
            Arguments = [];
        }
    }

    private static VoiceArgumentRow[] Rows(JsonElement details) => details.ValueKind == JsonValueKind.Object
        ? details.EnumerateObject().Select(property => new VoiceArgumentRow(
            property.Name, property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? "" : property.Value.ToString())).ToArray()
        : [new("Value", details.ToString())];
}

public sealed record VoiceArgumentRow(string Name, string Value);
