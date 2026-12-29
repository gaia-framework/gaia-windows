using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Integrations.Desk;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public sealed partial class DeskViewModel
{
    private const string DraftPurpose = "draft";

    [RelayCommand]
    public Task CheckDraftAsync() => RunAsync(async token =>
    {
        if (!(Review?.CanCheckDraft ?? false))
            return;

        var result = await client.CheckDraftAsync(Review.Item.Id, token);
        EnsureCurrent(token);
        Message = result.Status switch
        {
            "unchanged" => "The mailbox draft still matches the saved copy.",
            "changed" => "The draft changed in the mailbox. Check it there. Preparing a copy uses the version shown here.",
            _ => "Couldn’t verify the mailbox draft. Check it there before using this saved copy."
        };
    });

    [RelayCommand]
    public void CopyDraft()
    {
        if (!CanInteract || !CanUseDraft || Review == null)
            return;

        Editor = DeskEditor.NewCopy(accounts, Reviews, Review.Item.Input);
        Review = null;
        Message = "This creates a separate draft from the version shown here. The original stays unchanged.";
    }

    [RelayCommand]
    public void ReuseDocument(string purpose)
    {
        if (!CanInteract || !(Review?.CanReuseDocument ?? false) || purpose is not (DraftPurpose or "revise" or "cloud"))
            return;

        var item = Review.Item;
        var originalInput = item.Input;
        DeskInput input;
        if (purpose == DraftPurpose)
            input = new DeskInput(DraftPurpose, "local", originalInput.ReplySubject ?? originalInput.Title)
            {
                AttachmentId = item.Id,
                Body = originalInput.ReplyBody
            };
        else
            input = new DeskInput("document", purpose == "cloud" ? "" : "local", originalInput.Title)
            {
                SourceDocumentId = item.Id,
                Body = originalInput.Body,
                Format = originalInput.Format
            };

        Editor = DeskEditor.NewCopy(accounts, Reviews, input);
        Review = null;
        Message = purpose == DraftPurpose ? "Check the attachment and choose a recipient. Saving a draft does not send it." : "";
    }
}
