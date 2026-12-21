using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Integrations.Desk;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public sealed partial class DeskViewModel
{
    [RelayCommand]
    public Task CheckDraftAsync() => RunAsync(async token =>
    {
        if (Review?.CanCheckDraft != true)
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
        if (!CanInteract || Review?.CanReuseDocument != true || purpose is not ("draft" or "revise" or "cloud"))
            return;

        var item = Review.Item;
        var source = item.Input;
        var input = purpose == "draft"
            ? new DeskInput("draft", "local", source.ReplySubject ?? source.Title)
            {
                AttachmentId = item.Id,
                Body = source.ReplyBody
            }
            : new DeskInput("document", purpose == "cloud" ? "" : "local", source.Title)
            {
                SourceDocumentId = item.Id,
                Body = source.Body,
                Format = source.Format
            };

        Editor = DeskEditor.NewCopy(accounts, Reviews, input);
        Review = null;
        Message = purpose == "draft" ? "Check the attachment and choose a recipient. Saving a draft does not send it." : "";
    }
}
