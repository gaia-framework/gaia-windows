using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using GaiaDesktop.Shared.ViewModels.Subagents;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using GaiaDesktop.Shared.Services.Voice;
using System;
using System.Threading;
using GaiaDesktop.WinUI.Helpers;
using GaiaDesktop.WinUI.Common.Selectors;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class SubagentDetailsDialog : ContentDialog, INotifyPropertyChanged, IDisposable
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public ObservableCollection<SubagentWorkerViewModel> Workers { get; private set; }
    public SubagentWorkerViewModel ViewModel { get; private set; }
    private readonly IVoiceSessionDataService? artifactData;
    private readonly CancellationTokenSource lifetime = new();
    private bool disposed;
    private XamlRoot? viewportRoot;
    private readonly DataTemplate instructionTemplate;
    private readonly ChatMessageTemplateSelector activitySelector;
    private readonly HashSet<string> focusedWorkerIds;
    private bool overviewFocusApplied;
    private bool pendingInstructionFocus;
    private bool openingAssignment;
    private readonly bool teamInspection;
    private readonly string? initialAssignment;
    private readonly Func<CancellationToken, System.Threading.Tasks.Task<bool>>? refreshOverview;
    public string OverviewSummary => $"{Workers.Count} subagent{(Workers.Count == 1 ? "" : "s")} shown from recent tasks";

    public SubagentDetailsDialog(ObservableCollection<SubagentWorkerViewModel> workers, DataTemplateSelector? timelineSelector = null,
        IVoiceSessionDataService? artifactData = null, bool conversationOverview = true, string? inspectionParentRunId = null, HashSet<string>? focusedWorkerIds = null,
        Func<CancellationToken, System.Threading.Tasks.Task<bool>>? refreshOverview = null, bool teamInspection = false,
        string? initialAssignment = null)
    {
        this.artifactData = artifactData;
        this.teamInspection = teamInspection;
        this.initialAssignment = initialAssignment;
        this.refreshOverview = refreshOverview;
        Workers = workers;
        this.focusedWorkerIds = focusedWorkerIds ?? [];
        foreach (var worker in workers) worker.SetInspectionParent(this.focusedWorkerIds.Contains(worker.Id) ? inspectionParentRunId : null);
        ViewModel = workers.FirstOrDefault(worker => this.focusedWorkerIds.Contains(worker.Id)) ?? workers[0];
        InitializeComponent();
        if (teamInspection) PrimaryButtonText = "Back to team";
        OverviewTab.Visibility = Visibility.Visible;
        DetailsTabs.SelectedItem = OverviewTab;
        UpdateSectionVisibility();
        var templates = timelineSelector as ChatMessageTemplateSelector ?? (ChatMessageTemplateSelector)Resources["StandaloneTimeline"];
        instructionTemplate = templates.UserMessageTemplate;
        activitySelector = new ChatMessageTemplateSelector
        {
            UserMessageTemplate = templates.UserMessageTemplate,
            BotMessageTemplate = templates.BotMessageTemplate,
            ErrorMessageTemplate = templates.ErrorMessageTemplate,
            ToolApprovalMessageTemplate = templates.ToolApprovalMessageTemplate,
            SubagentActivityTemplate = templates.SubagentActivityTemplate,
            VoiceTaskResultTemplate = templates.VoiceTaskResultTemplate,
        };
        ViewModel.ActivityMessages.CollectionChanged += ActivityMessages_Changed;
        WorkerPicker.SelectedItem = ViewModel;
        Loaded += (_, _) => ViewModel.IsExpanded = true;
        Opened += OnOpened;
        Workers.CollectionChanged += WorkersChanged;
        Closed += (_, _) => Dispose();
    }

    private void WorkerPicker_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (WorkerPicker.SelectedItem is not SubagentWorkerViewModel selected || ReferenceEquals(selected, ViewModel)) return;
        ViewModel.IsExpanded = false;
        ViewModel.ActivityMessages.CollectionChanged -= ActivityMessages_Changed;
        ViewModel = selected;
        ViewModel.ActivityMessages.CollectionChanged += ActivityMessages_Changed;
        PropertyChanged?.Invoke(this, new(nameof(ViewModel)));
        ViewModel.IsExpanded = true;
    }

    private void OverviewWorker_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: SubagentWorkerViewModel worker }) return;
        WorkerPicker.SelectedItem = worker;
        ViewModel.SelectAssignment(null);
        pendingInstructionFocus = true;
        DetailsTabs.SelectedItem = ActivityTab;
        FocusRequestedInstruction();
    }

    private void OverviewWorker_Loaded(object sender, RoutedEventArgs args)
    {
        if (overviewFocusApplied || sender is not Button { DataContext: SubagentWorkerViewModel worker } button
            || !focusedWorkerIds.Contains(worker.Id)) return;
        overviewFocusApplied = true;
        button.StartBringIntoView();
        button.Focus(FocusState.Programmatic);
    }

    private void DetailsTabs_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (ViewModel != null && ReferenceEquals(DetailsTabs.SelectedItem, ActivityTab) && !openingAssignment) ViewModel.SelectAssignment(null);
        UpdateSectionVisibility();
    }

    private void UpdateSectionVisibility()
    {
        if (WorkerHeader == null || WorkerFooter == null) return;
        var visibility = ReferenceEquals(DetailsTabs.SelectedItem, OverviewTab) ? Visibility.Collapsed : Visibility.Visible;
        WorkerHeader.Visibility = visibility;
        WorkerFooter.Visibility = !teamInspection && ReferenceEquals(DetailsTabs.SelectedItem, ActivityTab) && ViewModel.IsAllActivity
            ? Visibility.Visible : Visibility.Collapsed;
        BackToAllActivity.Visibility = ViewModel.IsAllActivity ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ActivityContent_Loaded(object sender, RoutedEventArgs args)
    {
        if (sender is ContentControl content) content.ContentTemplateSelector = activitySelector;
    }

    private void Assignment_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: SubagentRunHistoryItem assignment }) return;
        ShowAssignment(assignment.Id);
    }

    private void ShowAssignment(string id)
    {
        ViewModel.SelectAssignment(id);
        pendingInstructionFocus = true;
        openingAssignment = true;
        try { DetailsTabs.SelectedItem = ActivityTab; }
        finally { openingAssignment = false; }
        UpdateSectionVisibility();
        FocusRequestedInstruction();
    }

    private void BackToAllActivity_Click(object sender, RoutedEventArgs args)
    {
        pendingInstructionFocus = false;
        var instructionId = ViewModel.Runs.FirstOrDefault(run => run.Id == ViewModel.SelectedAssignmentId)?.InstructionMessageId;
        var selected = ViewModel.ActivityMessages.FirstOrDefault(entry => entry.Message.Id == instructionId);
        ViewModel.SelectAssignment(null);
        UpdateSectionVisibility();
        var restored = ViewModel.ActivityMessages.FirstOrDefault(entry => entry.Message.Id == selected?.Message.Id);
        if (restored != null) ActivityItems.ScrollIntoView(restored);
    }

    private void FocusRequestedInstruction()
    {
        if (!pendingInstructionFocus) return;
        var assignment = ViewModel.Runs.FirstOrDefault(run => ViewModel.SelectedAssignmentId != null ? run.Id == ViewModel.SelectedAssignmentId : run.IsFocused);
        var target = ViewModel.ActivityMessages.FirstOrDefault(entry => entry.Message.Role == "user" && entry.Message.Id == assignment?.InstructionMessageId);
        if (target == null) return;
        pendingInstructionFocus = false;
        DispatcherQueue.TryEnqueue(() => { if (!disposed) ActivityItems.ScrollIntoView(target); });
    }

    private void ActivityMessages_Changed(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
        => FocusRequestedInstruction();

    private void AssignmentStatus_Loaded(object sender, RoutedEventArgs args)
    {
        if (sender is not Border border) return;
        PaintAssignmentStatus(border);
        border.ActualThemeChanged -= AssignmentStatus_ThemeChanged;
        border.ActualThemeChanged += AssignmentStatus_ThemeChanged;
    }

    private void AssignmentStatus_ThemeChanged(FrameworkElement sender, object args)
    {
        if (sender is Border border) PaintAssignmentStatus(border);
    }

    private static void PaintAssignmentStatus(Border border)
    {
        if (border.DataContext is not SubagentRunHistoryItem assignment || border.Child is not TextBlock label) return;
        var dark = border.ActualTheme == ElementTheme.Dark;
        var pair = (assignment.Tone, dark) switch {
            ("success", false) => (0xFFE4F4EAu, 0xFF17643Au), ("success", true) => (0xFF203C2Du, 0xFF9ADBB2u),
            ("danger", false) => (0xFFFDE8E8u, 0xFFA22525u), ("danger", true) => (0xFF47292Cu, 0xFFFFB6BCu),
            ("warning", false) => (0xFFFFF1CCu, 0xFF795400u), ("warning", true) => (0xFF44381Du, 0xFFF6D58Au),
            ("info", false) => (0xFFE6EFFFu, 0xFF2458A6u), ("info", true) => (0xFF24364Eu, 0xFFAECFFFu),
            (_, false) => (0xFFEEF0F2u, 0xFF4B5563u), _ => (0xFF35383Eu, 0xFFD8DCE3u),
        };
        static Windows.UI.Color Color(uint value) => Windows.UI.Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
        border.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Color(pair.Item1));
        label.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Color(pair.Item2));
    }

    public void EndInspection() => ViewModel.IsExpanded = false;

    private void InstructionContent_Loaded(object sender, RoutedEventArgs args)
    {
        if (sender is ContentControl content) content.ContentTemplate = instructionTemplate;
    }

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        _ = RefreshOverviewAsync();
        viewportRoot = XamlRoot;
        if (viewportRoot != null) viewportRoot.Changed += ViewportChanged;
        UpdateViewportLayout();
        if (initialAssignment != null && focusedWorkerIds.Contains(ViewModel.Id))
        {
            ShowAssignment(initialAssignment);
            return;
        }
        if (teamInspection && focusedWorkerIds.Contains(ViewModel.Id))
        {
            DetailsTabs.SelectedItem = ActivityTab;
            return;
        }
        if (focusedWorkerIds.Contains(ViewModel.Id))
        {
            OverviewWorkers.ScrollIntoView(ViewModel);
            if (OverviewWorkers.ContainerFromItem(ViewModel) is ListViewItem { ContentTemplateRoot: Button button })
                button.Focus(FocusState.Programmatic);
        }
    }

    private async System.Threading.Tasks.Task RefreshOverviewAsync()
    {
        if (refreshOverview == null) return;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
            while (await timer.WaitForNextTickAsync(lifetime.Token))
                await refreshOverview(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // Closing the details dialog cancels the overview request.
        }
    }

    private void ViewportChanged(XamlRoot sender, XamlRootChangedEventArgs args) => UpdateViewportLayout();

    private void UpdateViewportLayout()
    {
        if (viewportRoot == null || disposed) return;
        var bounds = DialogViewport.Constrain(viewportRoot.Size.Width, viewportRoot.Size.Height, 800, 560);
        var compact = bounds.Height < 500;
        var inlineActions = bounds.Width >= 700;
        LatestSummary.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        WorkerStatusCaption.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        WorkerElapsed.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        WorkerModel.MaxWidth = Math.Max(90, Math.Min(300, bounds.Width - (inlineActions && ViewModel.CanAcceptInstructions ? 480 : 200)));
        LatestPreview.MaxLines = compact ? 1 : 2;
        Grid.SetRow(WorkerActions, inlineActions ? 0 : 1);
        Grid.SetColumn(WorkerActions, inlineActions ? 1 : 0);
        WorkerActions.Margin = inlineActions ? new Thickness(0) : new Thickness(0, 8, 0, 0);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Workers.CollectionChanged -= WorkersChanged;
        if (viewportRoot != null) viewportRoot.Changed -= ViewportChanged;
        viewportRoot = null;
        lifetime.Cancel();
        lifetime.Dispose();
        ViewModel.ActivityMessages.CollectionChanged -= ActivityMessages_Changed;
        EndInspection();
        foreach (var worker in Workers) worker.SetInspectionParent(null);
    }

    private void WorkersChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
    {
        PropertyChanged?.Invoke(this, new(nameof(OverviewSummary)));
        if (Workers.Count == 0) Hide();
        else if (!Workers.Contains(ViewModel)) WorkerPicker.SelectedItem = Workers[0];
    }

    private async void Download_Click(object sender, RoutedEventArgs args)
    {
        if (artifactData == null || sender is not Button { Tag: string mediaId } button || string.IsNullOrWhiteSpace(mediaId)) return;
        button.IsEnabled = false;
        try { await artifactData.DownloadArtifactAsync(mediaId, lifetime.Token); ArtifactNotice.Text = ""; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // Closing the details dialog stops the download.
        }
        catch (Exception exception) { if (!lifetime.IsCancellationRequested) ArtifactNotice.Text = exception.Message; }
        finally { button.IsEnabled = true; }
        ArtifactNotice.Visibility = string.IsNullOrEmpty(ArtifactNotice.Text) ? Visibility.Collapsed : Visibility.Visible;
    }
}
