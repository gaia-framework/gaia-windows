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

    internal static RunApprovalGatedToolCallDto Call(string name) => new()
    {
        ToolName = name,
        Summary = "Untrusted suggestion",
        ApprovalCategory = "automation",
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
    [InlineData("arguments")]
    [InlineData("hash")]
    [InlineData("checkpoint")]
    public async Task ChangesToAnyPartOfAMailApprovalBatchRequireAnotherReview(string field)
    {
        var companion = new RunApprovalGatedToolCallDto
        {
            ToolName = "ordinary",
            ProviderCallId = "companion",
            RequestedPayloadPreview = JsonSerializer.SerializeToElement(new { recipient = "first@example.test" })
        };
        var original = new PendingRunApprovalDto
        {
            ApprovalRequestId = Id,
            CheckpointId = "original",
            GatedToolCalls = [Call("schedule_mail_briefing"), companion]
        };
        var card = new ToolApprovalMessageViewModel("run", original, 1);
        string? submitted = null;
        card.ConfigureActions((_, decision) =>
        {
            submitted = decision;
            return Task.CompletedTask;
        }, _ => { });
        var recovered = JsonSerializer.SerializeToElement(original).Deserialize<PendingRunApprovalDto>()!;
        card.CheckMailPreview(recovered);
        Assert.True(card.CanApproveDecision);

        if (field == "arguments")
            recovered.GatedToolCalls[1].RequestedPayloadPreview = JsonSerializer.SerializeToElement(new { recipient = "other@example.test" });
        else if (field == "hash")
            recovered.GatedToolCalls[0].ToolArgumentsHash = "different";
        else
            recovered.CheckpointId = "replacement";

        card.CheckMailPreview(recovered);
        await ((IAsyncRelayCommand)card.ApproveCommand).ExecuteAsync(null);
        Assert.Null(submitted);
        Assert.False(card.CanApproveDecision);
        Assert.True(card.CanSubmitDecision);
    }

    [Theory]
    [InlineData("2030-05-07T16:30Z")]
    [InlineData("2030-05-07T16:30:00.123Z")]
    [InlineData("2030-05-07T16:30:00.000123456Z")]
    [InlineData("2030-05-07T16:30:59.999999999Z")]
    public void ChatAndVoiceKeepExactUtcDeadlineWithoutRoundingTheLocalMinute(string due)
    {
        var tool = Call("track_mail_reply");
        var input = tool.RequestedPayloadPreview!.Value.Deserialize<Dictionary<string, object>>()!;
        input["dueAt"] = due;
        tool.RequestedPayloadPreview = JsonSerializer.SerializeToElement(input);

        var chat = ToolApprovalCallViewModel.FromGated(tool, compactArguments: true);
        var voice = new VoiceApprovalCallViewModel(tool);
        Assert.Null(chat.ApprovalError);
        Assert.Null(voice.ApprovalError);
        Assert.Contains(due, voice.Arguments.Select(row => row.Value));
        Assert.Contains(due, chat.Arguments!.VisibleRows.Select(row => row.DisplayValue));
        var utc = new DateTimeOffset(2030, 5, 7, 16, 30, 0, TimeSpan.Zero);
        var local = TimeZoneInfo.ConvertTime(utc, TimeZoneInfo.FindSystemTimeZoneById(Zone));
        Assert.Contains($"{local:g} · {Zone}", voice.Arguments.Select(row => row.Value));
    }

    [Theory]
    [InlineData("track_mail_reply", "Track a reply", "person@example.test", 6)]
    [InlineData("schedule_mail_briefing", "Schedule an inbox briefing", "08:45 · " + Zone, 4)]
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
    [InlineData(true)]
    [InlineData(false)]
    public void AnUpdatedMailPreviewWithTheSameRequestIdCannotReuseThePreviousApproval(bool changeFrozenInput)
    {
        const string tool = "schedule_mail_briefing";
        var card = new ToolApprovalMessageViewModel("run", new() { ApprovalRequestId = Id, GatedToolCalls = [Call(tool)] }, 1);
        card.ConfigureActions((_, _) => Task.CompletedTask, _ => { });
        Assert.True(card.CanApproveDecision);
        var changed = Call(tool);
        var input = changed.RequestedPayloadPreview!.Value.Deserialize<Dictionary<string, object>>()!;
        input["localTime"] = "05:30";
        var revised = JsonSerializer.SerializeToElement(input);
        if (changeFrozenInput)
            changed.RequestedPayloadPreview = revised;

        changed.DisplayArguments = new() { Value = revised };
        card.CheckMailPreview(new() { ApprovalRequestId = Id, GatedToolCalls = [changed] });

        Assert.False(card.CanApproveDecision);
        Assert.True(card.CanSubmitDecision);
    }

    [Theory]
    [InlineData("track_mail_reply", "dueAt", "2030-05-07T16:30:00")]
    [InlineData("track_mail_reply", "dueAt", "2030-05-07T16:30:00.Z")]
    [InlineData("track_mail_reply", "dueAt", "2030-05-07T16:30:00.1234567x9Z")]
    [InlineData("track_mail_reply", "dueAt", "2030-05-07T16:30:00.123456789+01:00")]
    [InlineData("track_mail_reply", "version", "")]
    [InlineData("track_mail_reply", "messageId", "..")]
    [InlineData("track_mail_reply", "expectedEmail", "ambiguous")]
    [InlineData("track_mail_reply", "expectedEmail", "person@company")]
    [InlineData("track_mail_reply", "expectedEmail", "a..b@example.com")]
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
        tool.DisplayArguments = new() { Value = JsonSerializer.SerializeToElement(new { mailbox = "Wrong account" }) };
        AssertBlocked();
        tool.DisplayArguments.Value = tool.RequestedPayloadPreview!.Value;
        tool.DisplayArguments.Collapsed.Add(new());
        AssertBlocked();
        tool.DisplayArguments.Collapsed.Clear();
        tool.DisplayArguments.Redactions.Add(new());
        AssertBlocked();
        tool.DisplayArguments.Redactions.Clear();
        tool.ApprovalCategory = "unrelated";
        AssertBlocked();
        tool.ApprovalCategory = "automation";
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
