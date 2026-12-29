using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Enums;
using Gaia.Sdk.Contracts.Models.Tasks;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Common.Behaviors;
using GaiaDesktop.WinUI.Views.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class TasksPage : Page, IDisposable
{
    private const string DeleteAction = "delete";

    private readonly TasksPageViewModel _viewModel;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(15) };
    private CancellationTokenSource? _lifetime;
    private ContentDialog? _dialog;
    private string? requestedTask;

    public TasksPage()
    {
        _viewModel = App.Current.ServiceHost.Services.GetRequiredService<TasksPageViewModel>();
        InitializeComponent();
        DataContext = _viewModel;
    }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        requestedTask = e.Parameter as string;
    }

    private async void Page_Loaded(object sender, RoutedEventArgs args)
    {
        if (_lifetime is not null) return;
        _lifetime = new CancellationTokenSource();
        _viewModel.PropertyChanged += ViewModel_Changed;
        _viewModel.Items.CollectionChanged += Items_Changed;
        _timer.Tick += Timer_Tick;
        _timer.Start();
        await _viewModel.RefreshAsync(_lifetime.Token);
        if (requestedTask != null && _lifetime != null)
        {
            _viewModel.Filter = "all";
            _viewModel.Selected = _viewModel.Items.FirstOrDefault(item => item.Id == requestedTask);
            if (_viewModel.Selected != null)
                TasksList.ScrollIntoView(_viewModel.Selected);
        }

        UpdateState();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs args)
    {
        Dispose();
    }

    public void Dispose()
    {
        _timer.Stop();
        _timer.Tick -= Timer_Tick;
        _viewModel.PropertyChanged -= ViewModel_Changed;
        _viewModel.Items.CollectionChanged -= Items_Changed;
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        if (_dialog is ScheduledTaskEditor editor) editor.Dismiss();
        else _dialog?.Hide();
        _viewModel.Dispose();
    }

    private async void Timer_Tick(object? sender, object args)
    {
        if (_lifetime is not null && !_viewModel.IsBusy && !_viewModel.IsLoading)
            await _viewModel.RefreshAsync(_lifetime.Token);
    }

    private void ViewModel_Changed(object? sender, PropertyChangedEventArgs args) => UpdateState();
    private void Items_Changed(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) => UpdateState();
    private void Selection_Changed(object sender, SelectionChangedEventArgs args) => UpdateState();
    private void Task_Click(object sender, ItemClickEventArgs args) => _viewModel.Selected = (ScheduledTask)args.ClickedItem;

    private void UpdateState()
    {
        if (NewButton is null) return;
        var task = _viewModel.Selected;
        var idle = !_viewModel.IsBusy;
        NewButton.IsEnabled = idle;
        DetailsButton.IsEnabled = task is not null && idle;
        EditButton.IsEnabled = task?.CanEdit == true && idle;
        PauseButton.IsEnabled = task?.Status == "active" && idle;
        ResumeButton.IsEnabled = task?.Status == "paused" && idle;
        CancelButton.IsEnabled = task?.CanEdit == true && idle;
        DeleteButton.IsEnabled = task is not null && idle;
        ConversationButton.IsEnabled = task?.ConversationId is not null && idle;
        ErrorBar.Message = _viewModel.Error;
        ErrorBar.IsOpen = !string.IsNullOrEmpty(_viewModel.Error);
        LoadingBar.Visibility = _viewModel.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = !_viewModel.IsLoading && _viewModel.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = string.IsNullOrWhiteSpace(_viewModel.Search)
            ? "No tasks here yet. Create a reminder or ask GAIA to schedule something."
            : "No tasks match your search.";
    }

    private async void Refresh_Click(object sender, RoutedEventArgs args)
    {
        if (_lifetime is not null) await _viewModel.RefreshAsync(_lifetime.Token);
    }

    private async void New_Click(object sender, RoutedEventArgs args) => await EditAsync(null);
    private async void Edit_Click(object sender, RoutedEventArgs args) => await EditAsync(_viewModel.Selected);

    private async Task EditAsync(ScheduledTask? task)
    {
        if (_dialog is not null || _lifetime is null) return;
        var token = _lifetime.Token;
        var editor = new ScheduledTaskEditor { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
        _dialog = editor;

        try
        {
            var services = App.Current.ServiceHost.Services;
            var conversations = await services.GetRequiredService<IConversationService>().GetConversationsAsync();
            token.ThrowIfCancellationRequested();

            var models = await services.GetRequiredService<IModelService>().GetModelsAsync();
            token.ThrowIfCancellationRequested();
            editor.Configure(task, conversations, models, draft => _viewModel.SaveAsync(draft, task, token));
            await editor.ShowAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Navigation has already dismissed the dialog.
        }
        catch (Exception error)
        {
            ShowError(error);
        }
        finally
        {
            _dialog = null;
        }
    }

    private async void Pause_Click(object sender, RoutedEventArgs args) => await ActAsync("pause");
    private async void Resume_Click(object sender, RoutedEventArgs args) => await ActAsync("resume");
    private async void Cancel_Click(object sender, RoutedEventArgs args) => await ConfirmAsync("cancel");
    private async void Delete_Click(object sender, RoutedEventArgs args) => await ConfirmAsync(DeleteAction);

    private async Task ActAsync(string action)
    {
        if (_viewModel.Selected is { } task && _lifetime is not null)
            await _viewModel.ActAsync(task, action, _lifetime.Token);
    }

    private async Task ConfirmAsync(string action)
    {
        if (_dialog is not null || _viewModel.Selected is not { } task || _lifetime is null) return;
        var token = _lifetime.Token;
        _dialog = NewDialog(action == DeleteAction ? "Delete task?" : "Cancel task?",
            action == DeleteAction ? "Remove this task and its history. Conversation messages remain. An execution already in progress may continue."
                : "Stop future occurrences. An execution already in progress may continue.");
        _dialog.PrimaryButtonText = action == DeleteAction ? "Delete task" : "Cancel task";
        _dialog.CloseButtonText = "Keep task";

        try
        {
            if (await _dialog.ShowAsync() == ContentDialogResult.Primary && !token.IsCancellationRequested)
                await _viewModel.ActAsync(task, action, token);
        }
        finally
        {
            _dialog = null;
        }
    }

    private async void Details_Click(object sender, RoutedEventArgs args)
    {
        if (_dialog is not null || _viewModel.Selected is not { } task || _lifetime is null) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = request.Token;
        var content = new StackPanel { Spacing = 12 };
        var history = new TextBlock { Text = "Loading execution history…", TextWrapping = TextWrapping.Wrap };
        content.Children.Add(new TextBlock { Text = task.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        content.Children.Add(new TextBlock { Text = $"{ScheduleLabel(task.Schedule)}\nDelivery: {string.Join(", ", task.DeliveryChannels)}", TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(task.LastErrorMessage))
            content.Children.Add(new TextBlock { Text = task.LastErrorMessage, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock
        {
            Text = "Execution history",
            Style = (Style)Application.Current.Resources["SectionHeadingStyle"]
        });
        content.Children.Add(history);
        content.Children.Add(new TextBlock { Text = "An AI execution may be waiting for approval. Open its conversation to respond or manage the run.", TextWrapping = TextWrapping.Wrap });
        _dialog = NewDialog("Task details and history", new ScrollViewer
        {
            Content = content,
            Style = (Style)Application.Current.Resources["FormScrollViewerStyle"]
        });
        _dialog.Closed += (_, _) => request.Cancel();

        try
        {
            var showing = _dialog.ShowAsync();
            try
            {
                var executions = await _viewModel.HistoryAsync(task, token);
                if (!token.IsCancellationRequested)
                    history.Text = executions.Count == 0 ? "No executions yet."
                        : string.Join("\n\n", executions.OrderByDescending(item => item.StartedAt).Select(item =>
                            $"{item.Status.Replace('_', ' ')} · {FormatTime(item.StartedAt, task.Schedule.Timezone)}\n{item.ErrorMessage ?? item.SkipReason}"));
            }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested) history.Text = error.Message;
            }
            await showing;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Closing or leaving the page cancels its history read.
        }
        finally
        {
            _dialog = null;
        }
    }

    private async void Conversation_Click(object sender, RoutedEventArgs args)
    {
        if (_viewModel.Selected?.ConversationId is not { } id || _lifetime is null) return;
        var token = _lifetime.Token;

        try
        {
            var services = App.Current.ServiceHost.Services;
            var conversation = await services.GetRequiredService<IConversationService>().GetConversationByIdAsync(id);
            if (token.IsCancellationRequested) return;

            if (conversation is null)
                throw new InvalidOperationException("The conversation could not be loaded. It may be unavailable or deleted. Try Open conversation again.");

            services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.ChatPage, ConversationDto.FromConversation(conversation));
        }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested) ShowError(error);
        }
    }

    private ContentDialog NewDialog(string title, object content)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = title,
            Content = content,
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
            Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
        };
        DialogViewportBehavior.SetContentWidth(dialog, 520);
        DialogViewportBehavior.SetContentHeight(dialog, 600);

        return dialog;
    }

    private void ShowError(Exception error)
    {
        if (_lifetime is null) return;
        ErrorBar.Message = error.Message;
        ErrorBar.IsOpen = true;
    }

    public static string StatusLabel(string mode, string status) => $"{(mode == "run" ? "AI task" : "Reminder")} · {status}";
    public static string ScheduleLabel(TaskSchedule schedule) => $"{schedule.RecurrenceRule ?? "One time"} · {schedule.Timezone}";
    public static string TimingLabel(string status, DateTimeOffset? next, DateTimeOffset? last, TaskSchedule schedule)
        => status == "active" ? $"Next: {FormatTime(next, schedule.Timezone)}" : $"Last ran: {FormatTime(last, schedule.Timezone)}";

    private static string FormatTime(DateTimeOffset? value, string timezone)
    {
        if (value is null) return "Not yet";
        try
        {
            return TimeZoneInfo.ConvertTime(value.Value, TimeZoneInfo.FindSystemTimeZoneById(timezone))
                .ToString("g", CultureInfo.CurrentCulture);
        }
        catch (TimeZoneNotFoundException)
        {
            return value.Value.ToString("g", CultureInfo.CurrentCulture);
        }
    }
}
