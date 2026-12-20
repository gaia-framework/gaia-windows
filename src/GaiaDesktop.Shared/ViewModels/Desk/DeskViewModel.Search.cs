using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Integrations.Desk;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public sealed partial class DeskViewModel
{
    private string target = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editing), nameof(Home))]
    private bool choosing;

    [ObservableProperty]
    private string searchHeading = "";

    [ObservableProperty]
    private string query = "";

    [ObservableProperty]
    private DeskEntry[] results = [];

    [ObservableProperty]
    private DeskAccount[] sources = [];

    [ObservableProperty]
    private DeskAccount? source;

    partial void OnSourceChanged(DeskAccount? value) => Results = [];

    partial void OnQueryChanged(string value) => Results = [];

    [RelayCommand]
    public void BrowsePeople()
    {
        if (!CanInteract || !Ready)
            return;

        Editor = new DeskEditor(DeskOperation.Find("draft")!, accounts, Reviews);
        Choose("people");
        target = "browse";
        SearchHeading = "Contacts and nicknames";
        Message = "Search by name or nickname. Choose an address to begin a private draft.";
    }

    [RelayCommand]
    public void Choose(string purpose)
    {
        if (!CanInteract || Editor == null || purpose is not ("people" or "folder" or "source" or "mailFolder"))
            return;

        target = purpose;
        SearchHeading = purpose switch
        {
            "people" => "Add a recipient",
            "folder" => "Choose a destination",
            "mailFolder" => Editor.DestinationLabel,
            _ => Editor.FindLabel
        };
        Sources = purpose == "people" ? Editor.PeopleSources.ToArray() : Editor.Account == null ? [] : [Editor.Account];
        Source = Sources.FirstOrDefault();
        Message = "";
        Choosing = true;
    }

    [RelayCommand]
    public void CloseSearch()
    {
        if (target == "browse")
            Editor = null;

        Choosing = false;
        target = "";
        Source = null;
        Sources = [];
        Results = [];
        Query = "";
        Message = "";
    }

    [RelayCommand]
    public Task SearchAsync() => RunAsync(async token =>
    {
        if (!Choosing || Source == null || Editor == null)
            return;

        Results = [];
        var name = target switch
        {
            "people" or "browse" => "contacts",
            "folder" => "files",
            "mailFolder" => "destinations",
            _ => Editor.Operation.Source!
        };
        var queryText = Query.Trim();
        var selected = Source;

        if (selected == DeskAccount.Private && name == "contacts")
        {
            Results = people.Where(entry => Allowed(entry) && Matches(entry, queryText)).ToArray();
        }
        else if (selected == DeskAccount.Private && name == "files" && Editor.Operation.Kind == "compare")
        {
            Results = Reviews.Where(review => review.CanExport)
                .Select(review => new DeskEntry(review.Item.Id, review.Title,
                    $"{review.Item.Input.Format} · {review.Item.CreatedAt.LocalDateTime:g}", Kind: "document"))
                .Where(entry => Allowed(entry) && Matches(entry, queryText)).ToArray();
        }
        else if (selected.CanSearch(name))
        {
            var matches = await client.SearchAsync(name, selected.Provider, selected.Id!, queryText, token);
            EnsureCurrent(token);

            if (Source != selected || queryText != Query.Trim() || !Choosing)
                return;

            Results = matches.Entries.Where(Allowed).ToArray();

            if (matches.Partial)
                Message = "Only some results are available. Try a more specific search.";
        }

        if (Results.Length == 0 && Message.Length == 0)
            Message = "No matching items in this account.";
    });

    [RelayCommand]
    public void Pick(DeskEntry entry)
    {
        if (!CanInteract || Editor == null || !Results.Contains(entry) || !Allowed(entry))
            return;

        if (target == "browse")
        {
            if (string.IsNullOrWhiteSpace(entry.Email) || DeskValidation.InvalidAddress(entry.Email))
            {
                Message = "This contact has no usable email address.";
                return;
            }

            target = "people";
        }

        if (target == "source" && Editor.Operation.Multiple)
        {
            var limit = Editor.Operation.Kind == "compare" ? 2 : 10;
            if (Editor.Selected.Count >= limit)
            {
                Message = $"You can select {limit} items. Choose Done to review or remove a selection.";
                return;
            }
        }

        if (target == "people" && (Source == null || string.IsNullOrWhiteSpace(entry.Version)))
        {
            Message = "Search for this contact again to confirm the current email address.";
            return;
        }

        Editor.Select(target, entry, Source);

        if (!Editor.Operation.Multiple || target != "source")
        {
            CloseSearch();
            return;
        }

        Results = Results.Where(candidate => candidate.Id != entry.Id).ToArray();
        Message = $"{Editor.Selected.Count} selected. Choose Done to review the selection.";
    }

    private bool Allowed(DeskEntry entry)
    {
        if (Editor == null || string.IsNullOrWhiteSpace(entry.Id))
            return false;

        return target switch
        {
            "folder" => entry.Kind == "folder",
            "mailFolder" => entry.Kind == (Editor.Action?.Value is "label" or "unlabel" ? "label" : "folder"),
            "browse" => true,
            "people" => entry.Email != null && !DeskValidation.InvalidAddress(entry.Email),
            "source" when Editor.Operation.Kind == "compare" =>
                entry.Kind == (Editor.Account == DeskAccount.Private ? "document" : "googleDoc")
                && Editor.Selected.All(row => row.Id != entry.Id),
            "source" when Editor.Operation.Kind == "edit" => entry.Kind == "googleDoc",
            "source" when Editor.Operation.Multiple => entry.Kind != "folder" && Editor.Selected.All(row => row.Id != entry.Id),
            "source" => entry.Kind != "folder" && !string.IsNullOrWhiteSpace(entry.Version),
            _ => false
        };
    }

    private static bool Matches(DeskEntry entry, string text) =>
        new[] { entry.Title, entry.Detail, entry.Email, entry.Phone, entry.Alias }.Any(value => value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true);
}
