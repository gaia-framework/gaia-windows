using Gaia.Sdk.Integrations.Desk;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public sealed record DeskMessage(string Provider, string AccountId, string MessageId, int Number = 0)
{
    public string Label => Number == 0 ? $"Open in {Mailbox}" : $"Open message {Number} in {Mailbox}";

    private string Mailbox => Provider == "google" ? "Gmail" : "Outlook";

    internal static IEnumerable<DeskMessage> OriginalMessages(DeskInput input)
    {
        if (input.Provider is not ("google" or "microsoft") || string.IsNullOrWhiteSpace(input.ProviderAccountId))
            yield break;

        if (input.Kind is "send" or "draft" && !string.IsNullOrWhiteSpace(input.ResourceId))
            yield return new(input.Provider, input.ProviderAccountId, input.ResourceId);

        if (input.Kind is "summary" or "organize" && input.Ids is { Length: > 0 and <= 10 } ids)
        {
            foreach (var message in SelectedMessages(input.Provider, input.ProviderAccountId, ids))
                yield return message;
        }
    }

    private static IEnumerable<DeskMessage> SelectedMessages(string provider, string accountId, string[] ids)
    {
        for (var i = 0; i < ids.Length; i++)
        {
            if (!string.IsNullOrWhiteSpace(ids[i]))
                yield return new(provider, accountId, ids[i], ids.Length == 1 ? 0 : i + 1);
        }
    }
}

public sealed partial class DeskViewModel
{
    public IEnumerable<DeskMessage> OriginalMessages => Review is { } currentReview
        ? DeskMessage.OriginalMessages(currentReview.Item.Input).Where(CanRead) : [];

    public string MailboxLabel
    {
        get
        {
            if (Review?.Item.Input is not { Kind: "send" or "draft", ProviderAccountId: { } id } input)
                return "";

            var account = accounts.FirstOrDefault(account => account.Provider == input.Provider && account.Id == id);
            var label = account?.Label ?? $"{input.Provider} · {id}";
            return input.Kind == "send" ? $"From · {label}" : $"Save draft in · {label}";
        }
    }

    private bool CanRead(DeskMessage source) => accounts.Any(account => account.Provider == source.Provider
        && account.Id == source.AccountId && account.CanSearch("mail"));

    public Task OpenMessageAsync(DeskMessage source, Func<Uri, Task<bool>> launch) => RunAsync(async token =>
    {
        if (!IsCurrentMessage(source))
        {
            Message = "This message is unavailable. Check mailbox access in Integrations.";
            return;
        }

        try
        {
            var uri = await client.GetMessageLinkAsync(source.Provider, source.AccountId, source.MessageId, token);
            EnsureCurrent(token);
            if (IsCurrentMessage(source) && await launch(uri))
                return;
        }
        catch (Exception) when (!token.IsCancellationRequested && Current)
        {
            // Older servers, missing mail and disabled links all leave the review intact.
        }

        if (Current)
            Message = "Couldn’t open that message. Check the original in your mailbox.";
    });

    private bool IsCurrentMessage(DeskMessage source) => CanRead(source)
        && (OriginalMessages.Contains(source) || Following && FollowUps.Any(row => row.Original == source));
}
