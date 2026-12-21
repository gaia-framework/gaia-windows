using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Voice;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed class MailTrackingApprovalTests
{
    private const string Zone = "America/New_York";
    private const string Id = "27a2836c-6805-4d94-af67-42f7456e3310";

    private static RunApprovalGatedToolCallDto Call(string name) => new()
    {
        ToolName = name,
        Summary = "Untrusted suggestion",
        DisplayArguments = new() { Value = JsonSerializer.SerializeToElement(new { mailbox = "Wrong account" }) },
        RequestedPayloadPreview = name switch
        {
            "track_mail_reply" => JsonSerializer.SerializeToElement(new
            {
                provider = "google", providerAccountId = "home", timeZone = Zone, dueAt = "2030-05-07T16:30:00Z",
                expectedEmail = "person@example.test", messageId = "feed1200", version = "v1"
            }),
            "schedule_mail_briefing" => JsonSerializer.SerializeToElement(new
            {
                provider = "microsoft", providerAccountId = "work", timeZone = Zone, localTime = "08:45",
                lookbackHours = 24, weekdaysOnly = true
            }),
            _ => JsonSerializer.SerializeToElement(new { type = "briefing", id = Id })
        }
    };

    [Theory]
    [InlineData("track_mail_reply", "Track a reply", "person@example.test", 6)]
    [InlineData("schedule_mail_briefing", "Schedule an inbox briefing", "08:45 · " + Zone, 4)]
    [InlineData("cancel_mail_tracking", "Stop mail tracking", Id, 2)]
    public void ChatAndVoiceUseTheCompleteTrackingRequestEvenInABatch(string name, string summary, string value, int fields)
    {
        var tool = Call(name);
        var chat = ToolApprovalCallViewModel.FromGated(tool, compactArguments: true);
        var voice = new VoiceApprovalCallViewModel(tool);
        Assert.True(chat.IsExpandedByDefault);
        Assert.Null(chat.ApprovalError);
        Assert.Null(voice.ApprovalError);
        Assert.Equal(summary, chat.Summary);
        Assert.Equal(summary, voice.Summary);
        Assert.Equal(fields, chat.Arguments!.VisibleRows.Count);
        Assert.Empty(chat.Arguments.HiddenRows);
        Assert.Contains(value, voice.Arguments.Select(row => row.Value));
        Assert.Equal(voice.Arguments.Select(row => (row.Name, row.Value)),
            chat.Arguments.VisibleRows.Select(row => (row.Label, row.DisplayValue)));
        Assert.Equal(voice.ArgumentsJson, chat.Arguments.JsonDetails);
        Assert.DoesNotContain("Wrong account", voice.ArgumentsJson);
    }

    [Theory]
    [InlineData("track_mail_reply", "dueAt", "2030-05-07T16:30:00")]
    [InlineData("track_mail_reply", "version", "")]
    [InlineData("track_mail_reply", "messageId", "..")]
    [InlineData("track_mail_reply", "expectedEmail", "ambiguous")]
    [InlineData("schedule_mail_briefing", "timeZone", "unknown/zone")]
    [InlineData("schedule_mail_briefing", "localTime", "24:10")]
    [InlineData("schedule_mail_briefing", "provider", "unsupported")]
    [InlineData("schedule_mail_briefing", "weekdaysOnly", "true")]
    [InlineData("schedule_mail_briefing", "lookbackHours", "12")]
    [InlineData("schedule_mail_briefing", "providerAccountId", "work\u202E")]
    [InlineData("cancel_mail_tracking", "id", "missing")]
    [InlineData("cancel_mail_tracking", "type", "unsupported")]
    [InlineData("cancel_mail_tracking", "extra", "unknown")]
    public async Task InvalidMailTrackingRequestCanOnlyBeRejected(string name, string key, string value)
    {
        var tool = Call(name);
        var input = tool.RequestedPayloadPreview!.Value.Deserialize<Dictionary<string, object>>()!;
        input[key] = value;
        tool.RequestedPayloadPreview = JsonSerializer.SerializeToElement(input);
        var card = new ToolApprovalMessageViewModel("run", new() { GatedToolCalls = [tool] }, 1);
        var decisions = new List<string>();
        card.ConfigureActions((_, decision) =>
        {
            decisions.Add(decision);
            return Task.CompletedTask;
        }, _ => { });
        Assert.False(card.CanApproveDecision);
        Assert.Contains("mail schedule preview", card.DecisionSummary);
        Assert.NotNull(new VoiceApprovalCallViewModel(tool).ApprovalError);
        await ((IAsyncRelayCommand)card.ApproveCommand).ExecuteAsync(null);
        Assert.Empty(decisions);
        await ((IAsyncRelayCommand)card.RejectCommand).ExecuteAsync(null);
        Assert.Equal(["reject"], decisions);
    }

    [Theory]
    [InlineData("track_mail_reply")]
    [InlineData("schedule_mail_briefing")]
    [InlineData("cancel_mail_tracking")]
    public void RedactedOrMissingTrackingRequestBlocksApprovalInChatAndVoice(string name)
    {
        var tool = Call(name);
        tool.DisplayArguments!.Collapsed.Add(new());
        AssertBlocked();
        tool.DisplayArguments.Collapsed.Clear();
        tool.DisplayArguments.Redactions.Add(new());
        AssertBlocked();
        tool.DisplayArguments.Redactions.Clear();
        tool.RequestedPayloadPreview = null;
        AssertBlocked();

        void AssertBlocked()
        {
            var chat = ToolApprovalCallViewModel.FromGated(tool, true);
            var voice = new VoiceApprovalCallViewModel(tool);
            Assert.NotNull(chat.ApprovalError);
            Assert.Null(chat.Arguments);
            Assert.NotNull(voice.ApprovalError);
            Assert.Empty(voice.Arguments);
            Assert.Equal(voice.ApprovalError, voice.ArgumentsJson);
        }
    }
}
