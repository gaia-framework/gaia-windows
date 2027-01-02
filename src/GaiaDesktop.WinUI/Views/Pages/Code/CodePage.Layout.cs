using GaiaDesktop.Shared.ViewModels.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Linq;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class CodePage
{
    private bool compact;
    private bool showTasks;

    private void LayoutChanged(object sender, SizeChangedEventArgs args)
    {
        compact = args.NewSize.Width < 820;
        if (!compact) showTasks = false;

        bool narrow = args.NewSize.Width < 540;
        LayoutRoot.Padding = narrow ? new Thickness(12) : new Thickness(24, 16, 24, 16);
        DevicesLabel.Visibility = PairLabel.Visibility = RoutinesLabel.Visibility = narrow || args.NewSize.Width < 700 ? Visibility.Collapsed : Visibility.Visible;
        bool stacked = args.NewSize.Width < 420;
        Grid.SetRow(PageActions, stacked ? 1 : 0);
        Grid.SetColumn(PageActions, stacked ? 0 : 1);
        Grid.SetColumnSpan(PageActions, stacked ? 2 : 1);
        TaskActions.Orientation = RepositoryActions.Orientation = stacked ? Orientation.Vertical : Orientation.Horizontal;
        ArrangeTaskPane(args.NewSize.Width);
        UpdateTaskNavigation();
    }

    private void ArrangeTaskPane(double width)
    {
        Grid.SetColumnSpan(TaskNav, compact ? 2 : 1);
        Grid.SetColumnSpan(TaskPane, compact ? 2 : 1);
        Grid.SetRow(TaskBody, compact ? 1 : 0);
        Grid.SetRowSpan(TaskBody, compact ? 1 : 2);
        TaskPane.Width = compact ? double.NaN : Math.Clamp(width * 0.30, 284, 344);
        TaskPane.BorderThickness = compact ? new Thickness(0) : new Thickness(0, 0, 1, 0);
        TaskPane.Padding = compact ? new Thickness(0) : new Thickness(0, 0, 14, 0);
        TaskNav.Margin = new Thickness(0, 0, compact ? 0 : 14, 12);
        TaskBody.Margin = compact ? new Thickness(0) : new Thickness(18, 0, 0, 0);
    }

    private void UpdateTaskNavigation()
    {
        bool listOnly = compact && showTasks;
        TaskPane.Visibility = !compact || listOnly ? Visibility.Visible : Visibility.Collapsed;
        TaskBody.Visibility = listOnly ? Visibility.Collapsed : Visibility.Visible;
        TasksHeading.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        TaskPicker.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        TaskPickerIcon.Glyph = listOnly ? "\uE72B" : "\uE8FD";
        TaskPickerLabel.Text = listOnly ? "Back" : "Tasks";
        AutomationProperties.SetName(TaskPicker, listOnly ? "Return to task" : "Show tasks");
        New.IsEnabled = model.CanChangeTask;
        New.Visibility = model.Detail != null && model.CanWrite && model.Access?.CanStartSession == true
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ToggleTasks(object sender, RoutedEventArgs args)
    {
        showTasks = !showTasks;
        UpdateTaskNavigation();
        if (showTasks)
            Search.Focus(FocusState.Programmatic);
    }

    private void ShowTask()
    {
        showTasks = false;
        UpdateTaskNavigation();
        if (compact) TaskPicker.Focus(FocusState.Programmatic);
    }

    private void SearchChanged(object sender, TextChangedEventArgs args) => UpdateTasks();

    private void SearchKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs args)
    {
        if (args.Key != Windows.System.VirtualKey.Escape) return;

        if (Search.Text.Length > 0)
            Search.Text = string.Empty;
        else if (compact && showTasks)
            ShowTask();
        else
            return;

        args.Handled = true;
    }

    private void TaskFilterChanged(object sender, SelectionChangedEventArgs args)
    {
        if (SessionList != null) UpdateTasks();
    }

    private void UpdateTasks()
    {
        var results = CodeTaskResults.Create(model.Choices(Search.Text));
        AllCount.Content = $"All tasks · {results.Current.Length}";
        AttentionCount.Content = $"Needs attention · {results.Attention.Length}";
        ActiveCount.Content = $"In progress · {results.Active.Length}";
        ReviewCount.Content = $"Ready for review · {results.Review.Length}";
        ArchivedCount.Content = $"Archived · {results.Archived.Length}";
        ArchivedCount.Visibility = model.Access?.Archive == true ? Visibility.Visible : Visibility.Collapsed;
        if (TaskFilter.SelectedIndex == 4 && model.Access?.Archive != true) TaskFilter.SelectedIndex = 0;
        var choices = TaskFilter.SelectedIndex switch
        {
            1 => results.Attention,
            2 => results.Active,
            3 => results.Review,
            4 => results.Archived,
            _ => results.Current
        };
        TaskFilter.Visibility = model.Access == null ? Visibility.Collapsed : Visibility.Visible;
        TasksHeading.Text = model.Access == null ? "Tasks" : $"Tasks · {choices.Length}";
        var status = choices.Length == 1 ? "1 task" : $"{choices.Length} tasks";
        AutomationProperties.SetItemStatus(SessionList, model.Access == null ? "" : status);
        if (SessionList.ItemsSource is not CodeSessionChoice[] previous || !previous.SequenceEqual(choices))
            SessionList.ItemsSource = choices;

        SessionList.SelectedItem = SessionList.Items.OfType<CodeSessionChoice>()
            .FirstOrDefault(item => item.Session.Id == model.Detail?.Id);
        SessionList.IsEnabled = model.CanChangeTask;
        ListMessage.Visibility = choices.Length == 0 && !model.Busy ? Visibility.Visible : Visibility.Collapsed;
        ListMessage.Text = model.Access switch
        {
            null => "Refresh to load tasks and their organization.",
            _ when model.Sessions.Length == 0 => "No tasks yet.",
            _ when results.Archived.Length > 0 => "See Archived for matching archived tasks.",
            _ => "No matching tasks."
        };
    }

    private void UpdateStartPanel()
    {
        bool loading = model.Access == null && model.Busy;
        TaskLoading.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        TaskLoading.IsActive = loading;
        StartPanel.Visibility = model.Detail == null && model.Access != null ? Visibility.Visible : Visibility.Collapsed;
        StartHeading.Text = model.CanCompose ? "New task" : "Review tasks";
        Github.IsEnabled = AddRepository.IsEnabled = !model.Busy;
        AddRepository.Visibility = model.Access?.CanManageRepositories == true ? Visibility.Visible : Visibility.Collapsed;
        StartDescription.Text = (model.CanCompose, model.Sessions.Length) switch
        {
            (true, _) when model.Access is { Targets.Length: 0, CanManageRepositories: true } =>
                "Add a repository from your linked GitHub account or start a chat without a checkout.",
            (true, _) when model.Access is { Targets.Length: 0 } =>
                "Ask your administrator to approve a repository or start a chat without a checkout.",
            (true, _) when model.Access?.RepositoryOptional == true =>
                "Start a chat or choose a repository to work on code.",
            (true, _) => "Choose an approved repository and describe the change or check.",
            (_, > 0) => "Select a task to see its conversation, changes and checks.",
            _ => "No tasks or approved repositories are available for this account."
        };
    }

    private void ArrangeEffortPicker()
    {
        bool modelVisible = model.Access?.CanChooseModel(model.Detail) == true;
        bool stacked = modelVisible && OptionsRow.ActualWidth < 280;
        Grid.SetRow(EffortPicker, stacked ? 1 : 0);
        Grid.SetColumn(EffortPicker, modelVisible && !stacked ? 1 : 0);
        EffortPicker.Margin = stacked ? new Thickness(0, 8, 0, 0) : new Thickness(0);
        ModelPicker.Margin = stacked ? new Thickness(0) : new Thickness(0, 0, 10, 0);
    }
}
