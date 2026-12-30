using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Integrations.Desk;
using GaiaDesktop.Shared.ViewModels.Desk;

namespace GaiaDesktop.Tests.Desk;

public sealed partial class DeskTests
{
    [Fact]
    public void PreparationAndApprovalReportTheSameFirstErrorForAnOutlookReply()
    {
        using var host = new Host();
        var input = ProposedReply("send") with
        {
            Provider = Microsoft.Provider,
            ProviderAccountId = Microsoft.Id,
            Version = null,
            Bcc = ["invalid"]
        };
        var editor = DeskEditor.NewCopy([Microsoft], [], input);

        void Check(DeskInput reply, string? expected)
        {
            var review = new DeskReview(host.Pending with { Input = reply });
            Assert.Equal(expected, editor.PreparationError(reply));
            Assert.Equal(expected, review.ApprovalError(host.Now));
        }

        Check(input, "Find the source again to use its latest version.");
        input = input with { Version = "v1" };
        Check(input, "Keep only the original sender for a threaded Outlook reply.");
        Check(input with { Bcc = null }, null);
    }

    [Fact]
    public void ContactPrivacyAndAddressChecksPrecedeLinkValidation()
    {
        var input = new DeskInput("contact", "google", "Pat")
        {
            ProviderAccountId = Google.Id,
            Alias = "Friend",
            Email = "pat@example.test",
            OtherEmails = ["PAT@example.test"],
            RecipientSources = [new("google", "person", "v1", "Pat@example.test", Google.Id)]
        };

        Assert.Equal("Nicknames, relationships, important dates and contact links stay in GAIA.", DeskValidation.Error(input));
        input = input with { Provider = "local", ProviderAccountId = null };
        Assert.Equal("Use complete, distinct email addresses.", DeskValidation.Error(input));
        input = input with { OtherEmails = null };
        Assert.Equal("Enter a nickname and keep the linked email address or remove the link.", DeskValidation.Error(input));
        Assert.Null(DeskValidation.Error(input with { Email = "Pat@example.test" }));
    }

    [Fact]
    public void SuggestedEmailRequiresBothPartsAndStaysOnPrivateDocuments()
    {
        var input = new DeskInput("document", "local", "Agenda") { Body = "Notes", ReplySubject = "Meeting" };
        Assert.Equal("Include both a subject and message or clear the suggested email.", DeskValidation.Error(input));

        input = input with { ReplyBody = "See attached." };
        Assert.Null(DeskValidation.Error(input));
        var cloud = input with { Provider = Google.Provider, ProviderAccountId = Google.Id };
        Assert.Equal("Save the email suggestion with a private document only.", DeskValidation.Error(cloud));
    }

    [Fact]
    public void SuggestedEmailAcceptsExactLimitsAndRejectsOversizedContentOrUnsafeSubjects()
    {
        const string error = "Check the suggested email subject and message length.";
        var input = new DeskInput("document", "local", "Agenda")
        {
            Body = "Notes",
            ReplySubject = new string('s', 200),
            ReplyBody = new string('b', 32_000)
        };

        Assert.Null(DeskValidation.Error(input));
        Assert.Equal(error, DeskValidation.Error(input with { ReplySubject = input.ReplySubject + "s" }));
        Assert.Equal(error, DeskValidation.Error(input with { ReplyBody = input.ReplyBody + "b" }));
        Assert.Equal(error, DeskValidation.Error(input with { ReplySubject = "Meeting\nUpdate" }));
    }

    [Fact]
    public async Task MissingRecipientSourceBlocksApprovalAndEditingButAllowsCancellation()
    {
        const string body = """
            {
                "kind": "draft", "provider": "local", "title": "Notes",
                "to": ["pat@example.test"], "recipientSources": [null]
            }
            """;
        using var host = new Host();
        var input = JsonSerializer.Deserialize<DeskInput>(body, GaiaJson.Options)!;
        host.Pending = host.Pending with { Input = input };
        using var desk = host.Create();
        await desk.InitializeAsync(ReviewId);

        Assert.Contains(desk.Review!.Fields, field => field.Label == "To" && field.Value == "pat@example.test");
        Assert.False(desk.CanApprove);
        Assert.False(desk.ApproveCommand.CanExecute(null));
        Assert.False(desk.CanEdit);
        Assert.True(desk.CanCancel);

        await desk.CancelAsync();
        Assert.Equal("cancel", Assert.Single(host.Decisions).GetProperty("decision").GetString());
    }

    [Fact]
    public void ReviewShowsContactProvenanceBeforeOrderedRecipientsAndLabelsHiddenCopies()
    {
        using var host = new Host();
        var input = ProposedReply("draft") with { Cc = ["team@example.test"] };
        var review = new DeskReview(host.Pending with { Input = input });

        Assert.Equal(
            ["Recipient contact", "To · private contact", "Cc", "Bcc · hidden recipient", "Subject", "Content", "Review details"],
            review.Fields.Select(field => field.Label));
    }

    [Theory]
    [InlineData("summary")]
    [InlineData("organize")]
    public void MessageLinksKeepSourcePositionsAndRejectOversizedSelections(string kind)
    {
        var ids = Enumerable.Repeat(" ", 10).ToArray();
        ids[9] = "last";
        var input = new DeskInput(kind, Google.Provider, "Messages") { ProviderAccountId = Google.Id, Ids = ids };

        var last = Assert.Single(DeskMessage.OriginalMessages(input));
        Assert.Equal("last", last.MessageId);
        Assert.Equal("Open message 10 in Gmail", last.Label);
        Assert.Empty(DeskMessage.OriginalMessages(input with { Ids = [.. ids, "extra"] }));

        var single = Assert.Single(DeskMessage.OriginalMessages(input with { Ids = ["single"] }));
        Assert.Equal("single", single.MessageId);
        Assert.Equal("Open in Gmail", single.Label);
    }
}
