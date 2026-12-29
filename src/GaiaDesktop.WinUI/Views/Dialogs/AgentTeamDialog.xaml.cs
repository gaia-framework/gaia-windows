using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using Gaia.Sdk.Contracts.Dto.Subagents;
using Gaia.Sdk.Subagents;
using GaiaDesktop.Shared.Services.Assistants;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.Services.Subagents;
using GaiaDesktop.Shared.ViewModels.Subagents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class AgentTeamDialog : ContentDialog, IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? polling;
    private readonly AgentTeamBoardViewModel model;
    private readonly string? initialParent;
    private readonly Func<CancellationToken, System.Threading.Tasks.Task<bool>>? refreshWorkers;
    private bool disposed;
    private string? displayedTask;

    public string? WorkerId { get; private set; }

    public string? ChildRunId { get; private set; }

    public string? ParentRunId => model.Parent?.Id;

    public string? InspectionId { get; private set; }

    public AgentTeamDialog(IReadOnlyList<TeamParent> parents, string? parentRunId,
        ObservableCollection<SubagentWorkerViewModel> workers,
        Func<CancellationToken, System.Threading.Tasks.Task<bool>>? refreshWorkers = null, bool canInspectRuns = false)
    {
        InitializeComponent();
        initialParent = parentRunId;
        this.refreshWorkers = refreshWorkers;
        var services = App.Current.ServiceHost.Services;
        model = new(services.GetRequiredService<IAgentTeamsClient>(), services.GetRequiredService<ISubagentsService>(),
            parents, workers, services.GetService<IAssistantService>(), canInspectRuns, services.GetService<IMediaService>());
        DataContext = model;
        Opened += OnOpened;
        Closed += (_, _) => polling?.Cancel();
    }

    private async void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        WorkerId = ChildRunId = InspectionId = null;
        using var session = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        polling = session;
        var token = session.Token;
        try
        {
            if (model.Parent == null) await model.InitializeAsync(initialParent);
            else await model.RefreshAsync();
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
            while (!disposed && await timer.WaitForNextTickAsync(token))
            {
                if (!model.ShouldPoll) continue;
                if (model.Active && refreshWorkers != null) await refreshWorkers(token);
                token.ThrowIfCancellationRequested();
                await model.PollAsync(token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The dialog closed while the initial request was in flight.
        }
        finally
        {
            if (ReferenceEquals(polling, session)) polling = null;
        }
    }

    private void OpenAttempt_Click(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: TeamAttempt attempt }) ShowAttempt(attempt);
    }

    private void OpenApproval_Click(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: AgentTeamBoardViewModel.TeamApproval approval }) ShowAttempt(approval.Target);
    }

    private void ShowAttempt(TeamAttempt attempt)
    {
        if (!model.CanInspect(attempt.SubagentId)) return;
        WorkerId = attempt.SubagentId;
        ChildRunId = attempt.ChildRunId;
        Hide();
    }

    private void Surface_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var wide = args.NewSize.Width >= 650;
        TaskList.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        NarrowTask.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
    }

    private void InspectionLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement control) control.Visibility = model.CanInspectRuns ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InspectRun_Click(object sender, RoutedEventArgs args)
    {
        if (!model.CanInspectRuns || ParentRunId == null) return;
        InspectionId = sender is FrameworkElement { DataContext: TeamAttempt attempt } ? attempt.ChildRunId : ParentRunId;
        Hide();
    }

    private void OpenArtifact_Click(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: TeamWorkspaceItem { Attempt: { } attempt } }) ShowAttempt(attempt);
    }

    private void OpenNode_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: TeamGraphNode node }) return;
        Tabs.SelectedItem = PlanTab;
        model.SelectedTask = node.Task;
        TaskList.ScrollIntoView(node.Task);
        Details.ChangeView(null, 0, null);
    }

    private void OpenDependency_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: TeamDependency link }) return;
        model.SelectedTask = link.Task;
        TaskList.ScrollIntoView(link.Task);
        Details.ChangeView(null, 0, null);
    }

    private void TaskSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (args.AddedItems.Count == 0 || args.AddedItems[0] is not TeamTask task || displayedTask == task.Key) return;
        displayedTask = task.Key;
        Details.ChangeView(null, 0, null, true);
    }

    private void OpenMessages_Click(object sender, RoutedEventArgs args)
    {
        model.FocusMessages = true;
        Tabs.SelectedItem = Messages;
        if (MessageList.Items.Count > 0) MessageList.ScrollIntoView(MessageList.Items[0]);
    }

    private void OpenReviews_Click(object sender, RoutedEventArgs args)
    {
        Tabs.SelectedItem = Reviews;
        ReviewScroll.ChangeView(null, 0, null, true);
    }

    private void RemoveFinding_Click(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: TeamFindingEditor item }) model.AdditionalFindings.Remove(item);
    }

    private void OpenWorker_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: SubagentWorkerViewModel worker }) return;
        WorkerId = worker.Id;
        Hide();
    }

    private void NewTask_Click(object sender, RoutedEventArgs args)
    {
        model.ClearEditorCommand.Execute(null);
        ShowEditor();
    }

    private void EditTask_Click(object sender, RoutedEventArgs args)
    {
        model.EditTaskCommand.Execute(null);
        ShowEditor();
    }

    private void FollowUp_Click(object sender, RoutedEventArgs args)
    {
        model.FollowUpCommand.Execute(null);
        ShowEditor();
    }

    private void ShowEditor()
    {
        Editor.IsExpanded = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (disposed) return;
            Editor.UpdateLayout();
            var field = model.Adding ? (Control)TaskKey : RolePicker;
            field.Focus(FocusState.Programmatic);
            var top = Editor.TransformToVisual(Details).TransformPoint(new(0, 0)).Y;
            Details.ChangeView(null, Details.VerticalOffset + top, null, true);
        });
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
        model.Dispose();
    }
}
