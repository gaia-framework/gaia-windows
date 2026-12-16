using System;
using System.Linq;
using System.Threading;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ShellPage
{
    private readonly DispatcherTimer summaryTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly IUserSettingsService deviceSettings = App.Current.ServiceHost.Services.GetRequiredService<IUserSettingsService>();
    private readonly IGaiaAuthorizationNotifications? authorization = App.Current.ServiceHost.Services
        .GetRequiredService<IGaiaTokenProvider>() as IGaiaAuthorizationNotifications;
    private int summaryVersion;
    private bool activityInProgress;

    private void AttachActivity()
    {
        if (_notificationService is IActivityUpdates updates)
            updates.ActivityChanged += ActivityHint;

        if (App.MainWindow != null)
            App.MainWindow.Activated += ShellActivated;

        if (authorization != null)
            authorization.AuthorizationChanged += ActivityAccountChanged;

        deviceSettings.SettingChanged += ActivitySettingChanged;
        summaryTimer.Tick += ReadActivitySummary;
        PositionActivity();
        summaryTimer.Start();
    }

    private void DetachActivity()
    {
        if (_notificationService is IActivityUpdates updates)
            updates.ActivityChanged -= ActivityHint;

        if (App.MainWindow != null)
            App.MainWindow.Activated -= ShellActivated;

        if (authorization != null)
            authorization.AuthorizationChanged -= ActivityAccountChanged;

        deviceSettings.SettingChanged -= ActivitySettingChanged;
        summaryTimer.Tick -= ReadActivitySummary;
        summaryTimer.Stop();
    }

    private void ActivitySettingChanged(object? sender, string key)
    {
        if (key == ActivityPage.PinKey)
            DispatcherQueue.TryEnqueue(PositionActivity);
    }

    private void PositionActivity()
    {
        if (_isDetached)
            return;

        var promote = activityInProgress || deviceSettings.Get(ActivityPage.PinKey, false);
        var menu = mainNav.MenuItems;
        var anchor = menu.OfType<NavigationViewItem>().First(item =>
            item.Tag as string == (promote ? "Knowledge" : "ConnectedDevices"));
        var old = menu.IndexOf(ActivityNavigationItem);
        if (old < 0 || old + 1 == menu.IndexOf(anchor))
            return;

        var selected = mainNav.SelectedItem;
        menu.RemoveAt(old);
        menu.Insert(menu.IndexOf(anchor), ActivityNavigationItem);
        mainNav.SelectedItem = selected;
    }

    private void ActivityHint() => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_isDetached)
            summaryTimer.Start();
    });

    private void ActivityAccountChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        summaryVersion++;
        ActivityNavigationItem.InfoBadge = null;
        activityInProgress = false;
        PositionActivity();
        ActivityHint();
    });

    private void ShellActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
            ActivityHint();
    }

    private async void ReadActivitySummary(object? sender, object args)
    {
        summaryTimer.Stop();
        var version = ++summaryVersion;
        var services = App.Current.ServiceHost.Services;
        var endpoint = services.GetRequiredService<IGaiaEndpointProvider>();
        var server = endpoint.ApiBaseUrl;
        var generation = authorization?.AuthorizationGeneration;

        ActivitySummary? state;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            state = await services.GetRequiredService<ActivityClient>().SummaryAsync(timeout.Token);
        }
        catch (Exception)
        {
            // Older servers and offline sessions have no current badge.
            state = null;
        }

        if (_isDetached || generation != authorization?.AuthorizationGeneration ||
            server != endpoint.ApiBaseUrl || version != summaryVersion)
            return;

        ActivityNavigationItem.InfoBadge = state?.NeedsYou > 0 ? new InfoBadge { Value = state.NeedsYou } : null;
        activityInProgress = state?.Active > 0 || state?.NeedsYou > 0;
        PositionActivity();
    }
}
