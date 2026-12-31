using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Core;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.ViewModels.Insights;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace GaiaDesktop.WinUI.Views.Pages;

internal sealed record InsightsPageVisit(InsightScope Scope, bool Settings)
{
    internal sealed record Position(string Server, long Generation, InsightTab Tab, string Id, int Revision, int Loaded,
        double ListOffset, double DetailOffset, string? SourceMessageId);

    internal Position? ReturnTo { get; init; }

    internal string? GoalId { get; init; }

    internal string? InsightId { get; init; }

    internal bool Delivery { get; init; }

    internal static void Open(string? projectId = null, string? assistantId = null, bool settings = false) =>
        App.Current.ServiceHost.Services.GetRequiredService<INavigationService>()
            .NavigateTo(NavigationPageKeys.InsightsPage, new InsightsPageVisit(new(projectId, assistantId), settings));
}

public sealed partial class InsightsPage : Page, IDisposable
{
    private readonly InsightsViewModel viewModel;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(45) };
    private readonly DispatcherTimer changes = new() { Interval = TimeSpan.FromMilliseconds(240) };
    private readonly CancellationTokenSource lifetime = new();
    private readonly CancellationToken token;
    private InsightsPageVisit? visit;
    private string? target;
    private InsightTab beforeSettings;
    private bool binding;
    private ContentDialog? dialog;
    private bool disposed;

    public InsightsPage()
    {
        InitializeComponent();
        viewModel = App.Current.ServiceHost.Services.GetRequiredService<InsightsViewModel>();
        token = lifetime.Token;
        DataContext = viewModel;
        ConnectContinuity();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        visit = e.Parameter as InsightsPageVisit;
        target = e.Parameter as string;
    }

    private async void PageLoaded(object sender, RoutedEventArgs args)
    {
        viewModel.AuthorizationChanged += AuthorizationChanged;
        viewModel.InsightsChanged += InsightsChanged;
        if (App.MainWindow != null)
            App.MainWindow.Activated += Activated;

        timer.Tick += Tick;
        changes.Tick += FlushChanges;
        timer.Start();
        var position = visit?.ReturnTo;
        var services = App.Current.ServiceHost.Services;
        if (position != null && (services.GetRequiredService<IGaiaEndpointProvider>().ApiBaseUrl != position.Server ||
            (services.GetRequiredService<IGaiaTokenProvider>() as IGaiaAuthorizationNotifications)?.AuthorizationGeneration != position.Generation))
        {
            visit = null;
            position = null;
        }

        var tab = position?.Tab ?? (visit switch
        {
            { GoalId: not null } => InsightTab.Continuity,
            { Settings: true } => InsightTab.Settings,
            _ => InsightTab.Inbox
        });
        await LoadAsync(tab, visit?.Scope ?? new(), position?.Id ?? visit?.InsightId ?? target);
        FocusDestination();

        if (position == null || token.IsCancellationRequested || viewModel.Selected?.Data.Id != position.Id)
            return;

        await RestoreLoadedRowsAsync(position.Loaded);

        if (token.IsCancellationRequested || !viewModel.Current || viewModel.Selected?.Data.Id != position.Id)
            return;

        ArrangePanels();
        Workspace.UpdateLayout();
        FindControl<ScrollViewer>(Inbox)?.ChangeView(null, position.ListOffset, null, true);
        if (viewModel.Selected.Data.Revision == position.Revision)
        {
            Detail.ChangeView(null, position.DetailOffset, null, true);
            var focus = position.SourceMessageId == null ? DiscussButton : FindControl<Button>(Detail,
                button => button.DataContext is InsightCitation citation && citation.Data.MessageId == position.SourceMessageId);
            (focus ?? CloseItem).Focus(FocusState.Programmatic);
        }
        else
            CloseItem.Focus(FocusState.Programmatic);
    }

    private async Task RestoreLoadedRowsAsync(int loaded)
    {
        while (viewModel.Rows.Count < loaded && viewModel.HasMore && !token.IsCancellationRequested)
        {
            var count = viewModel.Rows.Count;
            await viewModel.LoadMoreAsync(token);
            if (viewModel.Rows.Count <= count)
                break;
        }
    }

    private void FocusDestination()
    {
        if (visit?.Delivery == true && !token.IsCancellationRequested && viewModel.Tab == InsightTab.Settings)
            FocusSettingsSection("Delivery");

        if (visit?.GoalId is { } goalId && !token.IsCancellationRequested && viewModel.Tab == InsightTab.Continuity)
        {
            ContinuityPane.UpdateLayout();
            var button = FindControl<Button>(ContinuityPane, candidate =>
                candidate.DataContext is InsightGoalCard card && card.Data.Id == goalId);
            button?.StartBringIntoView();
            button?.Focus(FocusState.Programmatic);
        }
    }

    private static T? FindControl<T>(DependencyObject root, Predicate<T>? match = null) where T : DependencyObject
    {
        if (root is T current && (match == null || match(current)))
            return current;

        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); ++index)
            if (FindControl(VisualTreeHelper.GetChild(root, index), match) is { } child)
                return child;

        return null;
    }

    private void NavigateFromDetail(object destination, string? sourceMessageId = null)
    {
        var services = App.Current.ServiceHost.Services;
        if (viewModel.Selected?.Data is not { } item || token.IsCancellationRequested || !viewModel.Current ||
            services.GetRequiredService<IGaiaTokenProvider>() is not IGaiaAuthorizationNotifications authorization)
            return;

        // Save only identifiers and offsets. Back re-fetches the original authorized scope and item.
        var origin = new InsightsPageVisit(viewModel.Scope, false)
        {
            ReturnTo = new(services.GetRequiredService<IGaiaEndpointProvider>().ApiBaseUrl,
                authorization.AuthorizationGeneration, viewModel.Tab, item.Id, item.Revision, viewModel.Rows.Count,
                FindControl<ScrollViewer>(Inbox)?.VerticalOffset ?? 0, Detail.VerticalOffset, sourceMessageId)
        };
        var frame = Frame;
        services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.ChatPage, destination);
        if (frame.Content is ChatPage && frame.BackStack.LastOrDefault()?.SourcePageType == typeof(InsightsPage))
            frame.BackStack[frame.BackStack.Count - 1] = new PageStackEntry(typeof(InsightsPage), origin, null);
    }

    private void PageUnloaded(object sender, RoutedEventArgs args) => Dispose();

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        timer.Stop();
        timer.Tick -= Tick;
        changes.Stop();
        changes.Tick -= FlushChanges;
        viewModel.AuthorizationChanged -= AuthorizationChanged;
        viewModel.InsightsChanged -= InsightsChanged;
        if (App.MainWindow != null)
            App.MainWindow.Activated -= Activated;

        lifetime.Cancel();
        lifetime.Dispose();
        dialog?.Hide();
        viewModel.Invalidate();
    }

    private void AuthorizationChanged()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!token.IsCancellationRequested && !viewModel.Current)
            {
                dialog?.Hide();
                viewModel.Invalidate();
                ArrangePanels();
            }
        });
    }

    private async void Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
            await SyncAsync();
    }

    private async void Tick(object? sender, object args) => await SyncAsync();

    private void InsightsChanged(InsightChange change) => DispatcherQueue.TryEnqueue(() =>
    {
        if (token.IsCancellationRequested || !viewModel.Current ||
            (change == InsightChange.Review && viewModel.Tab is not (InsightTab.CatchUp or InsightTab.Continuity)) ||
            (viewModel.Tab == InsightTab.Settings && change != InsightChange.Preferences))
            return;

        if (change is InsightChange.Withdrawal or InsightChange.Preferences)
        {
            dialog?.Hide();
            viewModel.ClearPrivateContent();
            ArrangePanels();
        }

        // Coalesce a replay burst, including hints received while a request is in flight.
        changes.Start();
    });

    private async void FlushChanges(object? sender, object args)
    {
        if (binding || viewModel.Busy || dialog != null)
            return;

        changes.Stop();
        if (viewModel.CanInteract && !token.IsCancellationRequested)
            await LoadAsync(viewModel.Tab, viewModel.Scope);
    }

    private Task SyncAsync()
    {
        if (!viewModel.CanInteract || binding || viewModel.Tab == InsightTab.Settings ||
            dialog != null || token.IsCancellationRequested)
            return Task.CompletedTask;

        return LoadAsync(viewModel.Tab, viewModel.Scope);
    }

    private async Task LoadAsync(InsightTab tab, InsightScope scope, string? id = null)
    {
        if (binding || token.IsCancellationRequested || viewModel.Busy)
            return;

        binding = true;
        try
        {
            var changed = viewModel.Tab != tab || viewModel.Scope != scope;
            await viewModel.LoadAsync(tab, scope, token, id, fromAlert: target != null && id == target);
            if (token.IsCancellationRequested)
                return;

            Project.SelectedItem = viewModel.Projects.FirstOrDefault(filter => filter.Id == viewModel.Scope.ProjectId);
            Assistant.SelectedItem = viewModel.Assistants.FirstOrDefault(filter => filter.Id == viewModel.Scope.AssistantId);
            ArrangePanels();

            if (viewModel.Tab != InsightTab.Settings)
            {
                Tabs.SelectedItem = Tabs.Items[(int)viewModel.Tab];
                CompactTabs.SelectedIndex = (int)viewModel.Tab;
            }

            if (changed)
            {
                if (tab == InsightTab.Settings)
                {
                    SelectSettingsSection("General");
                    SettingsScroll.ChangeView(null, 0, null, true);
                }

                QuietPanel.ChangeView(null, 0, null, true);
                ContinuityPane.ScrollToTop();
                FindControl<ScrollViewer>(Inbox)?.ChangeView(null, 0, null, true);
            }
        }
        finally
        {
            binding = false;
        }
    }

    private void SizeUpdated(object sender, SizeChangedEventArgs e) => ArrangePanels();

    private void ArrangePanels()
    {
        if (viewModel == null || token.IsCancellationRequested)
            return;

        var settings = viewModel.Tab == InsightTab.Settings;
        var quiet = viewModel.Tab == InsightTab.Quiet;
        var detail = viewModel.Selected != null;
        var split = detail && Workspace.ActualWidth >= 920;
        ArrangeDetail(detail, split);
        var width = split ? (Workspace.ActualWidth - Workspace.Padding.Left) / 2.2 : Workspace.ActualWidth;
        ArrangeTabs(width);
        var continuity = viewModel.Tab == InsightTab.Continuity && viewModel.Continuity != null;
        ContinuityPane.Visibility = Visible(continuity);
        ContinuityTab.Visibility = CompactContinuity.Visibility = Visible(viewModel.CanUseContinuity);
        OpenGrouped.Visibility = Visible(viewModel.CanUseContinuity && viewModel.Tab is InsightTab.Briefing or InsightTab.CatchUp);
        ItemList.Visibility = Visible(!continuity && (!quiet || viewModel.Quiet == null));
        QuietPanel.Visibility = Visible(quiet && viewModel.Quiet != null);
        ArrangeQuietEditor(width);
        ArrangeScope();
        ArrangeSettingsPanel(settings);
    }

    private void ArrangeSettingsPanel(bool settings)
    {
        Panels.Visibility = Visible(!settings);
        SettingsPanel.Visibility = Visible(settings && (viewModel.Settings != null || viewModel.CanRevokeAll));
        Heading.Text = settings ? "Insight settings" : "Insights";
        SettingsHeader.Visibility = PreferencesEditor.Visibility = SaveSettings.Visibility = SaveHint.Visibility = Visible(viewModel.Settings != null);
        ArrangeSettings();
        SettingsLabel.Visibility = Visible(Workspace.ActualWidth >= 520);
        Back.Visibility = Visible(settings || (visit != null && Frame.CanGoBack));
        SettingsButton.Visibility = Visible(!settings);
        StatusButton.Visibility = Visible(!settings);
        ReloadButton.Visibility = Visible(!settings || viewModel.Settings == null);
        Inbox.SelectedItem = viewModel.Rows.FirstOrDefault(row => row.Data.Id == viewModel.Selected?.Data.Id);
    }

    private void ArrangeScope()
    {
        var personalOnly = viewModel.Projects.Count == 1 && viewModel.Assistants.Count == 1 &&
            viewModel.Scope is { ProjectId: null, AssistantId: null };
        PersonalScope.Visibility = Visible(personalOnly);
        Project.Visibility = Visible(!personalOnly && viewModel.Projects.Count > 0);
        Assistant.Visibility = Visible(!personalOnly && viewModel.Assistants.Count > 0);
    }

    private void ArrangeQuietEditor(double width)
    {
        var sideBySide = width >= 880;
        this.QuietLayout.ColumnDefinitions[1].Width = sideBySide ? new GridLength(1.2, GridUnitType.Star) : new GridLength(0);
        this.QuietLayout.ColumnSpacing = sideBySide ? 16 : 0;
        Grid.SetColumn(this.QuietEditor, sideBySide ? 1 : 0);
        Grid.SetRow(this.QuietEditor, sideBySide ? 0 : 1);
    }

    private void ArrangeTabs(double width)
    {
        var compactThreshold = viewModel switch
        {
            { CanUseContinuity: true } => 742,
            { CanReview: true } => 550,
            _ => 390
        };
        var compact = width < compactThreshold;
        Tabs.Visibility = Visible(!compact);
        CompactTabs.Visibility = Visible(compact);
        ReviewTab.Visibility = QuietTab.Visibility = CompactReview.Visibility = CompactQuiet.Visibility = Visible(viewModel.CanReview);
    }

    private void ArrangeDetail(bool detail, bool split)
    {
        var detailColumn = split ? 1 : 0;
        this.Panels.ColumnDefinitions[1].Width = split ? new GridLength(1.2, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(this.Detail, detailColumn);
        this.Detail.Visibility = Visible(detail);
        this.Detail.BorderThickness = split ? new Thickness(1, 0, 0, 0) : default;
        this.Detail.Padding = split ? new Thickness(20, 0, 0, 0) : default;
        this.InboxPanel.Visibility = Visible(split || !detail);
    }

    private static Visibility Visible(bool enabled) => enabled ? Visibility.Visible : Visibility.Collapsed;

    private async void TabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!binding && IsLoaded && sender.SelectedItem != null)
            await LoadAsync((InsightTab)sender.Items.IndexOf(sender.SelectedItem), viewModel.Scope);
    }

    private async void CompactTabChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!binding && IsLoaded && CompactTabs.SelectedIndex >= 0)
            await LoadAsync((InsightTab)CompactTabs.SelectedIndex, viewModel.Scope);
    }

    private async void Acknowledge(object sender, RoutedEventArgs args)
    {
        await viewModel.AcknowledgeAsync(token);
        ArrangePanels();
        if (viewModel.Rows.Count > 0)
            Inbox.ScrollIntoView(viewModel.Rows[0]);
    }

    private async void CompareQuiet(object sender, RoutedEventArgs args)
    {
        await viewModel.CompareQuietAsync(token);
        ArrangePanels();
        if (viewModel.Quiet?.HasPreview == true)
            QuietPanel.ChangeView(null, 0, null, true);
    }

    private async void ScopeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!binding && Project.SelectedItem is InsightFilter project && Assistant.SelectedItem is InsightFilter assistant)
            await LoadAsync(viewModel.Tab, new(project.Id, assistant.Id));
    }

    private async void OpenItem(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is not InsightRow row)
            return;

        await viewModel.SelectAsync(row.Data.Id, token);
        ArrangePanels();
        Detail.ChangeView(null, 0, null, true);
        CloseItem.Focus(FocusState.Programmatic);
    }

    private void CloseDetail(object sender, RoutedEventArgs args)
    {
        var row = Inbox.SelectedItem;
        viewModel.CloseDetail();
        ArrangePanels();
        if (viewModel.Tab == InsightTab.Continuity)
        {
            ContinuityPane.FocusLink();
            return;
        }

        if (row != null && Inbox.ContainerFromItem(row) is ListViewItem item)
            item.Focus(FocusState.Programmatic);
        else
            Inbox.Focus(FocusState.Programmatic);
    }

    private async void Reload(object sender, RoutedEventArgs args) =>
        await LoadAsync(viewModel.Tab, viewModel.Scope);

    private async void CheckNow(object sender, RoutedEventArgs args) =>
        await viewModel.RequestCheckAsync(token);

    private async void More(object sender, RoutedEventArgs args) =>
        await viewModel.LoadMoreAsync(token);

    private async void OpenSettings(object sender, RoutedEventArgs args)
    {
        beforeSettings = viewModel.Tab;
        await LoadAsync(InsightTab.Settings, viewModel.Scope);
    }

    private async void Save(object sender, RoutedEventArgs args)
    {
        var draft = viewModel.Settings;
        if (draft?.TurningOff == true && !await ConfirmAsync("Turn off Insights?",
            "This deletes your goals and Insights history and removes permissions across devices. Source records and separate tasks stay in place. To keep your goals, settings and history, cancel and choose Pause checks.",
            "Turn off and clear"))
            return;

        if (draft?.Reliability?.GrantingReminders == true && !await ConfirmAsync("Schedule reminders automatically?",
            "GAIA may create reminder tasks for new Personal commitments with a confirmed time from eligible chats. " +
            "Turning this permission off later keeps scheduled tasks. You can manage them in Scheduled tasks.", "Allow and save"))
            return;

        if (draft == null || viewModel.Settings != draft || !viewModel.Current)
            return;

        await viewModel.SaveAsync(token);
        ArrangePanels();
    }

    private async void CancelSettings(object sender, RoutedEventArgs args) => await BackAsync();

    private async void GoBack(object sender, RoutedEventArgs args) => await BackAsync();

    private async Task BackAsync()
    {
        if (viewModel.Busy)
            return;

        if (Frame.CanGoBack && (visit?.Settings == true || viewModel.Tab != InsightTab.Settings))
            Frame.GoBack();
        else
            await LoadAsync(beforeSettings, viewModel.Scope);
    }
}
