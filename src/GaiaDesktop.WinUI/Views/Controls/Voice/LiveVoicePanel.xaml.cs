using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using GaiaDesktop.Shared.ViewModels.Voice;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls.Voice;

public sealed partial class LiveVoicePanel : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(LiveCallViewModel), typeof(LiveVoicePanel),
        new PropertyMetadata(null, (sender, args) =>
        {
            var panel = (LiveVoicePanel)sender;

            if (panel.IsLoaded)
            {
                panel.DetachCamera(args.OldValue as LiveCallViewModel);
                panel.AttachCamera(args.NewValue as LiveCallViewModel);
            }
        }));

    public LiveCallViewModel? ViewModel
    {
        get => (LiveCallViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    public static readonly DependencyProperty EndCallCommandProperty = DependencyProperty.Register(
        nameof(EndCallCommand), typeof(ICommand), typeof(LiveVoicePanel), new PropertyMetadata(null));

    public ICommand? EndCallCommand
    {
        get => (ICommand?)GetValue(EndCallCommandProperty);
        set => SetValue(EndCallCommandProperty, value);
    }

    public static readonly DependencyProperty ShowInputProperty = DependencyProperty.Register(nameof(ShowInput), typeof(bool), typeof(LiveVoicePanel), new PropertyMetadata(true));

    public bool ShowInput
    {
        get => (bool)GetValue(ShowInputProperty);
        set => SetValue(ShowInputProperty, value);
    }

    public static readonly DependencyProperty ShowDetailsProperty = DependencyProperty.Register(nameof(ShowDetails), typeof(bool), typeof(LiveVoicePanel), new PropertyMetadata(true));

    public bool ShowDetails
    {
        get => (bool)GetValue(ShowDetailsProperty);
        set => SetValue(ShowDetailsProperty, value);
    }

    private bool activityOpen;

    public LiveVoicePanel()
    {
        InitializeComponent();
        Loaded += PanelLoaded;
        Unloaded += PanelUnloaded;
        // The scroll viewer is shared by saved audio and the next call's captions.
        // Reset only when switching modes, never on a caption or recording refresh.
        CallEditor.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
            CallDetails.ChangeView(null, 0, null, disableAnimation: true));
    }

    private void PanelLoaded(object sender, RoutedEventArgs args)
    {
        AttachCamera(ViewModel);

        if (App.MainWindow != null)
            App.MainWindow.Activated += WindowActivated;
    }

    private void PanelUnloaded(object sender, RoutedEventArgs args)
    {
        if (App.MainWindow != null)
            App.MainWindow.Activated -= WindowActivated;

        DetachCamera(ViewModel);
    }

    private void WindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
            ViewModel?.StopCamera();
    }

    private void Draft_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs args)
    {
        if (args.Key != global::Windows.System.VirtualKey.Enter || ViewModel?.Input.SendCommand.CanExecute(null) != true)
            return;

        args.Handled = true;
        ViewModel.Input.SendCommand.Execute(null);
    }

    private void PreviewTextChanged(object sender, SizeChangedEventArgs args)
    {
        if (args.NewSize.Height > args.PreviousSize.Height)
            PreviewScroller.ChangeView(null, PreviewScroller.ScrollableHeight, null, disableAnimation: true);
    }

    private void CaptionsChanged(object sender, SizeChangedEventArgs args)
    {
        // Follow new speech unless the user scrolled back to read or is composing a message.
        var growth = args.NewSize.Height - args.PreviousSize.Height;

        if (growth > 0 && Draft.FocusState == FocusState.Unfocused && ViewModel?.Ready == true
            && CallDetails.ScrollableHeight - CallDetails.VerticalOffset <= growth + 16)
            CallDetails.ChangeView(null, CallDetails.ScrollableHeight, null, disableAnimation: true);
    }

    private void AttachCamera(LiveCallViewModel? model)
    {
        if (model != null)
            model.PropertyChanged += CameraUpdated;
    }

    private void DetachCamera(LiveCallViewModel? model)
    {
        if (model != null)
        {
            model.PropertyChanged -= CameraUpdated;
            model.StopCamera();
        }
    }

    private void CameraUpdated(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LiveCallViewModel.ShowCameraPicker) && ViewModel?.ShowCameraPicker == true)
            DispatcherQueue.TryEnqueue(() =>
            {
                if (IsLoaded && ViewModel?.ShowCameraPicker == true)
                    CameraPicker.Focus(FocusState.Programmatic);
            });
    }

    private async void StartCamera_Click(object sender, RoutedEventArgs args)
    {
        if (activityOpen || !IsLoaded || XamlRoot == null || EndCallCommand == null ||
            ViewModel is not { ShowCameraPicker: true } owner || !owner.StartCameraCommand.CanExecute(null))
            return;

        var dialog = new Dialogs.LiveCameraDialog(owner, EndCallCommand, XamlRoot)
        {
            RequestedTheme = ActualTheme
        };

        activityOpen = true;
        try
        {
            await dialog.ShowAsync();
        }
        finally
        {
            activityOpen = false;
            if (IsLoaded && ReferenceEquals(ViewModel, owner))
                CameraButton.Focus(FocusState.Programmatic);
        }

        if (dialog.ReviewActivity && IsLoaded && ReferenceEquals(ViewModel, owner) && owner.HasActivity)
            await ShowActivityAsync();
    }

    private async void Recordings_Click(object sender, RoutedEventArgs args)
    {
        if (activityOpen || ViewModel == null || XamlRoot == null)
            return;

        activityOpen = true;

        try
        {
            await new Dialogs.VoiceRecordingsDialog(ViewModel)
            {
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme
            }.ShowAsync();
        }
        finally
        {
            activityOpen = false;
            RecordingsButton.Focus(FocusState.Programmatic);
        }
    }

    private async void Activity_Click(object sender, RoutedEventArgs args) => await ShowActivityAsync();

    private async void OpenDesk(object? sender, DeskReviewRequestedEventArgs args)
    {
        if (!activityOpen && ViewModel is { } owner)
            await ShowDeskReviewAsync(owner, args.Review);
    }

    private async Task ShowActivityAsync()
    {
        if (activityOpen || ViewModel == null || XamlRoot == null)
            return;

        activityOpen = true;

        try
        {
            var owner = ViewModel;
            string? selectedRunId = null;
            while (IsLoaded && ReferenceEquals(ViewModel, owner))
            {
                var dialog = new Dialogs.VoiceActivityDialog(owner, selectedRunId)
                { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
                await dialog.ShowAsync();

                if (!IsLoaded || !ReferenceEquals(ViewModel, owner))
                    break;

                selectedRunId = dialog.DeskReview is { } review
                    ? await ShowDeskReviewAsync(owner, review)
                    : await ShowSubagentsAsync(owner, dialog.SubagentTask);

                if (selectedRunId == null)
                    break;
            }
        }
        finally
        {
            activityOpen = false;
            if (IsLoaded)
                ActivityButton.Focus(FocusState.Programmatic);
        }
    }

    private async Task<string?> ShowDeskReviewAsync(LiveCallViewModel owner, VoiceDeskReview review)
    {
        if (!review.IsCurrent(owner.Tasks))
            return null;

        await Dialogs.DeskDialog.ShowDeskAsync(this, review.ReviewId);
        return owner.Tasks.Contains(review.Task) ? review.Task.RunId : null;
    }

    private async Task<string?> ShowSubagentsAsync(LiveCallViewModel owner, VoiceTaskViewModel? task)
    {
        if (task?.Subagents is not { HasWorkers: true } activity || !owner.Tasks.Contains(task))
            return null;

        if (!await activity.LoadConversationOverviewAsync(System.Threading.CancellationToken.None)
            || !IsLoaded || !owner.Tasks.Contains(task) || !ReferenceEquals(ViewModel, owner))
            return null;

        if (activity.Team is { } parent)
        {
            if (!await InspectTeamAsync(owner, task, activity, parent))
                return null;
        }
        else
        {
            if (activity.ConversationWorkers.Count == 0)
                return null;

            var focus = activity.Workers.Select(worker => worker.Id).ToHashSet();
            await ShowWorkersAsync(owner, task, activity, focus, null);
        }

        return owner.Tasks.Contains(task) ? task.RunId : null;
    }

    private async Task<bool> InspectTeamAsync(LiveCallViewModel owner, VoiceTaskViewModel task,
        VoiceSubagentActivityViewModel activity, GaiaDesktop.Shared.ViewModels.Subagents.TeamParent parent)
    {
        using var team = new Dialogs.AgentTeamDialog(new[] { parent }, parent.Id, activity.ConversationWorkers,
            activity.LoadConversationOverviewAsync)
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme
        };

        while (IsCurrent(owner, task))
        {
            await ShowWhileCurrentAsync(owner, task, team);
            if (!IsCurrent(owner, task) || team.WorkerId == null)
                return false;

            if (!await ShowWorkersAsync(owner, task, activity, [team.WorkerId], team.ChildRunId))
                break;
        }

        return true;
    }

    private bool IsCurrent(LiveCallViewModel owner, VoiceTaskViewModel task) =>
        IsLoaded && owner.Tasks.Contains(task) && ReferenceEquals(ViewModel, owner);

    private async Task<ContentDialogResult> ShowWhileCurrentAsync(
        LiveCallViewModel owner, VoiceTaskViewModel task, ContentDialog dialog)
    {
        void CloseIfRemoved(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs change)
        {
            if (!IsCurrent(owner, task))
                dialog.Hide();
        }

        owner.Tasks.CollectionChanged += CloseIfRemoved;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            owner.Tasks.CollectionChanged -= CloseIfRemoved;
        }
    }

    private async Task<bool> ShowWorkersAsync(LiveCallViewModel owner, VoiceTaskViewModel task,
        VoiceSubagentActivityViewModel activity, System.Collections.Generic.HashSet<string> focus, string? assignmentId)
    {
        if (activity.ConversationWorkers.Count == 0)
            return false;

        var children = new Dialogs.SubagentDetailsDialog(activity.ConversationWorkers, artifactData: owner.TaskData,
            inspectionParentRunId: activity.ParentRunId, focusedWorkerIds: focus,
            refreshOverview: activity.LoadConversationOverviewAsync, teamInspection: activity.Team != null, initialAssignment: assignmentId)
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme
        };

        try
        {
            return await ShowWhileCurrentAsync(owner, task, children) == ContentDialogResult.Primary;
        }
        finally
        {
            children.EndInspection();
        }
    }
}
