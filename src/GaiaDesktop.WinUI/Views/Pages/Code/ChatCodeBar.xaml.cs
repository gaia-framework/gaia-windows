using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Code;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ChatCodeBar : UserControl, IDisposable
{
    private readonly DispatcherTimer timer = new();
    private readonly IGaiaAuthorizationNotifications? auth =
        App.Current.ServiceHost.Services.GetRequiredService<IGaiaTokenProvider>() as IGaiaAuthorizationNotifications;
    private CancellationTokenSource? lifetime;
    private ChatCodeViewModel? model;
    private ConversationViewModel? conversation;
    private IReadOnlyList<ChatMessageViewModel> messages = [];
    private bool settings;
    private bool compact;
    private bool stackChoices;
    private bool responding;
    private bool rendering;
    private ChatCodeDraft? review;
    private string? selected;
    private DateTimeOffset discovery;

    public ChatCodeBar()
    {
        InitializeComponent();
        timer.Tick += Poll;
    }

    internal void Show(ChatCodeViewModel? state, ConversationViewModel? chat, IReadOnlyList<ChatMessageViewModel> history,
        bool isTyping = false)
    {
        var origin = ChatCodeViewModel.PersonalId(chat);
        if (state == null || chat == null || !ChatCodeViewModel.Eligible(chat))
        {
            Close();
            return;
        }

        if (model != state || conversation != chat || model.Origin != null && model.Origin != origin)
        {
            Close();
            model = state;
            conversation = chat;
            lifetime = new();
            model.PropertyChanged += Changed;
            conversation.PropertyChanged += ScopeChanged;
            if (auth != null) auth.AuthorizationChanged += AccountChanged;
        }

        if (isTyping && !responding && (settings || TaskText.Text.Length == 0))
        {
            Panel.Visibility = Visibility.Collapsed;
            settings = false;
        }
        responding = isTyping;
        messages = history;
        _ = LoadAsync(discover: model.Access == null);
    }

    private void AccountChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (model?.Current != true) Close();
    });

    private void ScopeChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (model?.Current != true) Close();
    }

    private void UnloadedBar(object sender, RoutedEventArgs args) => Close();

    public void Dispose() => Close();

    internal void Close()
    {
        timer.Stop();
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        if (auth != null) auth.AuthorizationChanged -= AccountChanged;
        if (conversation != null) conversation.PropertyChanged -= ScopeChanged;
        if (model != null)
        {
            model.PropertyChanged -= Changed;
            model.Close();
        }

        model = null;
        conversation = null;
        messages = [];
        selected = null;
        review = null;
        responding = false;
        settings = false;
        discovery = default;
        Card.Visibility = Panel.Visibility = Visibility.Collapsed;
        TaskText.Text = Heading.Text = Summary.Text = Feedback.Text = "";
        ToolTipService.SetToolTip(Expand, null);
        AutomationProperties.SetName(Expand, "");
        AutomationProperties.SetHelpText(Expand, "");
        AutomationProperties.SetName(OpenTask, "");
        Repository.ItemsSource = ModelPicker.ItemsSource = TaskHistory.ItemsSource = null;
    }

    private async Task LoadAsync(bool discover)
    {
        if (model == null || conversation == null || lifetime == null) return;
        if (discover) discovery = DateTimeOffset.UtcNow.AddMinutes(1);
        await model.RefreshAsync(conversation, messages, discover, lifetime.Token);
    }

    private async void Poll(object? sender, object args) => await LoadAsync(DateTimeOffset.UtcNow >= discovery);

    private async void RefreshClick(object sender, RoutedEventArgs args) => await LoadAsync(discover: true);

    private void TogglePanel(object sender, RoutedEventArgs args) => Toggle(settingsOnly: false);

    private void OptionsClick(object sender, RoutedEventArgs args) => Toggle(settingsOnly: true);

    private void Toggle(bool settingsOnly)
    {
        var open = Panel.Visibility != Visibility.Visible || settings != settingsOnly;
        settings = settingsOnly;
        Panel.Visibility = Visible(open);
        Render();
        Panel.ChangeView(null, 0, null, true);
        if (open && !settings && Review.Visibility == Visibility.Visible) TaskText.Focus(FocusState.Programmatic);
    }

    private void Changed(object? sender, PropertyChangedEventArgs args) => Render();

    private CodeSession? TaskRow => model?.Sessions.FirstOrDefault(item => item.Id == selected) ?? model?.Latest;

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private void HeaderSizeChanged(object sender, SizeChangedEventArgs args)
    {
        var narrow = args.NewSize.Width < 440;
        if (compact == narrow) return;
        compact = narrow;
        if (model is { Current: true } state) RenderHeader(state, TaskRow);
    }

    private string HeaderText(ChatCodeViewModel state, CodeSession? task, bool expanded) =>
        (expanded, settings) switch
        {
            (true, true) => "Code settings",
            _ when state.Access == null => "Code unavailable",
            _ when state.Draft != null => "Review coding task",
            (true, _) when state.CanPrepare => "New coding task",
            _ when task != null && compact => CodeSessionChoice.Status(task),
            _ when task != null => $"Code  ·  {CodeSessionChoice.Status(task)}",
            _ when !state.Access.CanCreate => "Review coding tasks",
            _ when state.Origin == null => "Code tools",
            _ when state.CanPrepare => "Delegate a coding task",
            _ => "Set up Code"
        };

    private void RenderHeader(ChatCodeViewModel state, CodeSession? task)
    {
        var expanded = Panel.Visibility == Visibility.Visible;
        var showingForm = expanded && !settings;
        Heading.Text = HeaderText(state, task, expanded);
        Summary.Text = state.TaskSummary(task);
        Summary.Visibility = Visible(!expanded && Summary.Text.Length > 0);
        ToolStatus.Text = state.ToolStatus;
        ToolStatus.Visibility = Visible(ToolStatus.Text.Length > 0 && (!compact || task == null));
        var label = expanded || Summary.Text.Length == 0 ? Heading.Text : $"{Heading.Text}. {Summary.Text}";
        if (ToolStatus.Text.Length > 0) label += $". {ToolStatus.Text}";
        AutomationProperties.SetName(Expand, label);
        AutomationProperties.SetItemStatus(Expand, showingForm ? "Expanded" : "Collapsed");
        var action = label;
        if (settings && expanded) action = "Show task form";
        else if (!expanded && task != null && state.CanPrepare && state.Draft == null) action = "New coding task";
        ToolTipService.SetToolTip(Expand, action);
        AutomationProperties.SetHelpText(Expand, action);
        Chevron.Glyph = showingForm ? "\uE70E" : "\uE70D";
        RenderHeaderActions(state, task, expanded);
    }

    private void RenderHeaderActions(ChatCodeViewModel state, CodeSession? task, bool expanded)
    {
        OpenTask.Visibility = Visible(task != null && state.Access?.CanReview == true && !(compact && expanded));
        OpenTask.Content = task?.State switch
        {
            "review" => "Review",
            _ when compact => "View",
            _ => "View task"
        };
        AutomationProperties.SetName(OpenTask, task == null ? "" : $"Open {task.Title} in Code. {CodeSessionChoice.Status(task)}");
        OpenTask.IsEnabled = !state.Starting;
        Refresh.Visibility = Visible(expanded);
        Options.Visibility = Visible(state.CanPrepare);
        AutomationProperties.SetItemStatus(Options, expanded && settings ? "Expanded" : "Collapsed");
    }

    private void Render()
    {
        if (model is not { Current: true } state)
        {
            Card.Visibility = Visibility.Collapsed;
            timer.Stop();
            return;
        }

        rendering = true;
        try
        {
            var task = TaskRow;
            Card.Visibility = Visibility.Visible;
            Activity.Visibility = Visible(state.Starting || task?.InProgress == true);
            if (!state.CanPrepare) settings = false;
            RenderHeader(state, task);
            RenderReview(state);
            SettingsPanel.Visibility = Visible(settings || !state.CanPrepare);
            Suggestions.Visibility = Visible(state.Access is { CanCreate: true, ChatDelegation: true });
            SuggestionHint.Visibility = Suggestions.Visibility;
            TaskControls.Visibility = Visible(state.Access is { CanCreate: true, ChatTasks: true });
            PolicyHint.Visibility = TaskControls.Visibility;
            PolicyHint.Text = $"Assistant can find approved repositories and read results. {state.PolicyHint} Publishing requires separate permission.";
            AutomationProperties.SetHelpText(TaskControls, PolicyHint.Text);
            ToolsHint.Visibility = Visible(Suggestions.Visibility == Visibility.Visible || TaskControls.Visibility == Visibility.Visible);
            Suggestions.IsChecked = state.Suggestions;
            TaskControls.IsChecked = state.Controls;
            TaskHistory.Visibility = Visible(state.Sessions.Length > 1);
            if (!TaskHistory.IsDropDownOpen)
            {
                if (TaskHistory.ItemsSource != state.Sessions) TaskHistory.ItemsSource = state.Sessions;
                TaskHistory.SelectedItem = task;
            }
            Manage.Visibility = Visible(SettingsPanel.Visibility == Visibility.Visible && state.Origin != null && state.Access != null);
            Manage.IsEnabled = Refresh.IsEnabled = OpenCode.IsEnabled = !state.Starting;
            OpenCode.Visibility = Visible(state.Origin != null && state.Access?.CanReview == true);
            Actions.Visibility = OpenCode.Visibility;
            UpdatePolling(state);
        }
        finally
        {
            rendering = false;
        }
    }

    private void UpdatePolling(ChatCodeViewModel state)
    {
        if (state.Access == null)
        {
            timer.Stop();
            return;
        }

        var seconds = state.Origin switch
        {
            null => 60,
            _ when responding && state.Controls => 2,
            _ when state.Sessions.Any(row => row.InProgress) => 3,
            _ => 8
        };
        timer.Interval = TimeSpan.FromSeconds(seconds);
        timer.Start();
    }

    private void RenderReview(ChatCodeViewModel state)
    {
        if (review != state.Draft)
        {
            review = state.Draft;
            TaskText.Text = review?.Prompt ?? "";
            Repository.SelectedItem = null;
        }

        Review.Visibility = Visible(!settings && state.CanPrepare);
        StartTask.Visibility = Review.Visibility;
        TaskText.IsEnabled = Repository.IsEnabled = ModelPicker.IsEnabled = !state.Starting;
        Feedback.Text = state.Notice ?? "";
        Feedback.Visibility = Visible(state.Notice != null);
        Hint.Text = state.Guidance;
        Hint.Visibility = Visible(!settings);
        var targets = state.Access?.Targets ?? [];
        if (Repository.ItemsSource is not CodeTarget[] old || !old.SequenceEqual(targets))
        {
            var previous = Repository.SelectedItem as CodeTarget;
            Repository.ItemsSource = targets;
            Repository.SelectedItem = targets.FirstOrDefault(item => item.Id == previous?.Id && item.Caption == previous.Caption);
        }

        var models = state.Access?.GetModelChoices() ?? [];
        if (ModelPicker.ItemsSource is not string[] prior || !prior.SequenceEqual(models))
        {
            var previous = ModelPicker.SelectedItem as string;
            ModelPicker.ItemsSource = models;
            ModelPicker.SelectedItem = models.FirstOrDefault(item => item == previous) ??
                models.FirstOrDefault(item => item == state.Access?.Model) ?? models.FirstOrDefault();
        }
        ModelPicker.Visibility = Visible(models.Length > 0);
        ArrangePickers();
        UpdateStart();
    }

    private void ArrangeChoices(object sender, SizeChangedEventArgs args)
    {
        stackChoices = args.NewSize.Width < 480;
        ArrangePickers();
    }

    private void ArrangePickers()
    {
        var separateRows = stackChoices && ModelPicker.Visibility == Visibility.Visible;
        Grid.SetColumnSpan(Repository, stackChoices || ModelPicker.Visibility != Visibility.Visible ? 2 : 1);
        Grid.SetColumn(ModelPicker, separateRows ? 0 : 1);
        Grid.SetColumnSpan(ModelPicker, separateRows ? 2 : 1);
        Grid.SetRow(ModelPicker, separateRows ? 1 : 0);
        Choices.RowSpacing = separateRows ? 6 : 0;
    }

    private void ToolsClick(object sender, RoutedEventArgs args)
    {
        if (model is not { Current: true } state) return;
        state.Suggestions = Suggestions.IsChecked.GetValueOrDefault();
        state.Controls = TaskControls.IsChecked.GetValueOrDefault();
        RenderHeader(state, TaskRow);
    }

    private void HistorySelected(object sender, SelectionChangedEventArgs args)
    {
        if (rendering || TaskHistory.SelectedItem is not CodeSession task) return;
        selected = task.Id;
        Panel.Visibility = Visibility.Collapsed;
        settings = false;
        Render();
        OpenTask.Focus(FocusState.Programmatic);
    }

    private void InputChanged(object sender, TextChangedEventArgs args) => UpdateStart();

    private void ChoiceChanged(object sender, SelectionChangedEventArgs args) => UpdateStart();

    private void UpdateStart()
    {
        if (StartTask == null) return;
        StartTask.IsEnabled = model is { CanCreate: true, Starting: false } &&
            Repository.SelectedItem is CodeTarget && !string.IsNullOrWhiteSpace(TaskText.Text);
    }

    private async void StartClick(object sender, RoutedEventArgs args)
    {
        if (model == null || Repository.SelectedItem is not CodeTarget target || lifetime is not { } visit) return;
        if (!await model.StartAsync(target, TaskText.Text, ModelPicker.SelectedItem as string, review, visit.Token) || lifetime != visit)
            return;

        selected = null;
        TaskText.Text = "";
        Repository.SelectedItem = null;
        Panel.Visibility = Visibility.Collapsed;
        Render();
        Expand.Focus(FocusState.Programmatic);
        await LoadAsync(discover: false);
    }

    private void OpenTaskClick(object sender, RoutedEventArgs args)
    {
        if (TaskRow is { } task) Navigate(task.Id);
    }

    private void OpenCodeClick(object sender, RoutedEventArgs args) => Navigate(null);

    private void ManageClick(object sender, RoutedEventArgs args) => Navigate(null, manage: true);

    private void Navigate(string? task, bool manage = false)
    {
        if (model is { Current: true, Starting: false } && conversation != null)
            CodeVisit.Open(conversation.ToDto(), task, manage);
    }
}
