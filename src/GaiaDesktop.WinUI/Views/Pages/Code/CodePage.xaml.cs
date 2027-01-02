using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.ViewModels.Code;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class CodePage : Page, IDisposable
{
    private readonly CodePageViewModel model = App.Current.ServiceHost.Services.GetRequiredService<CodePageViewModel>();
    private readonly IGaiaAuthorizationNotifications? auth = App.Current.ServiceHost.Services
        .GetRequiredService<IGaiaTokenProvider>() as IGaiaAuthorizationNotifications;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private CancellationTokenSource? lifetime;
    private long? generation;
    private readonly CodeModelChoice modelChoice = new();
    private bool updatingEffort;
    private bool polling;
    private bool rendering;

    public CodePage() => InitializeComponent();

    private async void PageLoaded(object sender, RoutedEventArgs args)
    {
        if (lifetime != null) return;
        lifetime = new();
        generation = auth?.AuthorizationGeneration;
        if (auth != null) auth.AuthorizationChanged += AccountChanged;
        model.PropertyChanged += Render;
        timer.Tick += Poll;
        var visit = lifetime;
        ReturnToChat.Visibility = source is { Current: true } ? Visibility.Visible : Visibility.Collapsed;
        if (!await model.RefreshAsync(visit.Token) || visit != lifetime || source is not { Current: true }) return;
        if (source.TaskId is { } id && model.Sessions.Any(row => row.Id == id && row.Origin == source.Conversation.Id))
            await OpenFromListAsync(id);

        if (visit == lifetime && source is { Current: true, Manage: true })
        {
            source.Manage = false;
            OpenGithub();
        }
    }

    private void AccountChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (generation != auth?.AuthorizationGeneration)
            Detach();
    });

    private void PageUnloaded(object sender, RoutedEventArgs args) => Detach();

    public void Dispose() => Detach();

    private void Detach()
    {
        challenge?.Hide();
        challenge = null;
        timer.Stop();
        timer.Tick -= Poll;
        if (auth != null) auth.AuthorizationChanged -= AccountChanged;
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        showTasks = false;
        Search.Text = string.Empty;
        model.Close();
        model.PropertyChanged -= Render;
        ClearDraft();
    }

    private bool HasDraft => !string.IsNullOrWhiteSpace(this.Prompt.Text) || !string.IsNullOrWhiteSpace(this.TaskBranch.Text);

    private void ClearDraft()
    {
        Prompt.Text = string.Empty;
        TaskBranch.Text = string.Empty;
        if (model.Access?.CustomBranches != true) TaskBranch.Visibility = Visibility.Collapsed;
    }

    private async void Poll(object? sender, object args)
    {
        if (polling || model.Busy || lifetime == null || !model.ShouldPoll) return;
        polling = true;
        try { await model.PollAsync(lifetime.Token); }
        finally { polling = false; }
    }

    private async void RefreshClick(object sender, RoutedEventArgs args)
    {
        if (lifetime != null && await model.RefreshAsync(lifetime.Token) && lifetime != null && model.LocalReview)
            await model.VerifyWorkspaceAsync(lifetime.Token);
    }

    private async void NewClick(object sender, RoutedEventArgs args)
    {
        var visit = lifetime;
        if (visit == null || model.Busy) return;
        if (model.Detail != null && HasDraft &&
            !await ShowDecisionAsync("Discard your draft?", Description("Starting a new task clears the current draft."), "Discard")) return;
        if (visit != lifetime || model.Busy || !model.CanWrite) return;

        if (model.Detail != null)
        {
            model.NewSession();
            ClearDraft();
        }

        ShowTask();

        Prompt.Focus(FocusState.Programmatic);
    }

    private async void SessionSelected(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is CodeSessionChoice item && !model.Busy)
            await OpenFromListAsync(item.Session.Id);
    }

    private async Task OpenFromListAsync(string id)
    {
        var visit = lifetime;
        if (visit == null) return;
        if (id == model.Detail?.Id)
        {
            ShowTask();
            return;
        }

        if (HasDraft &&
            !await ShowDecisionAsync("Discard your draft?", Description("Switching tasks clears the current draft."), "Discard"))
        {
            Render(null, new PropertyChangedEventArgs(null));
            return;
        }
        if (visit == lifetime && await model.OpenAsync(id, visit.Token) && visit == lifetime)
        {
            ClearDraft();
            ShowTask();
            if (lifetime != null && model.LocalReview) await model.VerifyWorkspaceAsync(lifetime.Token);
        }
    }

    private async void SendClick(object sender, RoutedEventArgs args)
    {
        var selection = model.Access?.CanChooseModel(model.Detail) == true ? ModelPicker.SelectedItem as string : null;
        if (lifetime is not { } visit || !Send.IsEnabled) return;
        if (await model.SendAsync(SelectedRepository?.Id,
            Prompt.Text, selection, model.Reasoning.Selection, TaskBranch.Text, visit.Token) && visit == lifetime)
        {
            ClearDraft();
            if (model.Detail?.InProgress == true) TaskBody.ChangeView(null, 0, null, true);
        }
    }

    private async void StopClick(object sender, RoutedEventArgs args)
    {
        if (lifetime != null) await model.StopAsync(lifetime.Token);
    }

    private void TargetSelected(object sender, SelectionChangedEventArgs args)
    {
        UpdateTargetDetails();
        UpdateSend();
    }

    private void ComposerSizeChanged(object sender, SizeChangedEventArgs args)
    {
        bool stacked = args.NewSize.Width < 510;
        Grid.SetRow(Send, stacked ? 1 : 0);
        Grid.SetColumn(Send, stacked ? 0 : 1);
        Send.Margin = stacked ? new Thickness(0, 8, 0, 0) : new Thickness(10, 0, 0, 0);
        MessageOptions.HorizontalAlignment = stacked ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        ArrangeEffortPicker();
    }

    private void ModelSelected(object sender, SelectionChangedEventArgs args)
    {
        if (rendering) return;

        UpdateReasoning();
        UpdateTargetDetails();
    }

    private void UpdateReasoning()
    {
        model.RefreshReasoning(ModelPicker.SelectedItem as string);
        updatingEffort = true;
        ArrangeEffortPicker();
        EffortPicker.IsEnabled = !model.Busy;
        EffortPicker.Visibility = model.Reasoning.Selection != null ? Visibility.Visible : Visibility.Collapsed;
        if (EffortPicker.ItemsSource != model.Reasoning.Options)
            EffortPicker.ItemsSource = model.Reasoning.Options;

        EffortPicker.SelectedItem = model.Reasoning.Selection;
        updatingEffort = false;
    }

    private void EffortSelected(object sender, SelectionChangedEventArgs args)
    {
        if (!updatingEffort && EffortPicker.SelectedItem is CodeEffortOption selection)
            model.Reasoning.Select(selection);
    }

    private void UpdateTargetDetails()
    {
        if (TargetDetail == null || ModelPicker == null) return;
        var selected = model.Access?.Model ?? model.Access?.GetModelChoices().FirstOrDefault() ?? "Server default";
        var fixedModel = ModelPicker.Visibility == Visibility.Visible ? "" : $"Model · {selected}";
        var repositoryHint = SelectedRepository != null ? fixedModel : "Choose a repository for this task.";
        TargetDetail.Text = Target.Visibility == Visibility.Visible ? repositoryHint : ChatHint();
        TargetDetail.Visibility = TargetDetail.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PromptChanged(object sender, TextChangedEventArgs args) => UpdateSend();

    private void FocusFollowUp(object sender, RoutedEventArgs args)
    {
        if (!model.CanCompose || model.Busy || model.Detail == null) return;
        Prompt.Focus(FocusState.Programmatic);
        Composer.StartBringIntoView();
    }

    private void UpdateSend()
    {
        if (Send == null) return;
        var target = SelectedRepository;
        var error = target != null ? model.BranchError(target, TaskBranch.Text) : null;
        BranchWarning.Text = error ?? "";
        BranchWarning.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        Send.IsEnabled = model.CanSend && error == null && !string.IsNullOrWhiteSpace(Prompt.Text) &&
            (Target.Visibility != Visibility.Visible || target != null);
    }

    private string? displaySession;

    private void DisplayHistory(string? sessionId, CodeTurn[] turns)
    {
        if (displaySession != sessionId)
        {
            TaskBody.ChangeView(null, 0, null, true);
            DiffScroll.ChangeView(0, 0, null, true);
            HistoryPanel.IsExpanded = false;
            History.ItemsSource = null;
            LastReasoning.Content = null;
            displaySession = sessionId;
        }

        HistoryPanel.Visibility = turns.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (turns.Length < 2)
            History.ItemsSource = null;
        else if (History.ItemsSource is not CodeTurnSummary[] previous || previous.Length != turns.Length - 1 ||
            !previous.Zip(turns).All(pair => pair.First.Matches(pair.Second)))
            History.ItemsSource = turns.SkipLast(1).Select(turn => new CodeTurnSummary(turn)).ToArray();

        var latest = turns.LastOrDefault();
        if (latest == null)
            LastReasoning.Content = null;
        else if (LastReasoning.Content is not CodeTurnSummary active || !active.Matches(latest))
        {
            var next = new CodeTurnSummary(latest);
            if (LastReasoning.Content is CodeTurnSummary { Expanded: true } prior &&
                prior.Turn.Activity?.Id == latest.Activity?.Id)
                next.ToggleCommand.Execute(null);

            LastReasoning.Content = next;
        }

        LastReasoning.Visibility = LastReasoning.Content is CodeTurnSummary { HasSummaries: true }
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Render(object? sender, PropertyChangedEventArgs args)
    {
        rendering = true;
        try
        {
            RenderNavigation();
            RenderTask(model.Detail);
            RenderComposer(model.Detail);
            RenderReview(model.Detail);
        }
        finally
        {
            rendering = false;
        }

        if (model.ShouldPoll && lifetime != null)
        {
            timer.Interval = TimeSpan.FromSeconds(model.Detail?.InProgress == true ? 3 : 15);
            timer.Start();
        }
        else
            timer.Stop();
    }

    private void RenderNavigation()
    {
        var detail = model.Detail;
        Refresh.IsEnabled = !model.Busy;
        RoutinesButton.Visibility = model.Access?.CanRunRoutines == true ? Visibility.Visible : Visibility.Collapsed;
        RoutinesButton.IsEnabled = model.CanLoadRoutines;
        HostedChecks.Visibility = model.Access?.CanInspectCi(detail) == true ? Visibility.Visible : Visibility.Collapsed;
        HostedChecks.IsEnabled = !model.Busy;
        UpdateTaskNavigation();
        UpdateStartPanel();
        Notice.Message = model.Notice ?? string.Empty;
        Notice.IsOpen = model.Notice != null;
        LocalWarning.Message = model.WorkspaceNotice ?? "";
        LocalWarning.IsOpen = model.WorkspaceNotice != null;
        UpdateTasks();
    }

    private void RenderTask(CodeSession? detail)
    {
        Details.Visibility = detail == null ? Visibility.Collapsed : Visibility.Visible;
        TitleText.Text = detail?.Title ?? string.Empty;
        ToolTipService.SetToolTip(TitleText, TitleText.Text);
        OpenCode.IsEnabled = !model.Busy && CodeSessionLinks.ValidId(detail?.Id);
        Location.Text = detail == null ? "" : SessionLocation(detail);
        Status.Text = CodeSessionChoice.Status(detail);
        if (detail?.Approval != null || detail?.Question != null)
            Status.Text += " · Open in GAIA Code to respond";
        var turns = (detail?.History ?? []).OfType<CodeTurn>().ToArray();
        DisplayHistory(detail?.Id, turns);
        LastQuestion.Text = turns.LastOrDefault()?.Prompt ?? detail?.Title ?? "";
        LastSummary.Text = turns.LastOrDefault()?.Summary ?? "";
        LastSummary.Visibility = LastSummary.Text.Length > 0 && LastSummary.Text != detail?.Message ? Visibility.Visible : Visibility.Collapsed;
        Queued.Text = detail?.QueuedPrompt != null
            ? $"Queued · {CodeEffortOption.Describe(detail.QueuedModel ?? detail.Model, detail.QueuedReasoningEffort)}\n{detail.QueuedPrompt}"
            : "";
        Queued.Visibility = Queued.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Message.Text = detail?.Message ?? string.Empty;
        Message.Visibility = Message.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Stop.Visibility = model.CanWrite && detail?.CanStop == true ? Visibility.Visible : Visibility.Collapsed;
        Stop.IsEnabled = model.CanStop;
        Running.Visibility = detail?.InProgress == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderComposer(CodeSession? detail)
    {
        bool creating = detail == null;
        Composer.Visibility = model.CanCompose ? Visibility.Visible : Visibility.Collapsed;
        FollowUp.Visibility = !creating && model.CanCompose ? Visibility.Visible : Visibility.Collapsed;
        FollowUp.IsEnabled = !model.Busy;
        Prompt.MinHeight = creating ? 96 : 58;
        Prompt.IsEnabled = Target.IsEnabled = ModelPicker.IsEnabled = TaskBranch.IsEnabled = !model.Busy;
        var chosen = modelChoice.Resolve(model.Access, detail, ModelPicker.SelectedItem as string);
        var models = model.Access?.GetModelChoices() ?? [];
        ModelPicker.Visibility = model.Access?.CanChooseModel(detail) == true ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(ModelPicker, creating ? "Model" : "Model for the next turn");
        if (ModelPicker.ItemsSource is not string[] prior || !prior.SequenceEqual(models)) ModelPicker.ItemsSource = models;
        ModelPicker.SelectedItem = chosen;
        UpdateReasoning();
        Prompt.Header = creating ? "Task" : "Follow-up";
        Send.Content = detail switch
        {
            null => "Start task",
            { CanQueue: true } => "Queue follow-up",
            _ => "Send follow-up"
        };
        RenderRepository(detail);
        UpdateTargetDetails();
        UpdateSend();
    }

    private void RenderReview(CodeSession? detail)
    {
        var review = detail?.Review;
        Review.Visibility = review == null ? Visibility.Collapsed : Visibility.Visible;
        ChangeHeading.Text = CodePageViewModel.ReviewHeading(review);
        Revision.Text = review?.Revision is { Length: > 0 } revision ? revision[..Math.Min(12, revision.Length)] : "";
        ToolTipService.SetToolTip(Revision, review?.Revision ?? "");
        RenderActions(detail);
        RenderRecovery(detail);
        PublicationStatus.Text = detail switch
        {
            { MergedSha: { } merge } => $"Merged on GitHub · {merge}\n{detail.PullRequest}",
            { PullRequest: { } ready, PullRequestReady: true } => $"Ready for review · {ready}",
            { PullRequest: { } draft, PullRequestReady: false } => $"Draft pull request · {draft}",
            { PullRequest: { } pullRequest } => pullRequest,
            { Pushed: { } pushed } => "Pushed commit · " + pushed,
            { CommitSha: { } sha } => "Committed · " + sha,
            _ => ""
        };
        if (detail is { PullRequest: not null, FollowUpGithubHead: { } head })
            PublicationStatus.Text += $"\nPushed commit · {head}";

        PublicationStatus.Visibility = PublicationStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Changes.Text = string.Join(Environment.NewLine, (review?.Files ?? []).OfType<CodeChange>()
            .Select(change => $"{change.Status} · {change.Path}"));
        Discussion.ItemsSource = detail?.Comments;
        Checks.ItemsSource = review?.Checks;
        Diff.Text = CodeDiff.Format(review, "");
        DiffPanel.Visibility = Diff.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Changes.Visibility = Changes.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderActions(CodeSession? detail)
    {
        Devices.Visibility = Pair.Visibility = model.Access?.CanPair == true ? Visibility.Visible : Visibility.Collapsed;
        Devices.IsEnabled = Pair.IsEnabled = model.CanPair;
        InspectRetained.Visibility = model.Access?.Allows(detail, "snapshot") == true ? Visibility.Visible : Visibility.Collapsed;
        Recover.Visibility = model.Access?.Allows(detail, "recover") == true ? Visibility.Visible : Visibility.Collapsed;
        InspectRetained.IsEnabled = model.Allows("snapshot");
        Recover.IsEnabled = model.Allows("recover");
        SetAction(Rerun, "rerun");
        SetAction(Comment, "comment");
        SetAction(Commit, "commit");
        SetAction(Push, "push");
        SetAction(Draft, "draft");
        SetAction(MarkReady, "ready");
        SetAction(MergeRequest, "merge");
        ReviewActions.Visibility = ReviewActions.PrimaryCommands.OfType<AppBarButton>().Any(button => button.Visibility == Visibility.Visible)
            ? Visibility.Visible : Visibility.Collapsed;
    }
}
