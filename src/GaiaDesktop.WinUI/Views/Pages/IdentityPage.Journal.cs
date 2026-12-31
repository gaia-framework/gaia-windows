using System;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Identity;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class IdentityPage
{
    private async void OnSectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (DetailPane is null || _initializing) return;
        _visit.Parents.Clear();
        _listOffset = 0;
        ShowList();
        if (_ready && sender.SelectedItem == ChangesTab) await LoadChangesAsync(false);
    }

    private void ShowList()
    {
        _selected = null;
        MarkSelected();
        Sections.Visibility = Visibility.Visible;
        DetailPane.Visibility = Editor.Visibility = Visibility.Collapsed;
        Location.Visibility = Visibility.Visible;
        JournalPane.Visibility = VisibilityFor(Sections.SelectedItem == JournalTab);
        OverviewPane.Visibility = VisibilityFor(Sections.SelectedItem == OverviewTab);
        ChangesPane.Visibility = VisibilityFor(Sections.SelectedItem == ChangesTab);
        ArrangeWorkspace();
        Scroller.ChangeView(null, _listOffset, null, true);
    }

    private async void OnLocationChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || Location.SelectedItem is not IdentityScopeOption scope) return;
        ViewModel.ScopeId = scope.Id;
        await RefreshAsync();
    }

    private async void OnProfileLocationChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || ProfileLocation.SelectedItem is not IdentityScopeOption scope) return;
        ViewModel.ProfileProjectId = scope.Id == "personal" ? null : scope.Id;
        _ready = false;
        ChangesLocation.SelectedIndex = ProfileLocation.SelectedIndex;
        _ready = true;
        await RefreshAsync();
    }

    private async void OnChangesLocationChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || ChangesLocation.SelectedItem is not IdentityScopeOption scope) return;
        ViewModel.ProfileProjectId = scope.Id == "personal" ? null : scope.Id;
        _ready = false;
        ProfileLocation.SelectedIndex = ChangesLocation.SelectedIndex;
        _ready = true;
        await RefreshAsync();
    }

    private async Task LoadChangesAsync(bool append)
    {
        await ViewModel.LoadChangesAsync(append, _token);
        SyncState();
    }

    private async void OnOlderChanges(object sender, RoutedEventArgs e) => await LoadChangesAsync(true);

    private async void OnKindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        ViewModel.Kind = (Kind.SelectedItem as ComboBoxItem)?.Tag as string;
        await RefreshAsync();
    }

    private async void OnApplyFilters(object sender, RoutedEventArgs args)
    {
        if (FromDate.Date?.Date > ThroughDate.Date?.Date)
        {
            FilterError.Visibility = Visibility.Visible;
            return;
        }

        FilterError.Visibility = Visibility.Collapsed;
        ViewModel.Author = (Author.SelectedItem as ComboBoxItem)?.Tag as string;
        ViewModel.EntryStatus = (EntryStatus.SelectedItem as ComboBoxItem)?.Tag as string;
        ViewModel.From = FromDate.Date is { } start ? new DateTimeOffset(start.LocalDateTime.Date) : null;
        ViewModel.To = ThroughDate.Date is { } end ? new DateTimeOffset(end.LocalDateTime.Date.AddDays(1)) : null;
        await RefreshAsync();
    }

    private async void OnClearFilters(object sender, RoutedEventArgs args)
    {
        Author.SelectedIndex = EntryStatus.SelectedIndex = 0;
        FromDate.Date = ThroughDate.Date = null;
        FilterError.Visibility = Visibility.Collapsed;
        ViewModel.Author = ViewModel.EntryStatus = null;
        ViewModel.From = ViewModel.To = null;
        await RefreshAsync();
    }

    private async void OnSearch(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        ViewModel.Query = args.QueryText.Trim();
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        _visit.Parents.Clear();
        _listOffset = 0;
        ShowList();
        var refresh = ViewModel.RefreshAsync(_token);
        SyncState();
        await refresh;
        SyncState();
    }

    private async void OnModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || Mode.SelectedItem is not ComboBoxItem item || !Enum.TryParse<IdentityMode>(item.Tag as string, out var mode)) return;
        await ViewModel.ApplyModeAsync(mode, _token);
        SyncState();
    }

    private async void OnReflect(object sender, RoutedEventArgs e)
    {
        await ViewModel.ReflectAsync(_token);
        SyncState();
    }

    private async void OnOlder(object sender, RoutedEventArgs e)
    {
        await ViewModel.OlderAsync(_token);
        SyncState();
    }

    private void OnOpenEntry(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: IdentityJournalRow row })
        {
            _visit.Parents.Clear();
            ShowEntry(row);
        }
    }

    private void OnLatestReflection(object sender, RoutedEventArgs e)
    {
        if (ViewModel.LatestReflection is { } row) { _visit.Parents.Clear(); ShowEntry(row); }
    }

    private async void OnCause(object sender, RoutedEventArgs e)
    {
        if (_selected?.Entry.CauseEntryId is not { } cause) return;
        await OpenLinkedAsync(cause);
    }

    private async Task OpenLinkedAsync(string id)
    {
        if (_selected is not { } original) return;
        await ViewModel.LoadDetailAsync(id, _token);
        if (_token.IsCancellationRequested || _selected != original || ViewModel.Detail is not { } detail) return;
        _visit.Parents.Push(Snapshot(original.Entry));
        ShowEntry(ViewModel.Row(detail.Entry));
    }

    private IdentityEntryRef Snapshot(IdentityJournalEntry entry) =>
        new(entry.Id, entry.Revision, entry.RecordedAt, CurrentDetailSection, DetailScroller.VerticalOffset);

    private IdentityJournalRow FindSnapshot(IdentityEntryRef snapshot, IdentityJournalEntry current) =>
        ViewModel.Changes.FirstOrDefault(row => row.Entry.Id == snapshot.Id && row.Entry.Revision == snapshot.Revision &&
            row.Entry.RecordedAt == snapshot.RecordedAt) ?? ViewModel.Row(current);

    private void MarkSelected()
    {
        foreach (var item in ViewModel.Profile.Concat(ViewModel.Entries).Concat(ViewModel.Changes))
            item.IsSelected = _selected is { } selected && item.Entry.Id == selected.Entry.Id &&
                item.Entry.Revision == selected.Entry.Revision && item.Entry.RecordedAt == selected.Entry.RecordedAt;
    }

    private void ShowEntry(IdentityJournalRow row)
    {
        if (Scroller.Visibility == Visibility.Visible) _listOffset = Scroller.VerticalOffset;
        _selected = row;
        MarkSelected();
        var entry = row.Entry;
        History.ItemsSource = null;
        DetailPane.Visibility = Visibility.Visible;
        Editor.Visibility = Visibility.Collapsed;
        RelatedLinks.ItemsSource = ActionReceipts.ItemsSource = null;
        SetDetailSection(IdentityDetailSection.Entry);
        ArrangeWorkspace();
        if (_visit.Parents.Count > 0)
            EntryBack.Content = "Back to previous entry";
        else if (Sections.SelectedItem == OverviewTab)
            EntryBack.Content = "Back to overview";
        else if (Sections.SelectedItem == ChangesTab)
            EntryBack.Content = "Back to profile changes";
        else
            EntryBack.Content = "Back to journal";
        DetailHeading.Text = row.Heading;
        DetailText.Text = row.Content;
        BeforeChange.Text = entry.PreviousContent is { } previous ? $"Previously: {previous}" : string.Empty;
        BeforeChange.Visibility = VisibilityFor(entry.PreviousContent is not null);
        CauseButton.Visibility = VisibilityFor(entry.CauseEntryId is not null);
        DetailDates.Text = $"{row.Attribution} · Revision {entry.Revision}\nExperienced {entry.OccurredAt.ToLocalTime():g} · Recorded {entry.RecordedAt.ToLocalTime():g}";
        Evidence.Text = entry.Evidence;
        LinksEmpty.Visibility = ReceiptsEmpty.Visibility = Visibility.Collapsed;
        OpenSourceButton.IsEnabled = !string.IsNullOrEmpty(entry.ConversationId);
        SourceError.Visibility = Visibility.Collapsed;
        ShareButton.Visibility = VisibilityFor(_assistantId is not null && entry.Kind == "lesson" && !entry.Retired);
        PinButton.Content = entry.Pinned ? "Unpin" : "Pin";
        RetireButton.Content = entry.Retired ? "Restore" : "Retire";
        DetailScroller.ChangeView(null, 0, null, true);
    }

    private bool _switchingEntrySection;

    private IdentityDetailSection CurrentDetailSection
    {
        get
        {
            if (EntrySections.SelectedItem == EvidenceTab)
                return IdentityDetailSection.Evidence;

            if (EntrySections.SelectedItem == RevisionsTab)
                return IdentityDetailSection.Revisions;

            return IdentityDetailSection.Entry;
        }
    }

    private void SetDetailSection(IdentityDetailSection section)
    {
        DetailProblem.IsOpen = false;
        _switchingEntrySection = true;
        if (section == IdentityDetailSection.Evidence)
            EntrySections.SelectedItem = EvidenceTab;
        else if (section == IdentityDetailSection.Revisions)
            EntrySections.SelectedItem = RevisionsTab;
        else
            EntrySections.SelectedItem = EntryTab;
        EntrySection.Visibility = VisibilityFor(section == IdentityDetailSection.Entry);
        EvidenceSection.Visibility = VisibilityFor(section == IdentityDetailSection.Evidence);
        RevisionsSection.Visibility = VisibilityFor(section == IdentityDetailSection.Revisions);
        _switchingEntrySection = false;
    }

    private async void OnEntrySectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_switchingEntrySection && _selected is not null)
            await OpenDetailSectionAsync(CurrentDetailSection);
    }

    private async void OnRetryDetailSection(object sender, RoutedEventArgs args) =>
        await OpenDetailSectionAsync(CurrentDetailSection);

    private async Task OpenDetailSectionAsync(IdentityDetailSection section, IdentityJournalDetail? known = null)
    {
        if (_selected is not { } row) return;
        SetDetailSection(section);
        if (section == IdentityDetailSection.Evidence && RelatedLinks.ItemsSource is null)
        {
            if (known is null) await ViewModel.LoadDetailAsync(row.Entry.Id, _token);
            var detail = known ?? ViewModel.Detail;
            if (_token.IsCancellationRequested || _selected != row) return;
            if (detail?.Entry.Id != row.Entry.Id)
            {
                DetailProblem.IsOpen = CurrentDetailSection == section;
                return;
            }
            RelatedLinks.ItemsSource = detail.Related.Select(item => new IdentityRelatedRow(ViewModel.Row(item.Entry), item.Relation)).ToArray();
            ActionReceipts.ItemsSource = detail.Actions.Select((action, index) => new IdentityReceiptRow(action, index + 1)).ToArray();
            LinksEmpty.Visibility = VisibilityFor(detail.Related.Count == 0);
            ReceiptsEmpty.Visibility = VisibilityFor(detail.Actions.Count == 0);
        }
        else if (section == IdentityDetailSection.Revisions && History.ItemsSource is null)
        {
            await LoadHistoryAsync(row, section);
        }
    }

    private async Task LoadHistoryAsync(IdentityJournalRow row, IdentityDetailSection section)
    {
        await ViewModel.LoadRevisionsAsync(row.Entry, _token);
        if (_token.IsCancellationRequested || _selected != row) return;
        var revisions = ViewModel.Revisions.Where(item => item.Entry.Id == row.Entry.Id).OrderByDescending(item => item.Entry.Revision).ToList();
        if (revisions.Count > 0)
            History.ItemsSource = revisions.Select((item, index) =>
                new IdentityRevisionRow(item, index == 0, revisions.ElementAtOrDefault(index + 1)?.Entry)).ToArray();
        else DetailProblem.IsOpen = CurrentDetailSection == section;
    }

    private async void OnRelatedEntry(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: IdentityRelatedRow related })
            await OpenLinkedAsync(related.Row.Entry.Id);
    }

    private async void OnOpenSource(object sender, RoutedEventArgs e)
    {
        if (_selected is not { Entry.ConversationId: { Length: > 0 } id } original) return;
        OpenSourceButton.IsEnabled = false;
        try
        {
            var services = App.Current.ServiceHost.Services;
            var conversation = await services.GetRequiredService<IConversationService>().GetConversationByIdAsync(id);
            if (_lifetime.IsCancellationRequested || _selected != original) return;
            if (conversation is null)
            {
                SourceError.Text = "The source conversation is unavailable.";
                SourceError.Visibility = Visibility.Visible;
                return;
            }

            services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.ChatPage,
                new IdentitySourceTarget(ConversationDto.FromConversation(conversation), original.Entry.MessageId));
        }
        catch (Exception)
        {
            if (!_lifetime.IsCancellationRequested)
            {
                SourceError.Text = "Could not open the source conversation.";
                SourceError.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            OpenSourceButton.IsEnabled = true;
        }
    }

    private async void OnBack(object sender, RoutedEventArgs e)
    {
        if (_visit.Parents.TryPop(out var parent))
        {
            await ViewModel.LoadDetailAsync(parent.Id, _token);
            if (!_token.IsCancellationRequested && ViewModel.Detail is { } detail)
            {
                ShowEntry(FindSnapshot(parent, detail.Entry));
                await OpenDetailSectionAsync(parent.Section, detail);
                if (!_token.IsCancellationRequested)
                {
                    DetailScroller.UpdateLayout();
                    DetailScroller.ChangeView(null, parent.ScrollOffset, null, true);
                }
            }
        }
        else ShowList();
    }
}
