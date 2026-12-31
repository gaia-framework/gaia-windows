using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Integrations.Desk;

namespace GaiaDesktop.Shared.ViewModels.Desk;

public sealed partial class DeskViewModel
{
    private const string BrowseSearch = "browse";
    private const string FolderSearch = "folder";
    private const string MailFolderSearch = "mailFolder";
    private const string PeopleSearch = "people";
    private const string SourceSearch = "source";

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
    private ObservableCollection<DeskAccount> sources = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SearchHint))]
    private DeskAccount? source;

    public string SearchHint => target switch
    {
        PeopleSearch or BrowseSearch => "Choose the exact address. A contact may have more than one.",
        "link" => "Choose one address for a private nickname. The connected contact stays unchanged.",
        SourceSearch when Editor?.Operation.IsMail ?? false => "Only messages that support a threaded reply can be selected.",
        SourceSearch when Editor?.Operation.IsOrganize ?? false => "Drafts and messages already marked as requested are hidden.",
        _ when Source?.Provider == "microsoft" && (target == FolderSearch || Editor?.Operation.Source == "files")
            => "Leave blank to browse OneDrive or enter an exact path, such as /Documents/Report.docx.",
        _ => ""
    };

    partial void OnSourceChanged(DeskAccount? value) => Results = [];

    partial void OnQueryChanged(string value) => Results = [];

    [RelayCommand]
    public void BrowsePeople()
    {
        if (!CanInteract || !Ready)
            return;

        Editor = new DeskEditor(DeskOperation.Find("draft")!, accounts, Reviews);
        Choose(PeopleSearch);
        target = BrowseSearch;
        SearchHeading = "Contacts and nicknames";
        Message = "Search by name or nickname. Choose an address to begin a private draft.";
    }

    [RelayCommand]
    public void Choose(string purpose)
    {
        if (!CanInteract || Editor == null || purpose is not (PeopleSearch or FolderSearch or SourceSearch or MailFolderSearch or "link")
            || purpose == "link" && !Editor.CanLinkContact)
            return;

        target = purpose;
        SearchHeading = purpose switch
        {
            PeopleSearch => "Add a recipient",
            "link" => "Link a private nickname",
            FolderSearch => "Choose a destination",
            MailFolderSearch => Editor.DestinationLabel,
            _ => Editor.FindLabel
        };
        Sources = purpose switch
        {
            PeopleSearch => [.. Editor.PeopleSources],
            "link" => [.. Editor.PeopleSources.Where(source => source != DeskAccount.Private)],
            _ => Editor.Account == null ? [] : [Editor.Account]
        };
        Source = Sources.FirstOrDefault();
        Message = "";
        Choosing = true;
    }

    private void AddPeopleSources(DeskAccount[] added)
    {
        if (!Choosing || target is not (PeopleSearch or "link" or BrowseSearch))
            return;

        foreach (var account in added.Where(account => account.CanSearch("contacts")))
            Sources.Add(account);
    }

    [RelayCommand]
    public void CloseSearch()
    {
        if (target == BrowseSearch)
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
    public Task SearchAsync() => RunAsync(SearchAccountAsync);

    private bool IsCurrentSearch(DeskAccount selected, string queryText)
    {
        return this.Source == selected && queryText == this.Query.Trim() && this.Choosing;
    }

    private DeskEntry[] MatchingDocuments(string queryText)
    {
        return this.Reviews.Where(review => review.CanExport)
            .Select(review => new DeskEntry(review.Item.Id, review.Title,
                $"{review.Item.Input.Format} · {review.Item.CreatedAt.LocalDateTime:g}", Kind: "document"))
            .Where(entry => this.Allowed(entry) && Matches(entry, queryText)).ToArray();
    }

    private async Task SearchAccountAsync(CancellationToken token)
    {
        if (!Choosing || Source == null || !Sources.Contains(Source) || Editor == null)
            return;

        Results = [];
        var name = target switch
        {
            PeopleSearch or BrowseSearch or "link" => "contacts",
            FolderSearch => "files",
            MailFolderSearch => "destinations",
            _ => Editor.Operation.Source!
        };
        var queryText = Query.Trim();
        var selected = Source;

        if (selected == DeskAccount.Private && name == "contacts")
        {
            Results = SearchResults(people.Where(entry => Matches(entry, queryText)));
        }
        else if (selected == DeskAccount.Private && name == "files" && Editor.Operation.Kind == "compare")
        {
            Results = MatchingDocuments(queryText);
        }
        else if (selected.CanSearch(name))
        {
            var matches = await client.SearchAsync(name, selected.Provider, selected.Id!, queryText, token);
            EnsureCurrent(token);

            if (!IsCurrentSearch(selected, queryText))
                return;

            Results = SearchResults(matches.Entries);

            if (matches.Partial)
                Message = "Only some results are available. Try a more specific search.";
        }

        if (Results.Length == 0 && Message.Length == 0)
            Message = "No matching items in this account.";
    }

    [RelayCommand]
    public void Pick(DeskEntry entry)
    {
        if (!CanInteract || Editor == null || !Results.Contains(entry) || !Allowed(entry))
            return;

        if (SelectionError(Editor, entry) is { } error)
        {
            Message = error;
            return;
        }

        if (target == BrowseSearch)
            target = PeopleSearch;

        Editor.Select(target, entry, Source);

        if (!Editor.Operation.Multiple || target != SourceSearch)
        {
            CloseSearch();
            return;
        }

        Results = Results.Where(candidate => candidate.Id != entry.Id).ToArray();
        Message = $"{Editor.Selected.Count} selected. Choose Done to review the selection.";
    }

    private string? SelectionError(DeskEditor editor, DeskEntry entry)
    {
        if (target == BrowseSearch && (string.IsNullOrWhiteSpace(entry.Email) || DeskValidation.InvalidAddress(entry.Email)))
            return "This contact has no usable email address.";

        if (target == SourceSearch && editor.Operation.Multiple)
        {
            var limit = editor.Operation.Kind == "compare" ? 2 : 10;
            if (editor.Selected.Count >= limit)
                return $"You can select {limit} items. Choose Done to review or remove a selection.";
        }

        if (target is PeopleSearch or BrowseSearch or "link" && (Source == null || string.IsNullOrWhiteSpace(entry.Version)))
            return "Search for this contact again to confirm the current email address.";

        return null;
    }

    private DeskEntry[] SearchResults(IEnumerable<DeskEntry> entries)
    {
        if (target is PeopleSearch or BrowseSearch or "link")
            entries = entries.SelectMany(Addresses);

        return entries.Where(Allowed).ToArray();
    }

    private static IEnumerable<DeskEntry> Addresses(DeskEntry entry)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var address in (entry.OtherEmails ?? []).Prepend(entry.Email))
        {
            if (address == null || DeskValidation.InvalidAddress(address) || !seen.Add(address))
                continue;

            // A provider's detail can name the primary address, even when choosing another.
            var detail = string.Join(" · ", new[] { entry.Alias, entry.Phone, entry.Relationship }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            yield return entry with { Email = address, Detail = entry.OtherEmails?.Length > 0 ? detail : entry.Detail };
        }

        if (seen.Count == 0)
            yield return entry;
    }

    private bool Allowed(DeskEntry entry)
    {
        if (Editor == null || string.IsNullOrWhiteSpace(entry.Id))
            return false;

        return target switch
        {
            FolderSearch => entry.Kind == FolderSearch,
            MailFolderSearch => entry.Kind == (Editor.Action?.Value is "label" or "unlabel" ? "label" : FolderSearch),
            BrowseSearch => true,
            PeopleSearch or "link" => entry.Email != null && !DeskValidation.InvalidAddress(entry.Email),
            SourceSearch when !Editor.CanUseMessage(entry) => false,
            SourceSearch when Editor.Operation.Kind == "compare" =>
                entry.Kind == (Editor.Account == DeskAccount.Private ? "document" : "googleDoc")
                && Editor.Selected.All(row => row.Id != entry.Id),
            SourceSearch when Editor.Operation.Kind == "edit" => entry.Kind == "googleDoc",
            SourceSearch when Editor.Operation.Multiple => entry.Kind != FolderSearch && Editor.Selected.All(row => row.Id != entry.Id),
            SourceSearch => entry.Kind != FolderSearch && !string.IsNullOrWhiteSpace(entry.Version),
            _ => false
        };
    }

    private static bool Matches(DeskEntry entry, string text) =>
        new[] { entry.Title, entry.Detail, entry.Email, entry.Phone, entry.Alias, entry.Relationship, entry.ImportantDate }
            .Concat(entry.OtherEmails ?? []).Any(value => value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true);
}
