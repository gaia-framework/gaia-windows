using Gaia.Sdk.Core;
using Gaia.Sdk.Integrations.Desk;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.ViewModels.Desk;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Windows.System;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class DeskDialog : ContentDialog
{
    private readonly DeskViewModel vm;
    private readonly IGaiaAuthorizationNotifications? authority;
    private readonly string? reviewId;
    private bool askAboutMail;
    private readonly DispatcherTimer expiry = new();

    private DeskDialog(string? itemId)
    {
        var services = App.Current.ServiceHost.Services;
        vm = services.GetRequiredService<DeskViewModel>();
        authority = services.GetRequiredService<IGaiaTokenProvider>() as IGaiaAuthorizationNotifications;
        reviewId = itemId;
        InitializeComponent();
        DataContext = vm;
    }

    public static async Task ShowDeskAsync(FrameworkElement owner, string? reviewId = null)
    {
        if (owner.XamlRoot == null || !owner.IsLoaded)
            return;

        var dialog = new DeskDialog(reviewId)
        {
            XamlRoot = owner.XamlRoot,
            RequestedTheme = owner.ActualTheme
        };
        var generation = dialog.authority?.AuthorizationGeneration;

        try
        {
            // Both the chat and its inline voice panel can open Desk. Realized rows
            // behind the modal are no longer evidence that an approval was visible.
            ResetCoveredChatTimings(owner);
            await dialog.ShowAsync();

            if (dialog.askAboutMail && owner.IsLoaded && owner.XamlRoot == dialog.XamlRoot
                && generation == dialog.authority?.AuthorizationGeneration)
                App.Current.ServiceHost.Services.GetRequiredService<INavigationService>()
                    .NavigateTo(NavigationPageKeys.ChatPage, new DeskMailChat());
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // Another native dialog can win the race to the same XamlRoot.
        }
        finally
        {
            dialog.Clear();
        }
    }

    private static void ResetCoveredChatTimings(DependencyObject owner)
    {
        for (DependencyObject? current = owner; current != null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is not ChatPage chat)
                continue;

            chat.ChatViewModel.RenderTimings?.Reset();
            return;
        }
    }

    private async void OpenedDesk(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (authority != null)
            authority.AuthorizationChanged += SessionChanged;

        vm.PropertyChanged += Updated;
        expiry.Tick += CheckExpiry;
        SyncSection();
        await vm.InitializeAsync(reviewId);
    }

    private void AskAboutMail(object sender, RoutedEventArgs args)
    {
        if (!vm.Home || !vm.MailSection || !vm.CanInteract)
            return;

        askAboutMail = true;
        Hide();
    }

    private void SyncSection()
    {
        Sections.SelectedItem = vm.Section switch
        {
            DeskSection.People => PeopleTab,
            DeskSection.Files => FilesTab,
            _ => MailTab
        };
    }

    private void SectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!IsLoaded || !vm.Home || !vm.CanInteract || sender.SelectedItem == null)
            return;

        if (sender.SelectedItem == PeopleTab)
            vm.Section = DeskSection.People;
        else if (sender.SelectedItem == FilesTab)
            vm.Section = DeskSection.Files;
        else
            vm.Section = DeskSection.Mail;
    }

    private async void OpenMessage(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: DeskMessage source })
            await vm.OpenMessageAsync(source, async uri => await Launcher.LaunchUriAsync(uri));
    }

    private async void LoadMailTools(Expander sender, ExpanderExpandingEventArgs args)
    {
        if (vm.MailTools is { } tools)
            await tools.LoadAsync();
    }

    private void ClosingDesk(ContentDialog sender, ContentDialogClosingEventArgs args) => Clear();

    private void CheckExpiry(object? sender, object args)
    {
        vm.CheckReviewExpiry();
        ScheduleExpiry();
    }

    private void ScheduleExpiry()
    {
        expiry.Stop();
        if (vm.Review is not { IsPending: true } review || vm.DecisionBlocked)
            return;

        var remaining = review.Item.ExpiresAt - DateTimeOffset.UtcNow;
        expiry.Interval = TimeSpan.FromMilliseconds(Math.Clamp(remaining.TotalMilliseconds, 500, TimeSpan.FromDays(1).TotalMilliseconds));
        expiry.Start();
    }

    private void Clear()
    {
        if (authority != null)
            authority.AuthorizationChanged -= SessionChanged;

        vm.PropertyChanged -= Updated;
        expiry.Stop();
        expiry.Tick -= CheckExpiry;
        DataContext = null;
        vm.Dispose();
    }

    private void SessionChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (IsLoaded && !vm.Current)
            Hide();
    });

    private void Updated(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(vm.Review) or nameof(vm.DecisionBlocked))
            ScheduleExpiry();

        if (args.PropertyName == nameof(vm.Section))
            SyncSection();

        if (args.PropertyName is not (nameof(vm.Home) or nameof(vm.Review) or nameof(vm.Choosing)))
            return;

        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded)
                return;

            Scroll.ChangeView(null, 0, null, true);
            if (vm.Choosing && vm.CanInteract)
                SearchField.Focus(FocusState.Programmatic);
        });
    }

    private async void OpenReview(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: DeskReview review })
            await vm.OpenAsync(review.Item.Id);
    }

    private void SelectResult(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: DeskEntry entry })
            vm.Pick(entry);
    }

    private async void RemoveBriefing(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: BriefingRow row })
            await vm.RemoveBriefingAsync(row);
    }

    private async void RemoveFollowUp(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: FollowUpRow row })
            await vm.StopFollowingAsync(row);
    }

    private void RemoveSelection(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: DeskEntry entry })
            vm.Editor?.RemoveCommand.Execute(entry);
    }

    private async void SearchKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter)
            return;

        args.Handled = true;
        await vm.SearchAsync();
    }
}
