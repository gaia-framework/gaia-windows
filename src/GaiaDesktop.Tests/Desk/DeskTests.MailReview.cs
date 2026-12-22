using Gaia.Sdk.Integrations.Desk;
using GaiaDesktop.Shared.ViewModels.Desk;

namespace GaiaDesktop.Tests.Desk;

public sealed partial class DeskTests
{
    [Theory]
    [InlineData("draft", "Cc")]
    [InlineData("draft", "Bcc")]
    [InlineData("send", "Cc")]
    [InlineData("send", "Bcc")]
    public async Task MovingAContactToACopyFieldKeepsTheVerifiedAddressAndReview(string kind, string field)
    {
        using var host = new Host();
        var contact = new DeskRecipientSource("google", "person", "v7", "Alex@EXAMPLE.test", Google.Id);
        host.Pending = host.Pending with
        {
            Input = new DeskInput(kind, "google", "Report")
            {
                ProviderAccountId = Google.Id, To = [contact.Email], RecipientSources = [contact], Body = "For review"
            }
        };
        using var desk = host.Create();
        await desk.InitializeAsync(ReviewId);
        desk.Edit();
        var editor = Assert.IsType<DeskEditor>(desk.Editor);
        editor.To = "team@example.test";
        if (field == "Cc")
            editor.Cc = "Alex@example.test";
        else
            editor.Bcc = "Alex@example.test";

        await desk.PrepareAsync();
        var input = Assert.IsType<DeskInput>(host.LastInput);
        Assert.Equal(contact, Assert.Single(input.RecipientSources!));
        Assert.Equal(contact.Email, Assert.Single((field == "Cc" ? input.Cc : input.Bcc)!));
        Assert.True(desk.CanApprove);
        var label = field == "Cc" ? "Cc · Google contact" : "Bcc · hidden recipient · Google contact";
        Assert.Contains(desk.Review!.Fields, row => row.Label == label && row.Value == contact.Email);
        Assert.Empty(host.Decisions);

        desk.Edit();
        editor = Assert.IsType<DeskEditor>(desk.Editor);
        editor.Select("people", new(contact.Id, "Alex", "", contact.Email, "v8"), Google);
        var refreshed = editor.Build();
        Assert.Equal("team@example.test", Assert.Single(refreshed.To!));
        Assert.Equal(contact.Email, Assert.Single((field == "Cc" ? refreshed.Cc : refreshed.Bcc)!));
        Assert.Equal("v8", Assert.Single(refreshed.RecipientSources!).Version);
    }

    [Fact]
    public void LimitAppliesAcrossAllRecipientFieldsWithoutDroppingContactVerification()
    {
        var editor = new DeskEditor(DeskOperation.Find("draft")!, [DeskAccount.Private], []) { Title = "Report" };
        for (var index = 0; index < 26; index++)
            editor.Select("people", new($"p{index}", "Example", "", $"p{index}@example.test", "v1"), DeskAccount.Private);

        editor.To = "team@example.test";
        editor.Cc = string.Join(", ", Enumerable.Range(0, 25).Select(index => $"p{index}@example.test"));
        editor.Bcc = "p25@example.test";
        var input = editor.Build();
        Assert.Equal(26, input.RecipientSources!.Length);
        Assert.Contains("25 linked", editor.PreparationError(input));

        editor.Bcc = "";
        Assert.Null(editor.PreparationError(editor.Build()));
    }

    [Fact]
    public void ChangingMailboxesClearsOnlyConnectedRecipientsFromAllFields()
    {
        var editor = new DeskEditor(DeskOperation.Find("draft")!, [DeskAccount.Private, Google, Microsoft], []);
        editor.Select("people", new("one", "Tom", "", "tom@example.test", "v1"), Google);
        editor.Select("people", new("two", "Sarah", "", "sarah@example.test", "v2"), Google);
        editor.Select("people", new("three", "Pat", "", "pat@example.test", "v3"), DeskAccount.Private);
        editor.To = "other@example.test";
        editor.Cc = "tom@EXAMPLE.test, typed@example.test";
        editor.Bcc = "sarah@example.test, pat@EXAMPLE.test";
        editor.Account = Google;
        Assert.Equal(3, editor.Build().RecipientSources!.Length);

        editor.Account = Microsoft;

        Assert.Equal("other@example.test", editor.To);
        Assert.Equal("typed@example.test", editor.Cc);
        Assert.Equal("pat@EXAMPLE.test", editor.Bcc);
        Assert.Equal("three", Assert.Single(editor.Build().RecipientSources!).Id);
        editor.Bcc = "Pat@example.test";
        Assert.Null(editor.Build().RecipientSources);
    }

    [Theory]
    [InlineData("person@company", false)]
    [InlineData("a..b@example.com", false)]
    [InlineData("name@-example.com", false)]
    [InlineData("user@example.c", false)]
    [InlineData("Alex <user@example.com>", false)]
    [InlineData("alex@example.test\n", false)]
    [InlineData("o'neil.test+desk@sub.EXAMPLE.co", true)]
    [InlineData("person_a@company-name.test", true)]
    public void ContactAndMailReviewsUseTheSameAddressRulesAsTheServer(string address, bool allowed)
    {
        var contact = new DeskInput("contact", "local", "Alex") { Email = address };
        var mail = new DeskInput("send", "google", "Test")
        {
            ProviderAccountId = Google.Id,
            To = [address],
            Body = "For review"
        };

        Assert.Equal(allowed, DeskValidation.Error(contact) == null);
        Assert.Equal(allowed, DeskValidation.Error(mail) == null);
    }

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

    [Theory]
    [InlineData("draft", "local")]
    [InlineData("send", "google")]
    public async Task ChoosingAReplyInACopyRetainsOnlyTheOriginalSendersContact(string kind, string provider)
    {
        using var host = new Host();
        var sender = new DeskRecipientSource(provider, "person", "v7", "Alex@EXAMPLE.test",
            provider == "local" ? null : Google.Id);
        var hidden = new DeskRecipientSource("local", "archive", "v1", "archive@example.test");
        host.Pending = host.Pending with
        {
            Status = "completed",
            Input = new DeskInput("draft", "google", "Report")
            {
                ProviderAccountId = Google.Id, To = [sender.Email], Cc = ["copy@example.test"], Bcc = [hidden.Email],
                RecipientSources = [sender, hidden], Body = "For review"
            }
        };
        host.Matches = new DeskSearch([new("thread", "Question", "", "Alex@example.test", "v3", "mail")], false);
        using var desk = host.Create();
        await desk.InitializeAsync(ReviewId);
        if (kind == "send")
            desk.UseDraft();
        else
            desk.CopyDraft();

        desk.Choose("source");
        await desk.SearchAsync();
        desk.Pick(Assert.Single(desk.Results));
        await desk.PrepareAsync();

        var input = Assert.IsType<DeskInput>(host.LastInput);
        Assert.Null(input.Id);
        Assert.Equal(kind, input.Kind);
        Assert.Equal("thread", input.ResourceId);
        Assert.Equal(sender, Assert.Single(input.RecipientSources!));
        Assert.Equal(sender.Email, Assert.Single(input.To!));
        Assert.Null(input.Cc);
        Assert.Null(input.Bcc);
        Assert.Empty(host.Decisions);
    }

    [Theory]
    [InlineData("other@example.test")]
    [InlineData("alex@example.test")]
    public void ChoosingADifferentReplySenderDropsThePreviousContact(string sender)
    {
        var editor = new DeskEditor(DeskOperation.Find("draft")!, [Google], []) { Account = Google };
        editor.Select("people", new("person", "Alex", "", "Alex@example.test", "v1"), Google);
        editor.Select("source", new("thread", "Question", "", sender, "v2"));
        var input = editor.Build();
        Assert.Equal(sender, Assert.Single(input.To!));
        Assert.Null(input.RecipientSources);
    }

    [Theory]
    [InlineData("test@example.test")]
    [InlineData("test@EXAMPLE.test")]
    public async Task RefreshingTheOriginalContactKeepsAReplyInItsThread(string email)
    {
        using var host = new Host();
        var proposal = ProposedReply("send") with { To = ["test@example.test", "other@example.test"] };
        host.Pending = host.Pending with { Input = proposal };
        using var desk = host.Create();
        await desk.InitializeAsync(ReviewId);
        desk.Edit();

        desk.Editor!.Select("people", new("person", "Contact", "", email, "v2"), DeskAccount.Private);
        await desk.PrepareAsync();

        var revised = Assert.IsType<DeskInput>(host.LastInput);
        Assert.Equal([email, "other@example.test"], revised.To!);
        Assert.Equal(proposal.ResourceId, revised.ResourceId);
        var contact = Assert.Single(revised.RecipientSources!);
        Assert.Equal("v2", contact.Version);
        Assert.Equal(email, contact.Email);
        Assert.Empty(host.Decisions);
    }

    [Fact]
    public void ChangingTheLocalPartStillBlocksAThreadedReply()
    {
        var editor = new DeskEditor(DeskOperation.Find("draft")!, [Google], []) { Account = Google };
        editor.Select("source", new("thread", "Question", "", "alex@example.test", "v1"));
        editor.To = "Alex@example.test";

        Assert.Contains("original sender", editor.PreparationError(editor.Build()));
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("send")]
    public async Task ChoosingTheFirstMailboxKeepsAPrivateDraftsVerifiedContact(string kind)
    {
        using var host = new Host();
        var proof = new DeskRecipientSource("google", "person", "v2", "pat@EXAMPLE.test", Google.Id);
        host.Pending = host.Pending with
        {
            Input = new DeskInput("draft", "local", "Report")
            {
                To = [proof.Email], RecipientSources = [proof], Body = "Please review."
            }
        };
        using var desk = host.Create();
        await desk.InitializeAsync(ReviewId);
        if (kind == "draft")
            desk.Edit();
        else
            desk.ChangeMailAction();

        var editor = Assert.IsType<DeskEditor>(desk.Editor);
        editor.Account = editor.Accounts.Single(account => account.Provider == "google");
        await desk.PrepareAsync();

        var revised = Assert.IsType<DeskInput>(host.LastInput);
        Assert.Equal(kind, revised.Kind);
        Assert.Equal(Google.Id, revised.ProviderAccountId);
        Assert.Equal(proof.Email, Assert.Single(revised.To!));
        Assert.Equal(proof, Assert.Single(revised.RecipientSources!));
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeskDecisionAvailabilityUpdatesAfterLoadingAndAtExpiry(bool approve)
    {
        using var host = new Host();
        using var desk = host.Create();
        var availability = new List<bool>();
        desk.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName != nameof(desk.Review) || desk.Review == null)
                return;

            var command = approve ? desk.ApproveCommand : desk.CancelCommand;
            availability.Add(command.CanExecute(null));
            command.CanExecuteChanged += (_, _) => availability.Add(command.CanExecute(null));
        };

        await desk.InitializeAsync(ReviewId);
        Assert.False(availability.First());
        Assert.True(availability.Last());
        host.Now = host.Pending.ExpiresAt;
        desk.CheckReviewExpiry();
        Assert.False(availability.Last());
        Assert.Empty(host.Decisions);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QueuedDeskDecisionCannotTargetAReplacementReview(bool approve)
    {
        using var host = new Host();
        host.Pending = host.Pending with { Input = ProposedReply("draft") };
        using var desk = host.Create();
        await desk.InitializeAsync(ReviewId);
        var queued = approve ? desk.ApproveCommand : desk.CancelCommand;
        Assert.True(queued.CanExecute(null));

        host.Pending = host.Pending with { Input = ProposedReply("send"), Revision = 2 };
        await desk.ApproveAsync();
        Assert.Empty(host.Decisions);
        Assert.Equal("send", desk.Review!.Item.Input.Kind);
        await queued.ExecuteAsync(null);
        Assert.Empty(host.Decisions);
        Assert.False(queued.CanExecute(null));

        var current = approve ? desk.ApproveCommand : desk.CancelCommand;
        Assert.True(current.CanExecute(null));
        await current.ExecuteAsync(null);
        Assert.Equal(approve ? "approve" : "cancel", Assert.Single(host.Decisions).GetProperty("decision").GetString());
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
