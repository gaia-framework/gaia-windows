using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.ViewModels.Activity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace GaiaDesktop.WinUI.Views.Pages;

internal sealed class ActivityVisit
{
    private readonly IServiceProvider services = App.Current.ServiceHost.Services;
    private readonly string endpoint;
    private readonly long? account;
    private ActivityOrigin? origin;

    private ActivityVisit(ActivityOrigin? origin)
    {
        endpoint = services.GetRequiredService<IGaiaEndpointProvider>().ApiBaseUrl;
        account = (services.GetRequiredService<IGaiaTokenProvider>() as IGaiaAuthorizationNotifications)?.AuthorizationGeneration;
        this.origin = origin;
    }

    internal static void Open(ActivityOrigin? origin = null) => App.Current.ServiceHost.Services.GetRequiredService<INavigationService>()
        .NavigateTo(NavigationPageKeys.ActivityPage, new ActivityVisit(origin));

    internal ActivityOrigin? Take()
    {
        var first = origin;
        origin = null;
        return endpoint == services.GetRequiredService<IGaiaEndpointProvider>().ApiBaseUrl &&
            account == (services.GetRequiredService<IGaiaTokenProvider>() as IGaiaAuthorizationNotifications)?.AuthorizationGeneration
            ? first : null;
    }
}

public sealed partial class ActivityPage : Page, IDisposable
{
    internal const string PinKey = "PinActivity";
    private readonly IServiceProvider services = App.Current.ServiceHost.Services;
    private readonly ActivityViewModel vm;
    private readonly IUserSettingsService settings;
    private readonly IGaiaAuthorizationNotifications? auth;
    private readonly IActivityUpdates? updates;
    private readonly DispatcherTimer changes = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly CancellationTokenSource lifetime = new();
    private readonly CancellationToken token;
    private ContentDialog? dialog;
    private ActivityOrigin? origin;
    private string? requestedId;
    private bool binding;
    private bool disposed;

    private async void OpenDesk(object sender, RoutedEventArgs args)
        => await GaiaDesktop.WinUI.Views.Dialogs.DeskDialog.ShowDeskAsync(this,
            (sender as FrameworkElement)?.Tag as string);

    public ActivityPage()
    {
        vm = services.GetRequiredService<ActivityViewModel>();
        settings = services.GetRequiredService<IUserSettingsService>();
        auth = services.GetRequiredService<IGaiaTokenProvider>() as IGaiaAuthorizationNotifications;
        updates = services.GetRequiredService<INotificationService>() as IActivityUpdates;
        token = lifetime.Token;
        InitializeComponent();
        DataContext = vm;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        origin = (e.Parameter as ActivityVisit)?.Take();
        requestedId = e.Parameter as string;
    }

    private async void PageLoaded(object sender, RoutedEventArgs args)
    {
        if (auth != null)
            auth.AuthorizationChanged += ChangedAccount;

        if (updates != null)
            updates.ActivityChanged += Hint;

        if (App.MainWindow != null)
            App.MainWindow.Activated += Activated;

        changes.Tick += RefreshHint;
        PinOption.IsChecked = settings.Get(PinKey, false);
        Back.Visibility = Show(Frame.CanGoBack);
        await RefreshAsync();
        if (!disposed && origin != null && vm.CanDelegate && vm.Current)
            await ComposeAsync();
    }

    private void PageUnloaded(object sender, RoutedEventArgs args) => Dispose();

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        if (auth != null)
            auth.AuthorizationChanged -= ChangedAccount;

        if (updates != null)
            updates.ActivityChanged -= Hint;

        if (App.MainWindow != null)
            App.MainWindow.Activated -= Activated;

        changes.Stop();
        changes.Tick -= RefreshHint;
        _ = vm.ClearSelectionAsync();
        dialog?.Hide();
        lifetime.Cancel();
        lifetime.Dispose();
        origin = null;
        vm.Clear();
    }

    private void ChangedAccount() => DispatcherQueue.TryEnqueue(() =>
    {
        if (!disposed && !vm.Current)
        {
            Dispose();
            DataContext = null;
            Destination.ItemsSource = null;
            Workspace.Visibility = Visibility.Collapsed;
        }
    });

    private void Hint() => DispatcherQueue.TryEnqueue(() =>
    {
        if (!disposed)
            changes.Start();
    });

    private void Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
            Hint();
        else
        {
            if (previewing)
                dialog?.Hide();

            _ = vm.ClearSelectionAsync();
        }
    }

    private async void RefreshHint(object? sender, object args)
    {
        if (dialog != null || vm.Busy)
            return;

        changes.Stop();
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        await vm.RefreshAsync(token, requestedId);
        if (!disposed && vm.CanAct && vm.Message.Length == 0)
        {
            requestedId = null;
            if (showBriefing && vm.Briefing is { } briefing)
                await vm.LoadBriefingAsync(briefing.Destination, token);
            else if (!vm.SupportsBriefing)
                await vm.LoadBriefingAsync(vm.Destinations[0], token, probe: true);
        }

        Render();
    }

    private async void Reload(object sender, RoutedEventArgs args) => await RefreshAsync();

    private void Render(bool focus = false)
    {
        if (disposed || !vm.Current)
            return;

        binding = true;
        showBriefing &= vm.SupportsBriefing && vm.Briefing != null;
        BriefingTab.Visibility = Show(vm.SupportsBriefing);
        Tabs.SelectedItem = showBriefing ? BriefingTab : Tabs.Items[(int)vm.Section];
        BriefingPane.Visibility = Show(showBriefing);
        FeedFooter.Visibility = Feed.Visibility = Show(!showBriefing);
        EmptyFeed.Visibility = Show(!showBriefing && vm.Empty.Length > 0);
        OpenHistory.Visibility = Show(vm.Section != ActivitySection.History);
        ClaimOption.Visibility = Show(vm.CanClaim);
        LimitsOption.Visibility = Show(vm.CanSetPolicy);
        FreezeOption.Visibility = Show(vm.CanFreeze);
        FreezeOption.Text = vm.PolicyAction;
        var selected = showBriefing ? vm.Briefing!.Destination : vm.Filter;
        var filters = showBriefing
            ? vm.Destinations.Append(selected!).Distinct().ToArray()
            : new ActivityDestination[] { new("All destinations") }.Concat(vm.Destinations).ToArray();
        Destination.ItemsSource = filters;
        Destination.SelectedIndex = Math.Max(0, Array.IndexOf(filters, selected));
        binding = false;

        ArrangePanels();
        if (focus && vm.Selected != null)
        {
            Detail.ChangeView(null, 0, null, true);
            CloseItem.Focus(FocusState.Programmatic);
        }
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void SizeUpdated(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 540;
        Grid.SetRow(HeaderActions, compact ? 1 : 0);
        Grid.SetColumn(HeaderActions, compact ? 0 : 2);
        Grid.SetColumnSpan(HeaderActions, compact ? 3 : 1);
        HeaderActions.Margin = compact ? new Thickness(0, 8, 0, 0) : default;
        ArrangePanels();
    }

    private void ArrangePanels()
    {
        var split = vm.Selected != null && Workspace.ActualWidth >= 900;
        Panels.ColumnDefinitions[1].Width = split ? new GridLength(1.15, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(Detail, split ? 1 : 0);
        Detail.BorderThickness = split ? new Thickness(1, 0, 0, 0) : default;
        Detail.Padding = split ? new Thickness(20, 0, 0, 0) : default;
        Detail.Visibility = Show(vm.Selected != null);
        Inbox.Visibility = Show(split || vm.Selected == null);
    }

    private async void TabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (binding || !IsLoaded || sender.SelectedItem == null)
            return;

        requestedId = null;
        if (sender.SelectedItem == BriefingTab)
        {
            await ShowBriefingAsync(vm.Filter ?? vm.Briefing?.Destination ?? vm.Destinations[0]);
            return;
        }

        showBriefing = false;
        await vm.ChangeSectionAsync((ActivitySection)sender.Items.IndexOf(sender.SelectedItem), token);
        Render();
    }

    private async void DestinationChanged(object sender, SelectionChangedEventArgs args)
    {
        if (binding || !IsLoaded)
            return;

        if (showBriefing && Destination.SelectedItem is ActivityDestination destination)
            await ShowBriefingAsync(destination);
        else
        {
            vm.ChooseDestination(Destination.SelectedIndex > 0 ? Destination.SelectedItem as ActivityDestination : null);
            Render();
        }
    }

    private async void OpenRow(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is ActivityRow row)
        {
            await vm.OpenAsync(row, token);
            Render(true);
        }
    }

    private async void CloseDetail(object sender, RoutedEventArgs args)
    {
        await vm.OpenAsync(null, token);
        ArrangePanels();
        if (showBriefing)
            Tabs.Focus(FocusState.Programmatic);
        else
            Feed.Focus(FocusState.Programmatic);
    }

    private async void More(object sender, RoutedEventArgs args)
    {
        await vm.LoadMoreAsync(token);
        Render();
    }

    private void Recent(object sender, RoutedEventArgs args) => Tabs.SelectedItem = Tabs.Items[(int)ActivitySection.History];

    private void Pin(object sender, RoutedEventArgs args) => settings.Set(PinKey, PinOption.IsChecked);

    private void GoBack(object sender, RoutedEventArgs args)
    {
        if (Frame.CanGoBack)
            Frame.GoBack();
    }

    private void OpenWatchers(object sender, RoutedEventArgs args) =>
        services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.WatchersPage);

    private void OpenWorkflow(object sender, RoutedEventArgs args)
    {
        if (vm.CanAct && sender is Button { DataContext: ActivityEvidence { HasWorkflow: true } evidence })
            services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.WorkflowsPage, evidence.Step.ExecutionId);
    }

    private async void OpenSource(object sender, RoutedEventArgs args)
    {
        if (!vm.CanAct || vm.Selected?.Item is not { } item)
            return;

        await OpenSourceAsync(item);
    }

    private async Task OpenSourceAsync(ActivityItem item)
    {
        var nav = services.GetRequiredService<INavigationService>();
        switch (item.Source)
        {
            case "insight":
                nav.NavigateTo(NavigationPageKeys.InsightsPage, new InsightsPageVisit(new(item.ProjectId, item.AssistantId), false)
                {
                    InsightId = item.SourceId
                });
                break;
            case "watcher":
                nav.NavigateTo(NavigationPageKeys.WatchersPage, item.SourceId);
                break;
            case "workflow":
                nav.NavigateTo(NavigationPageKeys.WorkflowsPage, item.SourceId);
                break;
            case "task":
                nav.NavigateTo(NavigationPageKeys.TasksPage, item.SourceId);
                break;
            case "goal":
                nav.NavigateTo(NavigationPageKeys.InsightsPage, new InsightsPageVisit(new(item.ProjectId, item.AssistantId), false)
                {
                    GoalId = item.SourceId
                });
                break;
            default:
                if (item.ConversationId is { } id)
                    await OpenConversationAsync(id);
                break;
        }
    }

    private async Task OpenConversationAsync(string id)
    {
        try
        {
            var source = await services.GetRequiredService<IConversationService>().GetConversationByIdAsync(id);
            if (!disposed && vm.Current && source != null && source.Id == id)
            {
                services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.ChatPage, ConversationDto.FromConversation(source));
                return;
            }
        }
        catch (Exception)
        {
            // Never use a cached conversation if current access cannot be confirmed.
        }

        await ShowAsync("Conversation unavailable", Note("Check the connection and your access to this conversation."));
    }
}
