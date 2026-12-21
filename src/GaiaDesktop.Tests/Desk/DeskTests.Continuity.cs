using Gaia.Sdk.Integrations.Desk;
using GaiaDesktop.Shared.ViewModels.Desk;

namespace GaiaDesktop.Tests.Desk;

public sealed partial class DeskTests
{
    private static readonly DeskEntry Person = new("friend", "Avery", "Primary", "first@example.test", "v2")
    {
        OtherEmails = ["second@example.test", "hidden@example.test,other@example.test", "SECOND@example.test"],
        Alias = "Ace",
        Relationship = "Friend",
        ImportantDate = "2028-02-29"
    };

    [Fact]
    public async Task DelayedProviderDoesNotBlockVoiceReviewOrResetPrivateEdits()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var host = new Host { WaitingOnGoogle = gate };
        using var desk = host.Create();
        var loading = desk.InitializeAsync(ReviewId);
        await host.GoogleStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(desk.Busy);
        Assert.True(desk.CheckingAccounts);
        Assert.Equal(ReviewId, desk.Review?.Item.Id);
        desk.Edit();
        var editor = Assert.IsType<DeskEditor>(desk.Editor);
        editor.Title = "New name";

        gate.SetResult();
        await loading;

        Assert.Same(editor, desk.Editor);
        Assert.Same(DeskAccount.Private, editor.Account);
        Assert.Equal("New name", editor.Title);
        Assert.Equal(3, editor.Accounts.Count);
        Assert.False(desk.CheckingAccounts);
        Assert.Empty(host.Decisions);
    }

    [Fact]
    public async Task LateAccountStatusKeepsTheSelectedRecipientAndSearch()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var host = new Host { WaitingOnGoogle = gate };
        using var desk = host.Create();
        var loading = desk.RefreshAsync();
        await host.GoogleStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        desk.Create(DeskOperation.Find("draft")!);
        var editor = desk.Editor!;
        editor.To = "owner@example.test";
        desk.Choose("people");
        desk.Query = "Sarah";
        await desk.SearchAsync();
        var match = Assert.Single(desk.Results);
        var choices = desk.Sources;

        gate.SetResult();
        await loading;

        Assert.Same(choices, desk.Sources);
        Assert.Same(DeskAccount.Private, desk.Source);
        Assert.Same(match, Assert.Single(desk.Results));
        Assert.Equal(3, choices.Count);
        Assert.Equal("owner@example.test", editor.To);
        Assert.Equal("Sarah", desk.Query);
    }

    [Fact]
    public async Task StaleProviderResponseCannotAppendAnAccountToALaterVisit()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var host = new Host { WaitingOnGoogle = gate };
        using var desk = host.Create();
        var previous = desk.RefreshAsync();
        await host.GoogleStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        host.WaitingOnGoogle = null;
        await desk.RefreshAsync();
        desk.Create(DeskOperation.Find("draft")!);

        gate.SetResult();
        await previous;

        Assert.Equal(3, desk.Editor!.Accounts.Count);
        Assert.True(desk.CanOpenMail);
        Assert.Empty(desk.Availability);
    }

    [Fact]
    public async Task ClosingDeskWhileAccountsLoadCancelsTheResultStream()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var host = new Host { WaitingOnGoogle = gate };
        using var desk = host.Create();
        var loading = desk.RefreshAsync();
        await host.GoogleStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));

        desk.Dispose();
        await loading.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(desk.Current);
        Assert.False(desk.CheckingAccounts);
        Assert.Empty(desk.Reviews);
    }

    [Fact]
    public async Task ClosingDeskDuringAMailboxCheckDiscardsTheResult()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var host = new Host { DraftCheck = "unchanged", WaitingOnDraft = gate };
        host.Pending = host.Pending with
        {
            Status = "completed",
            Input = new DeskInput("draft", "google", "Project") { ProviderAccountId = "user", Body = "Saved text" }
        };
        using var desk = host.Create();
        await desk.InitializeAsync(ReviewId);

        var checking = desk.CheckDraftAsync();
        await host.DraftStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        desk.Dispose();
        gate.SetResult();
        await checking;

        Assert.Null(desk.Review);
        Assert.Empty(desk.Message);
    }

    [Fact]
    public async Task ChooseOneContactAddressWithItsOriginalVersion()
    {
        using var host = new Host { Contacts = [Person] };
        using var desk = host.Create();
        await desk.RefreshAsync();
        desk.BrowsePeople();
        desk.Query = "second@";
        await desk.SearchAsync();
        Assert.Equal(2, desk.Results.Length);
        var selected = desk.Results.Single(row => row.Email == "second@example.test");
        desk.Pick(selected);
        var draft = desk.Editor!.Build();
        Assert.Equal("second@example.test", Assert.Single(draft.To!));
        Assert.Equal(new DeskRecipientSource("local", "friend", "v2", "second@example.test"), Assert.Single(draft.RecipientSources!));
        Assert.Null(draft.OtherEmails);
        Assert.Null(draft.Relationship);
        Assert.Null(draft.ImportantDate);
        Assert.Empty(host.Decisions);
    }

    [Fact]
    public async Task LinkAnIndividualAddressAsAPrivateNicknameAndReviewExactlyThatContact()
    {
        using var host = new Host { Matches = new DeskSearch([Person], false) };
        using var desk = host.Create();
        await desk.RefreshAsync();
        desk.Create(DeskOperation.Find("contact")!);
        desk.Choose("link");
        Assert.DoesNotContain(DeskAccount.Private, desk.Sources);
        desk.Source = desk.Sources.Single(row => row.Provider == "microsoft");
        await desk.SearchAsync();
        desk.Pick(desk.Results.Single(row => row.Email == "second@example.test"));
        var editor = desk.Editor!;
        Assert.True(editor.Linked);
        Assert.Empty(editor.OtherEmails);
        Assert.Empty(editor.Relationship);
        await desk.PrepareAsync();
        Assert.Null(host.LastInput);
        editor.Alias = "Friend";
        editor.Relationship = "Neighbor";
        editor.ImportantDate = "2027-02-29";
        await desk.PrepareAsync();
        Assert.Null(host.LastInput);
        editor.ImportantDate = "2028-02-29";
        await desk.PrepareAsync();
        var saved = host.LastInput!;
        Assert.Equal("local", saved.Provider);
        Assert.Equal(new DeskRecipientSource("microsoft", Person.Id, "v2", "second@example.test", "other"),
            Assert.Single(saved.RecipientSources!));
        Assert.Contains(desk.Review!.Fields, field => field.Value == "Neighbor");
        Assert.Contains(desk.Review.Fields, field => field.Value == "2028-02-29");
        Assert.True(desk.CanApprove);
        desk.Edit();
        Assert.True(desk.Editor!.Linked);
        desk.Editor.Account = desk.Editor.Accounts.Single(row => row.Provider == "google");
        var other = desk.Editor.Build();
        Assert.Null(other.RecipientSources);
        Assert.Null(other.Email);
        Assert.Null(other.Alias);
        Assert.Null(other.ImportantDate);
        Assert.Null(other.Relationship);
        Assert.Empty(host.Decisions);
    }

    [Fact]
    public void EditingASavedNicknameKeepsTheOriginalLinkUntilTheUpdateIsDiscarded()
    {
        using var host = new Host();
        var item = host.Pending with
        {
            Status = "completed",
            Input = new DeskInput("contact", "local", Person.Title)
            {
                Email = Person.Email, Alias = Person.Alias,
                RecipientSources = [new("google", "contact", "v4", Person.Email!, "user")]
            }
        };
        var editor = new DeskEditor(DeskOperation.Find("contact")!, [DeskAccount.Private, Google],
            [new DeskReview(item)]);
        editor.Select("source", Person with { Id = item.Id, Version = item.Digest, OtherEmails = null });
        Assert.True(editor.Linked);
        Assert.False(editor.CanRemoveLink);
        Assert.False(editor.CanAddEmails);
        editor.Alias = "Updated nickname";
        Assert.Equal(item.Input.RecipientSources, editor.Build().RecipientSources);
        Assert.Null(editor.PreparationError(editor.Build()));
        editor.ClearResourceCommand.Execute(null);
        Assert.False(editor.Linked);
        Assert.Null(editor.Build().ResourceId);
        Assert.Null(editor.Build().RecipientSources);
    }

    [Fact]
    public void ExistingContactKeepsAdditionalAddressesAndRejectsInvalidOrUnrepresentableChanges()
    {
        var editor = new DeskEditor(DeskOperation.Find("contact")!, [DeskAccount.Private], []);
        editor.Select("source", Person with { OtherEmails = ["extra@example.test"] });
        var data = editor.Build();
        Assert.Equal("extra@example.test", Assert.Single(data.OtherEmails!));
        Assert.Equal(Person.ImportantDate, data.ImportantDate);
        Assert.Equal(Person.Relationship, data.Relationship);
        Assert.Null(DeskValidation.Error(data));
        Assert.NotNull(DeskValidation.Error(data with { OtherEmails = ["FIRST@example.test"] }));
        Assert.NotNull(DeskValidation.Error(data with { OtherEmails = ["two@example.test,three@example.test"] }));
        Assert.NotNull(DeskValidation.Error(data with { Provider = "google", ProviderAccountId = "user" }));
        var outlook = new DeskInput("contact", "microsoft", Person.Title)
        {
            ProviderAccountId = "other", Email = Person.Email, OtherEmails = ["b@example.test", "c@example.test", "d@example.test"]
        };
        Assert.NotNull(DeskValidation.Error(outlook));
    }

    [Theory]
    [InlineData("draft", 1)]
    [InlineData("send", 1)]
    [InlineData("organize", 1)]
    [InlineData("summary", 3)]
    public async Task MailSearchRespectsThreadAndMailboxState(string kind, int available)
    {
        var source = new DeskEntry("a", "Report", "Detail", "sender@example.test", "v1", "mail")
        {
            MailState = "unread", CanReply = true
        };
        using var host = new Host
        {
            Matches = new DeskSearch([
                source,
                source with { Id = "b", MailState = "draft", CanReply = false },
                source with { Id = "c", MailState = "read", CanReply = false }
            ], false)
        };
        using var desk = host.Create();
        await desk.RefreshAsync();
        desk.Create(DeskOperation.Find(kind)!);
        var editor = desk.Editor!;
        editor.Account = editor.Accounts.Single(row => row.Provider == "microsoft");
        editor.Action = editor.Actions.Single(row => row.Value == "read");
        desk.Choose("source");
        await desk.SearchAsync();
        Assert.Equal(available, desk.Results.Length);
        desk.Pick(desk.Results[0]);
        if (editor.Operation.IsOrganize)
        {
            editor.Action = editor.Actions.Single(row => row.Value == "unread");
            Assert.NotNull(editor.PreparationError(editor.Build()));
        }
        else if (editor.Operation.IsMail)
        {
            editor.Body = "Reply";
            var input = editor.Build() with { AttachmentId = DocumentId };
            Assert.Null(editor.PreparationError(input));
            Assert.NotNull(editor.PreparationError(input with { To = ["other@example.test"] }));
            Assert.NotNull(DeskValidation.Error(input with { Bcc = ["hidden@example.test"] }));
        }
        Assert.Empty(host.Decisions);
    }

    [Theory]
    [InlineData("changed", "changed")]
    [InlineData("unchanged", "matches")]
    [InlineData("unavailable", "verify")]
    [InlineData("unknown", "verify")]
    public async Task CheckMailboxDraftAndPrepareOnlyAnIndependentCopy(string status, string hint)
    {
        using var host = new Host { DraftCheck = status };
        host.Pending = host.Pending with
        {
            Status = "completed",
            Input = new DeskInput("draft", "google", "Project") { ProviderAccountId = "user", Body = "Saved text" }
        };
        using var desk = host.Create();
        await desk.RefreshAsync();
        await desk.OpenAsync(ReviewId);
        Assert.True(desk.Review!.CanCheckDraft);
        await desk.CheckDraftAsync();
        Assert.Contains(hint, desk.Message);
        Assert.Null(host.LastInput);
        desk.CopyDraft();
        await desk.PrepareAsync();
        Assert.Equal("Saved text", host.LastInput!.Body);
        Assert.Equal("draft", host.LastInput.Kind);
        Assert.Null(host.LastInput.Id);
        Assert.Null(host.LastInput.Revision);
        Assert.Empty(host.Decisions);
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("revise")]
    [InlineData("cloud")]
    public async Task HandOffAPrivateVoiceProposalWithoutCopyingUnrelatedFields(string purpose)
    {
        using var host = new Host();
        host.Document = host.Pending with
        {
            Id = DocumentId, Status = "completed", Details = ["Private", FileEvidence],
            Input = new DeskInput("document", "local", "Safe")
            {
                Body = "Document text", Format = "docx", ReplySubject = "Your report", ReplyBody = Untrusted
            }
        };
        using var desk = host.Create();
        await desk.RefreshAsync();
        await desk.OpenAsync(DocumentId);
        Assert.True(desk.Review!.CanReuseDocument);
        Assert.Contains(desk.Review.Fields, field => field.Value == Untrusted);
        desk.ReuseDocument(purpose);
        var editor = desk.Editor!;
        if (purpose == "cloud")
        {
            Assert.True(editor.IsCloudCopy);
            Assert.Null(editor.Account);
            editor.Account = editor.Accounts.Single(row => row.Provider == "microsoft");
            editor.Body = "Changed";
            await desk.PrepareAsync();
            Assert.Null(host.LastInput);
            editor.Body = "Document text";
            Assert.Equal("docx", editor.Format!.Value);
        }
        else if (purpose == "revise")
        {
            Assert.Equal(DeskAccount.Private, Assert.Single(editor.Accounts));
            editor.Body = "Revised private text";
        }
        await desk.PrepareAsync();
        var input = host.LastInput!;
        Assert.Null(input.Id);
        Assert.Null(input.Revision);
        Assert.Null(input.ReplySubject);
        Assert.Null(input.ReplyBody);
        Assert.Null(input.To);
        if (purpose == "draft")
        {
            Assert.Equal("draft", input.Kind);
            Assert.Equal("Your report", input.Title);
            Assert.Equal(Untrusted, input.Body);
            Assert.Equal(DocumentId, input.AttachmentId);
            Assert.Null(input.SourceDocumentId);
        }
        else
        {
            Assert.Equal(DocumentId, input.SourceDocumentId);
            Assert.Equal("document", input.Kind);
            Assert.Equal(purpose == "revise" ? "Revised private text" : "Document text", input.Body);
        }
        Assert.Empty(host.Decisions);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CloudApprovalChecksPrivateSourceAgain(bool changed)
    {
        using var host = new Host();
        host.Document = host.Pending with
        {
            Id = DocumentId, Status = "completed", Details = ["Private", FileEvidence],
            Input = new DeskInput("document", "local", "Safe") { Body = changed ? "Changed" : "Text", Format = "docx" }
        };
        host.Pending = host.Pending with
        {
            Details = [FileEvidence, "Copy"],
            Input = new DeskInput("document", "google", "Safe")
            {
                Body = "Text", Format = "docx", ProviderAccountId = "user", SourceDocumentId = DocumentId
            }
        };
        using var desk = host.Create();
        await desk.RefreshAsync();
        await desk.OpenAsync(ReviewId);
        await desk.ApproveAsync();
        Assert.Equal(changed ? 0 : 1, host.Decisions.Count);
    }

    [Theory]
    [InlineData("desk_google_docs_disabled", "Google Docs API")]
    [InlineData("desk_google_people_disabled", "Google People API")]
    [InlineData("desk_onedrive_license_required", "OneDrive access")]
    [InlineData("desk_onedrive_private_folder_required", "private folder")]
    public async Task ShowActionableProviderErrorsWithoutRenderingRawMessages(string code, string expected)
    {
        using var host = new Host { SearchFailure = code };
        using var desk = host.Create();
        await desk.RefreshAsync();
        desk.Create(DeskOperation.Find("document")!);
        desk.Editor!.Account = desk.Editor.Accounts.Single(row => row.Provider == "microsoft");
        desk.Choose("folder");
        Assert.Contains("exact path", desk.SearchHint);
        await desk.SearchAsync();
        Assert.Contains(expected, desk.Message);
        Assert.DoesNotContain(Untrusted, desk.Message);
    }
}
