using Gaia.Sdk.Integrations.Desk;
using GaiaDesktop.Shared.ViewModels.Desk;

namespace GaiaDesktop.Tests.Desk;

public sealed partial class DeskTests
{
    private static DeskInput ProposedReply(string kind) => new(kind, "google", "Re: Proposal")
    {
        ProviderAccountId = Google.Id,
        ResourceId = "original",
        Version = "e1",
        To = ["test@example.test"],
        RecipientSources = [new("local", "person", "v1", "test@example.test")],
        Bcc = ["archive@example.test"],
        Body = Untrusted
    };

    [Fact]
    public async Task MailHomeSeparatesPendingUncertainSavedAndActivityAndKeepsOtherSections()
    {
        using var host = new Host();
        var draft = host.Pending with { Input = ProposedReply("draft") };
        host.Listing =
        [
            draft,
            draft with { Status = "completed" },
            draft with { Status = "unknown" },
            draft with { Status = "failed" },
            host.Pending,
            host.Pending with { Input = new DeskInput("document", "local", "Report"), Status = "completed" }
        ];

        using var desk = host.Create();
        await desk.RefreshAsync();

        Assert.Equal(DeskSection.Mail, desk.Section);
        Assert.Equal("contact", desk.ContactOperation!.Kind);
        Assert.DoesNotContain(desk.FileOperations, op => op.Kind is "draft" or "send" or "organize" or "summary");
        Assert.Equal(["Awaiting your review", "Check status", "Saved drafts", "Recent activity"],
            desk.Groups.Select(group => group.Heading));
        Assert.All(desk.Groups, group => Assert.Single(group.Items));

        desk.Section = DeskSection.Files;
        Assert.Equal("Your documents", Assert.Single(desk.Groups).Heading);
        Assert.All(desk.FileOperations, op => Assert.Equal(DeskSection.Files, op.Section));
        await desk.OpenAsync(ReviewId);
        Assert.Equal(DeskSection.People, desk.Section);
        Assert.Equal("Sarah", Assert.Single(Assert.Single(desk.Groups).Items).Title);
        Assert.Empty(host.Decisions);
    }

    [Theory]
    [InlineData("send", "draft")]
    [InlineData("draft", "send")]
    public async Task SwitchingMailActionReplacesThePendingRevisionAndRequiresSeparateApproval(string before, string after)
    {
        using var host = new Host();
        host.Pending = host.Pending with { Input = ProposedReply(before) };
        using var desk = host.Create();
        await desk.InitializeAsync(ReviewId);
        Assert.True(desk.CanChangeMailAction);
        Assert.Contains("user", desk.MailboxLabel);
        desk.ChangeMailAction();
        Assert.False(desk.CanApprove);
        Assert.Equal(after, desk.Editor!.Operation.Kind);
        await desk.PrepareAsync();

        var input = Assert.IsType<DeskInput>(host.LastInput);
        Assert.Equal(ReviewId, input.Id);
        Assert.Equal(1, input.Revision);
        Assert.Equal(after, input.Kind);
        Assert.Equal("original", input.ResourceId);
        Assert.Equal("e1", input.Version);
        Assert.Equal("v1", Assert.Single(input.RecipientSources!).Version);
        Assert.Equal("archive@example.test", Assert.Single(input.Bcc!));
        Assert.Equal(Untrusted, input.Body);
        Assert.Equal(2, desk.Review!.Item.Revision);
        Assert.True(desk.CanApprove);
        Assert.Empty(host.Decisions);
    }

    [Fact]
    public async Task RefreshingTheOriginalContactKeepsAReplyInItsThread()
    {
        using var host = new Host();
        var proposal = ProposedReply("send") with { To = ["test@example.test", "other@example.test"] };
        host.Pending = host.Pending with { Input = proposal };
        using var desk = host.Create();
        await desk.InitializeAsync(ReviewId);
        desk.Edit();

        desk.Editor!.Select("people", new("person", "Contact", "", "test@example.test", "v2"), DeskAccount.Private);
        await desk.PrepareAsync();

        var revised = Assert.IsType<DeskInput>(host.LastInput);
        Assert.Equal(proposal.To, revised.To);
        Assert.Equal(proposal.ResourceId, revised.ResourceId);
        Assert.Equal("v2", Assert.Single(revised.RecipientSources!).Version);
        Assert.Empty(host.Decisions);
    }

    [Fact]
    public async Task ExpiryAndConcurrentVoiceEditsCannotTurnIntoAnApproval()
    {
        using var host = new Host();
        host.Pending = host.Pending with { Input = ProposedReply("send") };
        using var desk = host.Create();
        await desk.InitializeAsync(ReviewId);

        host.Pending = host.Pending with { Input = ProposedReply("draft"), Revision = 2 };
        await desk.ApproveAsync();
        Assert.Equal("draft", desk.Review!.Item.Input.Kind);
        Assert.Contains("Nothing was submitted", desk.Message);

        host.Now = host.Pending.ExpiresAt;
        desk.CheckReviewExpiry();
        Assert.True(desk.DecisionBlocked);
        Assert.Contains("expired", desk.Message);
        desk.ChangeMailAction();
        Assert.False(desk.CanChangeMailAction);
        Assert.Null(desk.Editor);
        Assert.Empty(host.Decisions);
    }

    [Fact]
    public async Task OpeningOnlyAReviewedMessageResolvesTheMailboxLinkOnDemand()
    {
        using var host = new Host { Link = "https://mail.google.com/mail/u/0/#all/3" };
        host.Pending = host.Pending with { Input = ProposedReply("draft") };
        using var desk = host.Create();
        await desk.InitializeAsync(ReviewId);
        var source = Assert.Single(desk.OriginalMessages);
        Assert.Equal("Open in Gmail", source.Label);
        var opened = new List<Uri>();

        Task<bool> Open(Uri address)
        {
            opened.Add(address);
            return Task.FromResult(true);
        }

        await desk.OpenMessageAsync(source with { MessageId = "unrelated" }, Open);
        Assert.Equal(0, host.LinkRequests);
        await desk.OpenMessageAsync(source, Open);
        Assert.Equal(host.Link, Assert.Single(opened).AbsoluteUri);
        host.Link = "https://mail.google.com.invalid/";
        await desk.OpenMessageAsync(source, Open);
        Assert.Contains("Couldn’t open", desk.Message);
        Assert.True(desk.CanApprove);
        host.Link = "https://mail.google.com/mail/u/0/#all/3";
        host.SwitchOnRead = true;
        await desk.OpenMessageAsync(source, Open);
        Assert.Single(opened);
        Assert.Empty(host.Decisions);
    }

    [Theory]
    [InlineData("summary")]
    [InlineData("organize")]
    public void MessageLinksFollowReviewedOrderOnlyForMail(string kind)
    {
        var input = new DeskInput(kind, "microsoft", "Messages") { ProviderAccountId = "work", Ids = ["first", "last"] };
        var links = DeskMessage.OriginalMessages(input).ToArray();
        Assert.Equal(["first", "last"], links.Select(link => link.MessageId));
        Assert.Equal("Open message 2 in Outlook", links[1].Label);
        Assert.Empty(DeskMessage.OriginalMessages(input with { Kind = "compare" }));
        Assert.Empty(DeskMessage.OriginalMessages(input with { Provider = "local" }));
    }
}
