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

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        requestedId = e.Parameter as string;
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
        var editor = new WatcherEditor(item, watchAgain);
        if (await ShowAsync(editor, token) != ContentDialogResult.Primary) return;

        await model.SaveAsync(watchAgain ? null : item, editor.Body, token);
        await model.RefreshAsync(token);
    }

    private static TextBlock Line(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap };

    private async Task DetailsAsync(Watcher item, CancellationToken token)
    {
        var checks = await model.HistoryAsync(item.Id, token);
        token.ThrowIfCancellationRequested();
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(Line(item.Instruction));
        body.Children.Add(Line($"{item.Source} · {item.StatusLabel}"));
        if (item.NextCheckAt is { } next) body.Children.Add(Line($"Next check {next.ToLocalTime():g}"));
        if (!string.IsNullOrWhiteSpace(item.LastError)) body.Children.Add(Line(item.LastError));
        string? action = null;
        var details = new ContentDialog { Title = item.Title, CloseButtonText = "Close" };

        void AddAction(string label)
        {
            var button = new Button { Content = label };
            button.Click += (_, _) =>
            {
                action = label;
                details.Hide();
            };
            body.Children.Add(button);
        }

        var deviceRule = item.Observe["kind"]?.ToString() == "device_rule";
        if (item.Status == "completed" && !deviceRule) AddAction("Watch again");
        AddAction(deviceRule ? "Device rules" : "Edit");
        if (item.Status != "completed")
        {
            AddAction(item.Status == "active" ? "Pause" : "Resume");
        }
        AddAction("Delete");
        body.Children.Add(Line("Check history"));
        if (checks.Count == 0) body.Children.Add(Line("No checks recorded yet."));
        foreach (var check in checks)
        {
            body.Children.Add(Line($"{(check.Decision ?? check.Status).Replace('_', ' ')} · {check.ScheduledAt.ToLocalTime():g}"));
            if (!string.IsNullOrEmpty(check.Summary)) body.Children.Add(Line(check.Summary));
            if (check.GapStartedAt is { } start && check.GapEndedAt is { } end)
                body.Children.Add(Line($"Observation gap from {start.ToLocalTime():g} to {end.ToLocalTime():g}"));
            if (check.DeliveryStatus is { } delivery) body.Children.Add(Line($"Delivery · {delivery}"));
        }
        details.Content = new ScrollViewer { Content = body };
        await ShowAsync(details, token);

        if (action == "Edit") await EditAsync(item, token);
        if (action == "Watch again") await EditAsync(item, token, watchAgain: true);
        if (action == "Device rules") Frame.Navigate(typeof(ConnectedDevicesPage));
        if (action is "Pause" or "Resume")
        {
            await model.ToggleAsync(item, token);
            await model.RefreshAsync(token);
        }
        if (action == "Delete")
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
}
