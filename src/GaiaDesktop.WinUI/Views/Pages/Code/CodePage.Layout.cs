using GaiaDesktop.Shared.ViewModels.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
        PairLabel.Visibility = RoutinesLabel.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumnSpan(TaskNav, compact ? 2 : 1);
        Grid.SetColumnSpan(TaskPane, compact ? 2 : 1);
        Grid.SetRow(TaskBody, compact ? 1 : 0);
        Grid.SetRowSpan(TaskBody, compact ? 1 : 2);
        TaskPane.Width = compact ? double.NaN : 270;
        TaskBody.Margin = compact ? new Thickness(0) : new Thickness(24, 0, 0, 0);
        UpdateTaskNavigation();
    }

    private void UpdateTaskNavigation()
    {
        bool listOnly = compact && showTasks;
        TaskPane.Visibility = !compact || listOnly ? Visibility.Visible : Visibility.Collapsed;
        TaskBody.Visibility = listOnly ? Visibility.Collapsed : Visibility.Visible;
        TasksHeading.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        TaskPicker.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        TaskPickerLabel.Text = listOnly ? "Back" : "Tasks";
        New.IsEnabled = !model.Busy;
        New.Visibility = model.Detail != null && model.CanWrite && model.Access?.Targets?.Length > 0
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

    private void UpdateTasks()
    {
        var choices = model.Choices(Search.Text);
        if (SessionList.ItemsSource is not CodeSessionChoice[] previous || !previous.SequenceEqual(choices))
            SessionList.ItemsSource = choices;

        SessionList.SelectedItem = SessionList.Items.OfType<CodeSessionChoice>()
            .FirstOrDefault(item => item.Session.Id == model.Detail?.Id);
        SessionList.IsEnabled = !model.Busy;
        ListMessage.Visibility = choices.Length == 0 && !model.Busy ? Visibility.Visible : Visibility.Collapsed;
        ListMessage.Text = model.Sessions.Length == 0 ? "No tasks yet." : "No matching tasks.";
    }

    private void UpdateStartPanel()
    {
        bool loading = model.Access == null && model.Busy;
        TaskLoading.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        TaskLoading.IsActive = loading;
        StartPanel.Visibility = model.Detail == null && model.Access != null ? Visibility.Visible : Visibility.Collapsed;
        StartHeading.Text = model.CanCompose ? "New task" : "Review tasks";
        StartDescription.Text = model.CanCompose
            ? "Choose an approved repository and describe the change or check."
            : model.Sessions.Length > 0
                ? "Select a task to see its conversation, changes and checks."
                : "No tasks or approved repositories are available for this account.";
    }

    private void ArrangeEffortPicker()
    {
        bool modelVisible = ModelPicker.Visibility == Visibility.Visible;
        bool stacked = modelVisible && OptionsRow.ActualWidth < 320;
        Grid.SetRow(EffortPicker, stacked ? 1 : 0);
        Grid.SetColumn(EffortPicker, modelVisible && !stacked ? 1 : 0);
        EffortPicker.Margin = stacked ? new Thickness(0, 8, 0, 0) : new Thickness(0);
        ModelPicker.Margin = stacked ? new Thickness(0) : new Thickness(0, 0, 10, 0);
    }
}
