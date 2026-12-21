using Gaia.Sdk.Core;
using Gaia.Sdk.Integrations.Desk;
using GaiaDesktop.Shared.ViewModels.Desk;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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

        try
        {
            await dialog.ShowAsync();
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

    private async void OpenedDesk(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (authority != null)
            authority.AuthorizationChanged += SessionChanged;

        vm.PropertyChanged += Updated;
        await vm.RefreshAsync();

        if (reviewId != null && vm.Current && vm.Ready)
            await vm.OpenAsync(reviewId);
    }

    private void ClosingDesk(ContentDialog sender, ContentDialogClosingEventArgs args) => Clear();

    private void Clear()
    {
        if (authority != null)
            authority.AuthorizationChanged -= SessionChanged;

        vm.PropertyChanged -= Updated;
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
