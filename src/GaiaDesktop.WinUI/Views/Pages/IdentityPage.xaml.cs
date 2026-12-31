using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Identity;
using GaiaDesktop.Shared.ViewModels.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class IdentityPage : Page, IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _token;
    private IdentityPageVisit _visit = new(null, "GAIA", null);
    private string? _assistantId => _visit.AssistantId;
    private string _identityName => _visit.Name;
    private bool _ready;
    private bool _initializing;
    private bool _confirming;
    private double _listOffset;
    private ContentDialog? _confirmation;
    private enum ConfirmationAction { Forget, Reset, Share, Retire }
    private IdentityJournalRow? _selected;

    public IdentityJournalViewModel ViewModel { get; }

    public IdentityPage()
    {
        _token = _lifetime.Token;
        ViewModel = App.Current.ServiceHost.Services.GetRequiredService<IdentityJournalViewModel>();
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _visit = e.Parameter as IdentityPageVisit ?? new(null, "GAIA", null);
        _initializing = true;
        PageHeading.Text = $"{_identityName} identity";
        BackToOrigin.Visibility = VisibilityFor(Frame?.CanGoBack == true);
        ViewModel.ScopeId = _visit.Scope;
        ViewModel.ProfileProjectId = _visit.ProfileProject;
        ViewModel.Query = _visit.Query;
        ViewModel.Kind = _visit.Kind;
        ViewModel.Author = _visit.Author;
        ViewModel.EntryStatus = _visit.Status;
        ViewModel.From = _visit.From is { } start ? new DateTimeOffset(start.LocalDateTime.Date) : null;
        ViewModel.To = _visit.Through is { } end ? new DateTimeOffset(end.LocalDateTime.Date.AddDays(1)) : null;
        await ViewModel.InitializeAsync(_assistantId, _token, _identityName);
        if (_token.IsCancellationRequested) return;
        RestoreFilters();
        await RestorePagesAsync();
        if (_token.IsCancellationRequested) return;
        ShowList();
        if (_visit.Selected is { } selected)
        {
            await ViewModel.LoadDetailAsync(selected.Id, _token);
            if (_token.IsCancellationRequested) return;
            if (ViewModel.Detail is { } detail)
            {
                ShowEntry(FindSnapshot(selected, detail.Entry));
                await OpenDetailSectionAsync(selected.Section, detail);
                if (_token.IsCancellationRequested) return;
                RestoreDraft(selected.Revision, detail.Entry.Revision);
            }
        }
        _listOffset = _visit.ListOffset;
        Workspace.UpdateLayout();
        Scroller.ChangeView(null, _listOffset, null, true);
        DetailScroller.ChangeView(null, _visit.DetailOffset, null, true);
        _initializing = false;
        SyncState();
    }

    private void RestoreDraft(long previous, long current)
    {
        if (_visit.Draft is not null && previous == current)
        {
            Editor.Visibility = Visibility.Visible;
            Correction.Text = _visit.Draft;
        }
    }

    private async Task RestorePagesAsync()
    {
        while (ViewModel.Entries.Count < _visit.Rows && ViewModel.HasMore && !_token.IsCancellationRequested)
        {
            var count = ViewModel.Entries.Count;
            await ViewModel.OlderAsync(_token);
            if (ViewModel.Entries.Count == count) break;
        }
        if (Sections.SelectedItem == ChangesTab)
        {
            await ViewModel.LoadChangesAsync(false, _token);
            while (ViewModel.Changes.Count < _visit.Changes && ViewModel.HasMoreChanges && !_token.IsCancellationRequested)
            {
                var count = ViewModel.Changes.Count;
                await ViewModel.LoadChangesAsync(true, _token);
                if (ViewModel.Changes.Count == count) break;
            }
        }
    }

    private void RestoreFilters()
    {
        var locations = ViewModel.Scopes.Where(scope => scope.Id is not null).ToList();
        ProfileLocation.ItemsSource = ChangesLocation.ItemsSource = locations;
        ProfileLocation.SelectedItem = ChangesLocation.SelectedItem = locations.Find(s => s.Id == (_visit.ProfileProject ?? "personal"));
        Location.SelectedItem = ViewModel.Scopes.FirstOrDefault(s => s.Id == _visit.Scope);
        Search.Text = _visit.Query ?? string.Empty;
        SelectTag(Kind, _visit.Kind);
        SelectTag(Author, _visit.Author);
        SelectTag(EntryStatus, _visit.Status);
        FromDate.Date = _visit.From;
        ThroughDate.Date = _visit.Through;
        if (_visit.Section == "Changes")
            Sections.SelectedItem = ChangesTab;
        else if (_visit.Section == "Journal")
            Sections.SelectedItem = JournalTab;
        else
            Sections.SelectedItem = OverviewTab;
    }

    private static void SelectTag(ComboBox box, string? value) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(item => item.Tag as string == value);

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _visit.Scope = ViewModel.ScopeId;
        _visit.ProfileProject = ViewModel.ProfileProjectId;
        _visit.Query = ViewModel.Query;
        _visit.Kind = ViewModel.Kind;
        _visit.Author = ViewModel.Author;
        _visit.Status = ViewModel.EntryStatus;
        _visit.From = FromDate.Date;
        _visit.Through = ThroughDate.Date;
        _visit.Rows = ViewModel.Entries.Count;
        _visit.Changes = ViewModel.Changes.Count;
        _visit.Selected = _selected is null ? null : Snapshot(_selected.Entry);

        _visit.Draft = Editor.Visibility == Visibility.Visible ? Correction.Text : null;
        if (Sections.SelectedItem == ChangesTab)
            _visit.Section = "Changes";
        else if (Sections.SelectedItem == JournalTab)
            _visit.Section = "Journal";
        else
            _visit.Section = "Overview";
        _visit.ListOffset = Scroller.Visibility == Visibility.Visible ? Scroller.VerticalOffset : _listOffset;
        _visit.DetailOffset = DetailScroller.VerticalOffset;
        _confirmation?.Hide();
        _ready = false;
        Dispose();
        base.OnNavigatedFrom(e);
    }

    public void Dispose()
    {
        if (_token.IsCancellationRequested) return;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private void OnPageBack(object sender, RoutedEventArgs e)
    {
        if (Frame.CanGoBack) Frame.GoBack();
    }

    private void OnWorkspaceSizeChanged(object sender, SizeChangedEventArgs e) => ArrangeWorkspace();

    private void ArrangeWorkspace()
    {
        if (DetailScroller is null) return;
        var split = _selected is not null && Workspace.ActualWidth >= 940;
        DetailColumn.Width = split ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Workspace.ColumnSpacing = split ? 12 : 0;
        Grid.SetColumn(DetailScroller, split ? 1 : 0);
        Grid.SetColumnSpan(DetailScroller, split ? 1 : 2);
        Scroller.Visibility = VisibilityFor(_selected is null || split);
        DetailScroller.Visibility = VisibilityFor(_selected is not null);
    }

    private void OnOverviewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (OptionsPane is null) return;
        var wide = e.NewSize.Width >= 660;
        OptionsColumn.Width = wide ? new GridLength(0.5, GridUnitType.Star) : new GridLength(0);
        OverviewPane.ColumnSpacing = wide ? 28 : 0;
        Grid.SetColumn(OptionsPane, wide ? 1 : 0);
        Grid.SetRow(OptionsPane, wide ? 0 : 1);
    }

    private void OnFilterSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Kind is null) return;
        var wide = e.NewSize.Width >= 660;
        TypeColumn.Width = wide ? new GridLength(0.7, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumnSpan(Search, wide ? 1 : 3);
        Grid.SetColumnSpan(Kind, wide ? 1 : 2);
        Grid.SetRow(Location, wide ? 0 : 1);
        Grid.SetColumn(Location, wide ? 1 : 0);
        Grid.SetRow(Kind, wide ? 0 : 1);
        Grid.SetColumn(Kind, wide ? 2 : 1);
    }

    private void SyncState()
    {
        if (_lifetime.IsCancellationRequested) return;
        _ready = false;
        MarkSelected();
        var settings = ViewModel.Settings;
        Mode.SelectedIndex = settings is null ? -1 : (int)settings.Mode;
        Mode.IsEnabled = settings is not null && (settings.Available || settings.Mode != IdentityMode.Off);
        ((ComboBoxItem)Mode.Items[1]).IsEnabled = ViewModel.CanSelectMode(IdentityMode.Use);
        ((ComboBoxItem)Mode.Items[2]).IsEnabled = ViewModel.CanSelectMode(IdentityMode.Learn);
        ModeHint.Text = settings switch
        {
            null => "Identity settings are unavailable.",
            { Available: false } => "Adaptive Identity is unavailable on this server.",
            { HistoryEnabled: false } => "Reference conversation history is off. Enable it in Memory settings to use adaptive identity in chats.",
            { ConversationLearningEnabled: false } => "Learn from future conversations is off. Existing identity entries remain available for review.",
            { ReflectionConfigured: false } => "This server has no reflection model configured. New reflections are unavailable.",
            { Shadow: true } => "The server evaluates new reflections in shadow mode. It does not save them.",
            { LearningAvailable: false } => "Learning is unavailable. Check the memory and server settings.",
            { Mode: IdentityMode.Learn } => "Learns from eligible conversations. Fresh chats are excluded.",
            { Mode: IdentityMode.Use } => "Uses existing experiences. New conversations do not enter this journal.",
            _ => "Adaptive Identity is off. You can still review retained entries.",
        };
        ShowRuntimeStatus(settings);
        ReflectButton.IsEnabled = settings?.Mode == IdentityMode.Learn && ViewModel.CanSelectMode(IdentityMode.Learn);
        OlderButton.Visibility = VisibilityFor(ViewModel.HasMore);
        JournalEmpty.Visibility = VisibilityFor(ViewModel.JournalLoaded && ViewModel.Entries.Count == 0);
        ChangesEmpty.Visibility = VisibilityFor(ViewModel.ChangesLoaded && ViewModel.Changes.Count == 0);
        OlderChanges.Visibility = VisibilityFor(ViewModel.HasMoreChanges);
        ProfileEmpty.Visibility = VisibilityFor(ViewModel.ProfileLoaded && ViewModel.Profile.Count == 0);
        LatestReflection.Visibility = VisibilityFor(ViewModel.LatestReflectionLoaded);
        LatestReflection.Text = ViewModel.LatestReflection is { } reflection
            ? $"Last reflection recorded {reflection.Entry.RecordedAt.ToLocalTime():g} · {reflection.Scope}."
            : "No reflection has been recorded in this location.";
        OpenReflection.Visibility = VisibilityFor(ViewModel.LatestReflection is not null);
        _ready = true;
    }

    private void ShowRuntimeStatus(IdentitySettings? settings)
    {
        this.WorkerState.Visibility = VisibilityFor(settings?.Worker is not null);
        if (settings?.Worker is { } worker)
        {
            var state = worker.Status switch { "running" => "Running", "stale" => "Last heartbeat is overdue", _ => "Unavailable" };
            var seen = worker.LastSeenAt is { } at ? $" · Last seen {at.ToLocalTime():g}" : string.Empty;
            var pending = worker.OldestPendingAgeMs is { } age ? $" · Oldest pending reflection {Math.Max(0, age / 60000)} min" : string.Empty;
            this.WorkerState.Text = $"Reflection worker · {state}{seen}{pending}";
        }
        this.VoiceSupport.Visibility = VisibilityFor(settings?.VoiceRoutes is not null);
        if (settings?.VoiceRoutes is { } routes)
        {
            this.VoiceRoutes.Text = string.Join("\n\n", DescribeRoute("Managed calls", routes.Managed),
                DescribeRoute("Realtime gateway", routes.Gateway), DescribeRoute("Direct provider calls", routes.Direct),
                "Your identity mode and chat settings apply on every route. Fresh calls exclude adaptive identity.");
        }
    }

    private static Visibility VisibilityFor(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private static string DescribeRoute(string name, IdentityVoiceRoute route)
    {
        var capabilities = new List<string>();
        if (route.Profile) capabilities.Add("uses the learned profile");
        if (route.SelfMemoryTools) capabilities.Add("can search the journal");
        if (route.LearnsFromFinalSpeech) capabilities.Add("can learn from confirmed caller speech");
        return capabilities.Count == 0 ? $"{name} do not support adaptive identity."
            : $"{name} · {string.Join(", ", capabilities)}.";
    }

}
