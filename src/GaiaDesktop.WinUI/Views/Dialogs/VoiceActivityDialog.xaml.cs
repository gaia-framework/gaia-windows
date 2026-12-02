using GaiaDesktop.Shared.ViewModels.Voice;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Dialogs;
/// <summary>Presentation only: the call owner continues observing tasks while this dialog is closed.</summary>
public sealed partial class VoiceActivityDialog : ContentDialog
{
    private readonly LiveCallViewModel owner;
    private VoiceTaskViewModel? selected;
    private bool wide;
    private readonly string? preferredRunId;
    public VoiceTaskViewModel? SubagentTask { get; private set; }

    public VoiceActivityDialog(LiveCallViewModel owner, string? preferredRunId = null)
    {
        this.owner = owner;
        this.preferredRunId = preferredRunId;
        InitializeComponent();
        TaskList.ItemsSource = owner.Tasks;
        Opened += OnOpened;
        Closed += OnClosed;
    }

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        owner.Tasks.CollectionChanged += TasksChanged;

        if (XamlRoot != null)
            XamlRoot.Changed += RootChanged;

        var active = System.Linq.Enumerable.Where(owner.Tasks, task => task.Active);
        var choices = System.Linq.Enumerable.ToArray(active);
        TaskList.SelectedItem = System.Linq.Enumerable.FirstOrDefault(owner.Tasks, task => task.RunId == preferredRunId)
            ?? (choices.Length == 1 ? choices[0] : owner.Tasks.Count == 1 ? owner.Tasks[0] : null);
        Resize();
    }

    private void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        owner.Tasks.CollectionChanged -= TasksChanged;

        if (XamlRoot != null)
            XamlRoot.Changed -= RootChanged;

        if (selected != null)
            selected.PropertyChanged -= SelectedChanged;
    }

    private void RootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Resize();

    private void TasksChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (selected != null && !owner.Tasks.Contains(selected))
            TaskList.SelectedItem = null;

        UpdateActions();
        Resize();
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (selected != null)
            selected.PropertyChanged -= SelectedChanged;

        selected = TaskList.SelectedItem as VoiceTaskViewModel;

        if (selected != null)
            selected.PropertyChanged += SelectedChanged;

        TaskDetail.Content = selected;
        DetailScroller.ChangeView(null, 0, null);
        UpdateActions();
        Resize();
    }

    private void SelectedChanged(object? sender, PropertyChangedEventArgs args) => UpdateActions();

    private void UpdateActions()
    {
        var multiple = owner.Tasks.Count > 1;
        PrimaryButtonText = selected?.PendingApproval == true ? multiple ? "Approve selected" : "Approve" : "";
        SecondaryButtonText = selected?.PendingApproval == true ? multiple ? "Reject selected" : "Reject" : "";
        DecisionTarget.Text = selected == null ? "" : $"Decision applies to: {selected.ActivityTitle}";
        DecisionTarget.Visibility = multiple && selected?.PendingApproval == true ? Visibility.Visible : Visibility.Collapsed;
        IsPrimaryButtonEnabled = selected?.ApproveCommand.CanExecute(null) == true;
        IsSecondaryButtonEnabled = selected?.RejectCommand.CanExecute(null) == true;
        CancelTaskButton.Command = selected?.CancelCommand;
        CancelTaskButton.Visibility = selected?.Active == true ? Visibility.Visible : Visibility.Collapsed;
        SubagentButton.Visibility = selected?.Subagents is { } children && (children.HasWorkers || children.Error.Length > 0) ? Visibility.Visible : Visibility.Collapsed;
        SubagentButton.Content = selected?.Subagents?.Label ?? "Subagents";
    }

    private void Resize()
    {
        if (XamlRoot == null)
            return;

        ActivityLayout.Width = Math.Max(180, Math.Min(904, XamlRoot.Size.Width - 96));
        ActivityLayout.MaxHeight = Math.Max(120, Math.Min(640, XamlRoot.Size.Height - 220));
        wide = ActivityLayout.Width >= 680;

        var showList = (wide && owner.Tasks.Count > 1) || selected == null;
        TaskList.Visibility = showList ? Visibility.Visible : Visibility.Collapsed;
        TaskDivider.Visibility = wide && showList && selected != null ? Visibility.Visible : Visibility.Collapsed;
        DetailScroller.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
        ListColumn.Width = !showList ? new GridLength(0) : selected == null ? new GridLength(1, GridUnitType.Star) : new GridLength(240);
        DetailColumn.Width = selected == null ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        BackButton.Visibility = !wide && selected != null && owner.Tasks.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Back_Click(object sender, RoutedEventArgs args)
    {
        TaskList.SelectedItem = null;
        TaskList.Focus(FocusState.Programmatic);
    }

    private async void Subagents_Click(object sender, RoutedEventArgs args)
    {
        var task = selected;
        if (task?.Subagents == null) return;
        SubagentButton.IsEnabled = false;
        try
        {
            await task.Subagents.RefreshAsync(System.Threading.CancellationToken.None);
            if (!owner.Tasks.Contains(task)) return;
            if (!task.Subagents.HasWorkers)
            { ChildStatus.Text = task.Subagents.Error.Length > 0 ? task.Subagents.Error : "This task has no subagents yet."; return; }
            SubagentTask = task;
            Hide();
        }
        finally { SubagentButton.IsEnabled = true; }
    }

    private async void Approve_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args) => await DecideAsync(args, true);

    private async void Reject_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args) => await DecideAsync(args, false);

    private async Task DecideAsync(ContentDialogButtonClickEventArgs args, bool approve)
    {
        args.Cancel = true;

        var task = selected;

        if (task == null)
            return;

        var command = approve ? task.ApproveCommand : task.RejectCommand;

        if (command.CanExecute(null))
            await command.ExecuteAsync(null);

        UpdateActions();
    }
}
