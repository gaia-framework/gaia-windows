using Gaia.Sdk.Watchers;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Views.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.ComponentModel;
using System.Linq;
using Microsoft.UI.Xaml.Navigation;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class WatchersPage : Page, IDisposable
{
    private readonly WatchersPageViewModel model;
    private CancellationTokenSource? lifetime;
    private ContentDialog? dialog;
    private string? requestedId;
    private WorkflowWatcherSource? requestedSource;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        requestedId = e.Parameter as string;
        requestedSource = e.Parameter as WorkflowWatcherSource;
    }

    public WatchersPage()
    {
        model = App.Current.ServiceHost.Services.GetRequiredService<WatchersPageViewModel>();
        InitializeComponent();
        DataContext = model;
    }

    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (lifetime is not null) return;
        lifetime = new CancellationTokenSource();
        model.PropertyChanged += ModelChanged;
        var token = lifetime.Token;
        await model.ExecuteAsync(model.RefreshAsync, token);
        if (requestedSource is { } source)
        {
            requestedSource = null;
            await model.ExecuteAsync(active => OpenSourceAsync(source, active), token);
        }
        if (requestedId is { } id && model.Items.FirstOrDefault(item => item.Id == id) is { } watcher)
            await model.ExecuteAsync(active => DetailsAsync(watcher, active), token);
        requestedId = null;
    }

    private void OnUnloaded(object sender, RoutedEventArgs args) => Dispose();

    public void Dispose()
    {
        model.PropertyChanged -= ModelChanged;
        lifetime?.Cancel();
        dialog?.Hide();
        lifetime?.Dispose();
        lifetime = null;
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        NewWatcherButton.IsEnabled = RefreshButton.IsEnabled = !model.Busy;
        WatcherList.IsEnabled = !model.Busy;
        Empty.Text = string.IsNullOrWhiteSpace(model.Search) ? "No watchers yet" : "No matching watchers";
        Empty.Visibility = !model.Busy && model.Items.Count == 0 && model.Feedback.Length == 0
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RefreshClick(object sender, RoutedEventArgs args)
    {
        if (lifetime is not null) await model.ExecuteAsync(model.RefreshAsync, lifetime.Token);
    }

    private async void NewClick(object sender, RoutedEventArgs args)
    {
        if (lifetime is not null) await model.ExecuteAsync(token => EditAsync(null, token), lifetime.Token);
    }

    private async void ItemClick(object sender, ItemClickEventArgs args)
    {
        if (lifetime is not null && args.ClickedItem is Watcher item)
            await model.ExecuteAsync(token => DetailsAsync(item, token), lifetime.Token);
    }

    private async Task<ContentDialogResult> ShowAsync(ContentDialog next, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        next.XamlRoot = XamlRoot;
        next.Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];
        dialog = next;
        try
        {
            var result = await next.ShowAsync();
            token.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            dialog = null;
        }
    }

    private async Task EditAsync(Watcher? item, CancellationToken token, bool watchAgain = false)
    {
        var editor = new WatcherEditor(item, watchAgain, body => model.SaveAsync(watchAgain ? null : item, body, token));
        if (await ShowAsync(editor, token) != ContentDialogResult.Primary) return;

        await model.RefreshAsync(token);
    }

    private async Task OpenSourceAsync(WorkflowWatcherSource source, CancellationToken token)
    {
        var evidence = await model.ReadSourceAsync(source, token);
        var details = new WatcherDetailsDialog(evidence.Watcher, evidence.Checks);
        details.ShowWorkflowSource(source.CheckId, evidence.Notice);
        await ShowAsync(details, token);
    }

    private async Task DetailsAsync(Watcher item, CancellationToken token)
    {
        var checks = await model.HistoryAsync(item.Id, token);
        token.ThrowIfCancellationRequested();
        var details = new WatcherDetailsDialog(item, checks);
        await ShowAsync(details, token);

        switch (details.Action)
        {
            case WatcherDetailsDialog.WatcherAction.Edit:
                await EditAsync(item, token);
                break;
            case WatcherDetailsDialog.WatcherAction.WatchAgain:
                await EditAsync(item, token, watchAgain: true);
                break;
            case WatcherDetailsDialog.WatcherAction.DeviceRules:
                Frame.Navigate(typeof(ConnectedDevicesPage));
                break;
            case WatcherDetailsDialog.WatcherAction.Toggle:
                await model.ToggleAsync(item, token);
                await model.RefreshAsync(token);
                break;
            case WatcherDetailsDialog.WatcherAction.Delete:
                await ConfirmDeleteAsync(item, token);
                break;
        }
    }

    private async Task ConfirmDeleteAsync(Watcher item, CancellationToken token)
    {
        var confirmation = new ContentDialog {
            Title = "Delete watcher?", Content = $"Delete {item.Title} and its check history?",
            PrimaryButtonText = "Delete", CloseButtonText = "Keep watcher",
            DefaultButton = ContentDialogButton.Close
        };
        if (await ShowAsync(confirmation, token) != ContentDialogResult.Primary) return;
        await model.DeleteAsync(item, token);
        await model.RefreshAsync(token);
    }
}
