using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.Models.Integrations;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Voice;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed partial class VoiceTaskViewModelTests
{
    private const string ScheduleId = "160fb06e-47d5-4bd0-9d74-62cb5d868df3";

    private static Data StopSchedule(string type)
    {
        var data = new Data();
        var call = data.Current.PendingApproval!.GatedToolCalls.Single();
        call.ToolName = "cancel_mail_tracking";
        call.ApprovalCategory = "automation";
        call.RequestedPayloadPreview = JsonSerializer.SerializeToElement(new { type, id = ScheduleId });
        call.DisplayArguments = new() { Value = JsonSerializer.SerializeToElement(new { id = ScheduleId, type }) };
        return data;
    }

    [Theory]
    [InlineData("track_mail_reply")]
    [InlineData("schedule_mail_briefing")]
    [InlineData("cancel_mail_tracking")]
    public async Task MailDecisionsStayWithTheOriginalSessionEvenWithoutAScheduleLookup(string name)
    {
        using var host = new ScheduleHost();
        var session = host.Session();
        var data = StopSchedule("briefing");
        var approval = data.Current.PendingApproval!;
        if (name != "cancel_mail_tracking")
            approval.GatedToolCalls = [MailTrackingApprovalTests.Call(name)];

        var card = new ToolApprovalMessageViewModel("run", approval, 10);
        var decisions = new List<string>();
        card.ConfigureActions((_, decision) =>
        {
            decisions.Add(decision);
            return Task.CompletedTask;
        }, _ => { });
        var task = new VoiceTaskViewModel("run", data, new Dispatcher()) { MailSchedules = session };
        await card.VerifyMailSchedulesAsync(session, CancellationToken.None);
        await task.RefreshAsync(CancellationToken.None);
        host.Owner.Renew(changeAccount: false);
        Assert.True(card.CanApproveDecision);
        Assert.True(task.ApproveCommand.CanExecute(null));
        Assert.Equal(name == "cancel_mail_tracking" ? 2 : 0, host.Reads);

        host.Owner.Renew(changeAccount: true);
        await ((IAsyncRelayCommand)card.ApproveCommand).ExecuteAsync(null);
        await ((IAsyncRelayCommand)card.RejectCommand).ExecuteAsync(null);
        await task.ApproveCommand.ExecuteAsync(null);
        await task.RejectCommand.ExecuteAsync(null);
        Assert.Empty(decisions);
        Assert.Equal(0, data.Decisions);
        Assert.False(card.CanSubmitDecision);
        Assert.False(task.ApproveCommand.CanExecute(null));
        Assert.False(task.RejectCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task RenderedDecisionDoesNotFollowALaterMailRequest(bool approve, bool replaceId)
    {
        using var host = new ScheduleHost();
        var data = StopSchedule("briefing");
        var task = new VoiceTaskViewModel("run", data, new Dispatcher()) { MailSchedules = host.Session() };
        await task.RefreshAsync(CancellationToken.None);
        var held = approve ? task.ApproveCommand : task.RejectCommand;
        await task.RefreshAsync(CancellationToken.None);
        Assert.Same(held, approve ? task.ApproveCommand : task.RejectCommand);
        Assert.True(held.CanExecute(null));

        data.Current.PendingApproval = StopSchedule("followUp").Current.PendingApproval;
        if (replaceId)
            data.Current.PendingApproval!.ApprovalRequestId = "replacement";

        data.Current.LatestSequence++;
        await task.RefreshAsync(CancellationToken.None);
        Assert.False(held.CanExecute(null));
        await held.ExecuteAsync(null);
        Assert.Equal(0, data.Decisions);

        var current = approve ? task.ApproveCommand : task.RejectCommand;
        Assert.True(current.CanExecute(null));
        await current.ExecuteAsync(null);
        Assert.Equal(1, data.Decisions);
        Assert.Equal(approve, data.Approved);
    }

    [Theory]
    [InlineData("briefing", "Outlook · work", "08:30 · UTC")]
    [InlineData("followUp", "Gmail · home", "alex@example.test")]
    public async Task ChatAndVoiceRequireTheOwnersMatchingMailSchedule(string type, string mailbox, string detail)
    {
        var data = StopSchedule(type);
        using var host = new ScheduleHost();
        var session = host.Session();
        var card = new ToolApprovalMessageViewModel("run", data.Current.PendingApproval!, 10);
        card.ConfigureActions((_, _) => Task.CompletedTask, _ => { });
        var task = new VoiceTaskViewModel("run", data, new Dispatcher()) { MailSchedules = session };

        Assert.False(card.CanApproveDecision);
        Assert.True(card.CanSubmitDecision);
        await card.VerifyMailSchedulesAsync(session, CancellationToken.None);
        await task.RefreshAsync(CancellationToken.None);
        Assert.True(card.CanApproveDecision);
        Assert.True(task.ApproveCommand.CanExecute(null));
        var rows = Assert.Single(task.ApprovalCalls).Arguments.Select(row => row.Value).ToArray();
        Assert.Equal(rows, Assert.Single(card.GatedToolCalls).Arguments!.VisibleRows.Select(row => row.DisplayValue));
        Assert.Contains(mailbox, rows);
        Assert.Contains(detail, rows);
        Assert.Contains(ScheduleId, rows);

        await task.RefreshAsync(CancellationToken.None);
        Assert.Equal(2, host.Reads);
        host.Owner.Renew(changeAccount: true);
        Assert.False(card.CanApproveDecision);
        Assert.False(task.ApproveCommand.CanExecute(null));
        await task.ApproveCommand.ExecuteAsync(null);
        Assert.Equal(0, data.Decisions);
    }

    [Theory]
    [InlineData("briefing")]
    [InlineData("followUp")]
    public async Task VerifiedCancellationCanBeApprovedAlongsideAnOrdinaryTool(string type)
    {
        var data = StopSchedule(type);
        using var host = new ScheduleHost();
        var session = host.Session();
        var approval = data.Current.PendingApproval!;
        approval.GatedToolCalls.Add(new() { ToolName = "ordinary", ProviderCallId = "another" });
        var card = new ToolApprovalMessageViewModel("run", approval, 10);
        string? submitted = null;
        card.ConfigureActions((_, decision) =>
        {
            submitted = decision;
            return Task.CompletedTask;
        }, _ => { });

        var other = card.GatedToolCalls[1];
        await card.VerifyMailSchedulesAsync(session, CancellationToken.None);
        Assert.Same(other, card.GatedToolCalls[1]);
        await ((IAsyncRelayCommand)card.ApproveCommand).ExecuteAsync(null);
        Assert.Equal("approve", submitted);

        var task = new VoiceTaskViewModel("run", data, new Dispatcher()) { MailSchedules = session };
        await task.RefreshAsync(CancellationToken.None);
        await task.ApproveCommand.ExecuteAsync(null);
        Assert.Equal(1, data.Decisions);
        Assert.True(data.Approved);
        Assert.Equal("run:approval", data.DecisionTarget);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("different")]
    [InlineData("duplicate")]
    [InlineData("missingRepeat")]
    [InlineData("unavailable")]
    [InlineData("switched")]
    [InlineData("conflicting")]
    public async Task UnverifiedMailScheduleRemainsRejectableOnlyInTheOriginalSession(string issue)
    {
        var data = StopSchedule("briefing");
        using var host = new ScheduleHost { Issue = issue };
        var session = host.Session();
        var approval = data.Current.PendingApproval!;
        if (issue == "conflicting")
            approval.GatedToolCalls.Single().DisplayArguments!.Value =
                JsonSerializer.SerializeToElement(new { id = ScheduleId, type = "followUp" });

        var decisions = new List<string>();
        var card = new ToolApprovalMessageViewModel("run", approval, 10);
        card.ConfigureActions((_, decision) =>
        {
            decisions.Add(decision);
            return Task.CompletedTask;
        }, _ => { });
        var task = new VoiceTaskViewModel("run", data, new Dispatcher()) { MailSchedules = session };
        await card.VerifyMailSchedulesAsync(session, CancellationToken.None);
        await task.RefreshAsync(CancellationToken.None);

        Assert.False(card.CanApproveDecision);
        Assert.False(task.ApproveCommand.CanExecute(null));
        Assert.Equal(issue != "switched", task.RejectCommand.CanExecute(null));
        Assert.Equal(issue != "switched", card.CanSubmitDecision);
        Assert.NotNull(Assert.Single(task.ApprovalCalls).ApprovalError);
        await ((IAsyncRelayCommand)card.ApproveCommand).ExecuteAsync(null);
        await task.ApproveCommand.ExecuteAsync(null);
        Assert.Empty(decisions);
        Assert.Equal(0, data.Decisions);

        if (issue == "conflicting")
            Assert.Equal(0, host.Reads);

        await ((IAsyncRelayCommand)card.RejectCommand).ExecuteAsync(null);
        await task.RejectCommand.ExecuteAsync(null);
        if (issue == "switched")
        {
            Assert.Empty(decisions);
            Assert.Equal(0, data.Decisions);
            return;
        }

        Assert.Equal(["reject"], decisions);
        Assert.Equal(1, data.Decisions);
        Assert.False(data.Approved);
    }

    private sealed class ScheduleHost : HttpMessageHandler
    {
        public InteractiveAnswerSessionTests.Authority Owner { get; } = new();
        public string? Issue { get; init; }
        public int Reads { get; private set; }
        private readonly HttpClient http;

        public ScheduleHost() => http = new(this, disposeHandler: false);

        public MailScheduleSession Session()
            => new MailScheduleLookup(new InsightsClient(http, Owner, Owner, Owner), Owner, Owner).Bind();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Reads++;
            Assert.Equal(HttpMethod.Get, request.Method);
            if (Issue == "unavailable")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

            if (Issue == "switched")
                Owner.Renew(changeAccount: true);

            object record = request.RequestUri!.AbsolutePath switch
            {
                "/me/insights/mail-briefings" => new MailBriefing(Issue == "different" ? Guid.NewGuid().ToString() : ScheduleId,
                    "microsoft", "work", "UTC", "08:30", 12, true, "scheduled"),
                "/me/insights/mail-follow-ups" => new MailFollowUp(ScheduleId, "google", "home", "sent", "alex@example.test",
                    DateTimeOffset.UnixEpoch.AddDays(20), "UTC", "waiting"),
                _ => throw new InvalidOperationException()
            };
            object[] items = Issue switch
            {
                "missing" => [],
                "missingRepeat" => [new
                {
                    id = ScheduleId,
                    provider = "microsoft",
                    providerAccountId = "work",
                    timeZone = "UTC",
                    localTime = "08:30",
                    lookbackHours = 12,
                    status = "scheduled"
                }],
                "duplicate" => [record, record],
                _ => [record]
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { items }) });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                http.Dispose();

            base.Dispose(disposing);
        }
    }
}
