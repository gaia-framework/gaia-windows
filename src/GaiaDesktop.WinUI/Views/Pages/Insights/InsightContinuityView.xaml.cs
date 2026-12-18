using System;
using GaiaDesktop.Shared.ViewModels.Insights;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class InsightContinuityView : UserControl
{
    private WeakReference<HyperlinkButton>? lastLink;

    public InsightContinuityView() => InitializeComponent();

    internal event Action<InsightGoalCard?>? PlanningRequested;
    internal event Action<InsightGoalCard?>? EditRequested;
    internal event Action<InsightGoalCard>? DelegateRequested;
    internal event Action<InsightGoalCard>? DeleteRequested;
    internal event Action<InsightStepRow>? CheckRequested;
    internal event Action<InsightSignalCard?>? ForgetRequested;
    internal event Action<InsightLearningChoice>? ChangeRequested;
    internal event Action<InsightRelatedItem>? FollowRequested;
    internal event Action<InsightSuggestionCard, bool>? SuggestionRequested;
    internal event Action<InsightSituationConnection, string>? LinkRequested;
    internal event Action? BudgetRequested;
    internal event Action? LearningRequested;
    internal event Action? DeliveryRequested;
    internal event Action? BriefingsRequested;
    internal event Action? WorkHoursRequested;

    private void EditWorkHours(object sender, RoutedEventArgs args) => WorkHoursRequested?.Invoke();

    private void SaveBriefings(object sender, RoutedEventArgs args) => BriefingsRequested?.Invoke();

    private void OpenDelivery(object sender, RoutedEventArgs args) => DeliveryRequested?.Invoke();

    private void OpenLearning(object sender, RoutedEventArgs args) => LearningRequested?.Invoke();

    private void ReviewLink(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: InsightSituationConnection link, Tag: string action })
            LinkRequested?.Invoke(link, action);
    }

    private void SaveLimit(object sender, RoutedEventArgs args) => BudgetRequested?.Invoke();

    private void ReviewSuggestion(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: InsightSuggestionCard suggestion, Tag: string action })
            SuggestionRequested?.Invoke(suggestion, action == "apply");
    }

    internal void ScrollToTop() => Scroll.ChangeView(null, 0, null, true);

    internal void FocusLink()
    {
        if (lastLink == null || !lastLink.TryGetTarget(out var button) || !button.IsLoaded || !button.Focus(FocusState.Programmatic))
            AddGoal.Focus(FocusState.Programmatic);
    }

    private void Resize(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 830;
        Layout.ColumnDefinitions[1].Width = compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Layout.ColumnSpacing = compact ? 0 : 18;
        Grid.SetColumn(Options, compact ? 0 : 1);
        Grid.SetRow(Options, compact ? 2 : 1);
        Jump.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Plan(object sender, RoutedEventArgs args)
    {
        var context = (sender as FrameworkElement)?.DataContext;
        PlanningRequested?.Invoke(context is InsightComparisonCard result ? result.Goal : context as InsightGoalCard);
    }

    internal void FocusPlan()
    {
        ScrollToTop();
        if (DataContext is not InsightContinuityPanel { Planning: { HasResult: true } planning })
        {
            Recommend.Focus(FocusState.Programmatic);
            return;
        }

        ClosePlan.Focus(FocusState.Programmatic);
        var title = planning.HasNext ? NextTitle : ComparisonTitle;
        FrameworkElementAutomationPeer.FromElement(title)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void ClearPlan(object sender, RoutedEventArgs args)
    {
        (DataContext as InsightContinuityPanel)?.Planning?.Clear();
        Recommend.Focus(FocusState.Programmatic);
    }

    private void ResizeComparison(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 690;
        Comparison.ColumnDefinitions[1].Width = compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Comparison.ColumnSpacing = compact ? 0 : 24;
        Grid.SetColumn(Hypothetical, compact ? 0 : 1);
        Grid.SetRow(Hypothetical, compact ? 1 : 0);
    }

    private void JumpToOptions(object sender, RoutedEventArgs args)
    {
        Options.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0 });
        if (Microsoft.UI.Xaml.Input.FocusManager.FindFirstFocusableElement(OptionsList) is UIElement first)
            first.Focus(FocusState.Programmatic);
    }

    private void Add(object sender, RoutedEventArgs args) => EditRequested?.Invoke(null);

    private void DelegateGoal(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: InsightGoalCard card })
            DelegateRequested?.Invoke(card);
    }

    private void Edit(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: InsightGoalCard card })
            EditRequested?.Invoke(card);
    }

    private void Delete(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: InsightGoalCard card })
            DeleteRequested?.Invoke(card);
    }

    private void Check(object sender, RoutedEventArgs args)
    {
        if (sender is CheckBox { DataContext: InsightStepRow step })
            CheckRequested?.Invoke(step);
    }

    private void Choose(object sender, RoutedEventArgs args)
    {
        if (sender is CheckBox { DataContext: InsightLearningChoice choice })
            ChangeRequested?.Invoke(choice);
    }

    private void Forget(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: InsightSignalCard signal })
            ForgetRequested?.Invoke(signal);
    }

    private void ForgetAll(object sender, RoutedEventArgs args) => ForgetRequested?.Invoke(null);

    private void Follow(object sender, RoutedEventArgs args)
    {
        if (sender is HyperlinkButton { DataContext: InsightRelatedItem link } button)
        {
            lastLink = new(button);
            FollowRequested?.Invoke(link);
        }
    }
}
