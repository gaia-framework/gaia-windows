using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Voice;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed class GmailApprovalPresentationTests
{
    private static readonly string[] ToAddresses = ["first@example.com", "second@example.com"];
    private static readonly string[] CcAddresses = ["cc@example.com"];
    private static readonly string[] BccAddresses = ["private@example.com"];

    [Theory]
    [InlineData("gmail_send")]
    [InlineData("outlook_send")]
    [InlineData("google_calendar_create")]
    [InlineData("google_calendar_update")]
    [InlineData("google_calendar_cancel")]
    [InlineData("google_calendar_respond")]
    [InlineData("microsoft_calendar_create")]
    [InlineData("microsoft_calendar_update")]
    [InlineData("microsoft_calendar_cancel")]
    [InlineData("microsoft_calendar_respond")]
    public void GmailApproval_FullFrozenPayloadIsExpandedEvenWithMultipleGatedTools(string toolName)
    {
        var body = new string('x', 12000) + "\nfinal body line";
        var payload = JsonSerializer.SerializeToElement(new
        {
            providerAccountId = "account-one",
            senderAccount = new
            {
                providerAccountId = "account-one",
                email = "sender@example.com"
            },
            to = ToAddresses,
            cc = CcAddresses,
            bcc = BccAddresses,
            subject = "Exact subject",
            body,
            attachments = new[] { new { downloadId = "download-one", name = "report.txt", mimeType = "text/plain", size = 42, sha256 = "exact-hash" } },
            digest = "frozen-digest"
        });
        var gated = new RunApprovalGatedToolCallDto
        {
            ToolName = toolName,
            RequestedPayloadPreview = payload,
            DisplayArguments = new ToolArgumentDisplayDto { Value = JsonSerializer.SerializeToElement(new { body = "short preview" }) }
        };

        var chat = ToolApprovalCallViewModel.FromGated(gated, true);
        var voice = new VoiceApprovalCallViewModel(gated);

        Assert.True(chat.IsExpandedByDefault);
        Assert.Empty(chat.Arguments!.HiddenRows);
        Assert.Equal(body, chat.Arguments.VisibleRows.Single(row => row.Key == "body").DisplayValue);
        Assert.Contains("second@example.com", chat.Arguments.VisibleRows.Single(row => row.Key == "to").DisplayValue);
        Assert.Contains("sender@example.com", chat.Arguments.VisibleRows.Single(row => row.Key == "senderAccount").DisplayValue);
        Assert.Contains("private@example.com", chat.Arguments.VisibleRows.Single(row => row.Key == "bcc").DisplayValue);
        Assert.Contains("exact-hash", chat.Arguments.VisibleRows.Single(row => row.Key == "attachments").DisplayValue);
        Assert.Contains("report.txt", chat.Arguments.JsonDetails);
        Assert.Equal(body, voice.Arguments.Single(row => row.Name == "body").Value);
        Assert.Contains("second@example.com", voice.Arguments.Single(row => row.Name == "to").Value);
        Assert.Contains("exact-hash", voice.Arguments.Single(row => row.Name == "attachments").Value);
    }

    [Theory]
    [InlineData("google_calendar_update")]
    [InlineData("microsoft_calendar_cancel")]
    public void CalendarReviewKeepsCompleteIdentityBeforeChangesAndNotifications(string toolName)
    {
        var payload = JsonSerializer.SerializeToElement(new
        {
            providerAccountId = "stable-account",
            accountEmail = "owner@example.com",
            calendarId = "calendar-one",
            calendarName = "Team",
            occurrenceScope = "occurrence",
            sendUpdates = "all",
            before = new
            {
                start = "2026-11-01T09:00:00-05:00",
                timeZone = "America/New_York",
                recurrence = "RRULE:FREQ=WEEKLY"
            },
            changes = new
            {
                start = "2026-11-01T10:00:00-05:00",
                attendee = "guest@example.com"
            },
            digest = "frozen-digest"
        });
        var gated = new RunApprovalGatedToolCallDto
        {
            ToolName = toolName,
            RequestedPayloadPreview = payload,
            DisplayArguments = new ToolArgumentDisplayDto { Value = JsonSerializer.SerializeToElement(new { summary = "Short" }) }
        };
        var chat = ToolApprovalCallViewModel.FromGated(gated, true);
        var voice = new VoiceApprovalCallViewModel(gated);

        Assert.Empty(chat.Arguments!.HiddenRows);

        foreach (var value in new[] { "owner@example.com", "calendar-one", "Team", "RRULE:FREQ=WEEKLY", "America/New_York", "guest@example.com", "sendUpdates", "frozen-digest" })
        {
            Assert.Contains(value, chat.Arguments.JsonDetails);
            Assert.Contains(value, voice.ArgumentsJson);
        }
    }

}
