using System;
using System.Linq;
using GaiaDesktop.Shared.ViewModels.Voice;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls.Voice;

public sealed partial class LiveVoicePanel : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(nameof(ViewModel), typeof(LiveCallViewModel), typeof(LiveVoicePanel), new PropertyMetadata(null));

    public LiveCallViewModel? ViewModel
    {
        get => (LiveCallViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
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
        // The scroll viewer is shared by saved audio and the next call's editor.
        // Reset only when switching modes, never on a caption or recording refresh.
        CallEditor.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
            CallDetails.ChangeView(null, 0, null, disableAnimation: true));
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

    private async void Activity_Click(object sender, RoutedEventArgs args)
    {
        if (activityOpen || ViewModel == null || XamlRoot == null)
            return;

        activityOpen = true;

        try
        {
            var owner = ViewModel;
            string? selectedRunId = null;
            while (ReferenceEquals(ViewModel, owner))
            {
                var dialog = new Dialogs.VoiceActivityDialog(owner, selectedRunId)
                { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
                await dialog.ShowAsync();
                var task = dialog.SubagentTask;
                if (task?.Subagents is not { HasWorkers: true } activity || !owner.Tasks.Contains(task)) break;
                selectedRunId = task.RunId;
                if (!await activity.LoadConversationOverviewAsync(System.Threading.CancellationToken.None)) break;
                if (!owner.Tasks.Contains(task) || !ReferenceEquals(ViewModel, owner)) break;
                var children = new Dialogs.SubagentDetailsDialog(activity.ConversationWorkers, artifactData: owner.TaskData, inspectionParentRunId: activity.ParentRunId,
                    focusedWorkerIds: activity.Workers.Select(worker => worker.Id).ToHashSet(), refreshOverview: activity.LoadConversationOverviewAsync)
                { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
                void ScopeChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs change)
                { if (!owner.Tasks.Contains(task)) children.Hide(); }
                owner.Tasks.CollectionChanged += ScopeChanged;
                try { await children.ShowAsync(); }
                finally { owner.Tasks.CollectionChanged -= ScopeChanged; children.EndInspection(); }
                if (!owner.Tasks.Contains(task)) break;
            }
        }
        finally
        {
            activityOpen = false;
            ActivityButton.Focus(FocusState.Programmatic);
        }
    }
}
