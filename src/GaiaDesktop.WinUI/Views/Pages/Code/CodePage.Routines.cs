using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class CodePage
{
    private async void HostedChecksClick(object sender, RoutedEventArgs args)
    {
        var visit = lifetime;
        if (visit == null || challenge != null) return;
        var report = await model.HostedChecksAsync(visit.Token);
        if (visit != lifetime || report == null) return;
        var list = new StackPanel { Spacing = 10 };
        var sha = Description($"Pushed commit\n{report.Sha}");
        sha.IsTextSelectionEnabled = true;
        list.Children.Add(sha);
        if (report.Truncated) list.Children.Add(Description("Only part of the check list is available."));
        if (report.Checks.Length == 0) list.Children.Add(Description("No checks reported for this commit."));
        foreach (var check in report.Checks) list.Children.Add(Description($"{check.Status} · {check.Name}"));
        await ShowDecisionAsync(report.Summary, list, null);
    }

    private static NumberBox Quantity(string header, int value, int min, int max) => new()
    {
        Header = header,
        Minimum = min,
        Maximum = max,
        Value = value,
        ValidationMode = NumberBoxValidationMode.Disabled,
        SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    private async void RoutinesClick(object sender, RoutedEventArgs args)
    {
        var visit = lifetime;
        if (visit == null || challenge != null || !await model.LoadRoutinesAsync(visit.Token)
            || visit != lifetime || model.Access is not { } access) return;
        if (model.Routines.Length == 0)
        {
            await ShowDecisionAsync("Routines", Description("No approved routines for your repositories."), null);
            return;
        }

        CodeRoutineRun? picked = null;
        var (panel, picker, mode, interval, limit) = RoutineForm(access, run => picked = run);
        bool review = await ShowDecisionAsync("Routines", panel, "Review", defaultAction: ContentDialogButton.Primary);
        if (visit != lifetime) return;
        if (picked != null)
        {
            await OpenFromListAsync(picked.Id);
            return;
        }
        if (!review || picker.SelectedItem is not CodeRoutine selected || mode.SelectedIndex < 0) return;
        await ConfirmRoutineAsync(selected, access, mode.SelectedIndex == 0, interval.Value, limit.Value, visit);
    }

    private (StackPanel Panel, ComboBox Picker, ComboBox Mode, NumberBox Interval, NumberBox Limit)
        RoutineForm(CodeCapabilities access, Action<CodeRoutineRun> select)
    {
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(4) };
        var picker = new ComboBox
        {
            Header = "Approved routine",
            ItemsSource = model.Routines,
            DisplayMemberPath = nameof(CodeRoutine.Name),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var details = Description("");
        details.IsTextSelectionEnabled = true;
        var mode = new ComboBox { Header = "Action", HorizontalAlignment = HorizontalAlignment.Stretch };
        var interval = Quantity("Interval in minutes (60–10,080)", 1440, 60, 10080);
        var limit = Quantity("Number of runs (1–30)", 5, 1, 30);
        var cadence = new StackPanel { Spacing = 8 };
        cadence.Children.Add(interval);
        cadence.Children.Add(limit);
        panel.Children.Add(picker);
        panel.Children.Add(details);
        panel.Children.Add(mode);
        panel.Children.Add(cadence);
        var recent = new StackPanel { Spacing = 6 };
        panel.Children.Add(recent);

        void Update()
        {
            bool schedule = mode.SelectedIndex == 1 && picker.SelectedItem is CodeRoutine { Schedule: null };
            cadence.Visibility = schedule ? Visibility.Visible : Visibility.Collapsed;
            if (challenge != null)
                challenge.IsPrimaryButtonEnabled = !schedule || CodeSchedule.InBounds(interval.Value, limit.Value);
        }

        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is not CodeRoutine item) return;
            details.Text = item.Describe(access);
            RenderRecentRuns(recent, item, access.CanReview, select);
            mode.ItemsSource = new[] { "Run once", item.Schedule == null ? "Schedule…" : "Cancel schedule…" };
            mode.SelectedIndex = 0;
            Update();
        };
        mode.SelectionChanged += (_, _) => Update();
        interval.ValueChanged += (_, _) => Update();
        limit.ValueChanged += (_, _) => Update();
        picker.SelectedIndex = 0;
        return (panel, picker, mode, interval, limit);
    }

    private void RenderRecentRuns(StackPanel recent, CodeRoutine item, bool canReview, Action<CodeRoutineRun> select)
    {
        recent.Children.Clear();
        if (item.RecentRuns is not { Length: > 0 } history) return;
        recent.Children.Add(new TextBlock { Text = "Recent runs", Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        foreach (var run in history)
        {
            var description = new StackPanel { Spacing = 2 };
            description.Children.Add(new TextBlock
            {
                Text = run.Heading,
                TextWrapping = TextWrapping.Wrap
            });
            description.Children.Add(new TextBlock
            {
                Text = run.CheckSummary,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                TextWrapping = TextWrapping.Wrap
            });
            var content = new Grid { ColumnSpacing = 12 };
            content.ColumnDefinitions.Add(new ColumnDefinition());
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var next = new FontIcon { Glyph = "\uE76C", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(next, 1);
            content.Children.Add(description);
            content.Children.Add(next);
            var row = new Button
            {
                Content = content,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsEnabled = canReview
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row, $"Open run · {run.Summary}");
            row.Click += (_, _) =>
            {
                select(run);
                challenge?.Hide();
            };
            recent.Children.Add(row);
        }
    }

    private async Task ConfirmRoutineAsync(CodeRoutine selected, CodeCapabilities access, bool once,
        double interval, double limit, CancellationTokenSource visit)
    {
        var confirm = selected.Name + "\n" + selected.Describe(access);
        if (once && !selected.CanRunNow)
        {
            await ShowDecisionAsync("Waiting for passing checks", Description(confirm), null);
            return;
        }

        if (once)
        {
            if (HasDraft)
                confirm += "\n\nOpening this session discards your unsent draft.";
            if (await ShowDecisionAsync("Start one run?", Description(confirm), "Run once") && visit == lifetime &&
                await model.RunRoutineAsync(selected, visit.Token) && visit == lifetime) ClearDraft();
            return;
        }

        await ConfirmScheduleAsync(selected, confirm, interval, limit, visit);
    }

    private async Task ConfirmScheduleAsync(CodeRoutine selected, string confirm, double interval, double limit,
        CancellationTokenSource visit)
    {
        bool cancel = selected.Schedule != null;
        if (!cancel && !CodeSchedule.InBounds(interval, limit)) return;
        int? minutes = cancel ? null : (int)interval;
        int? count = cancel ? null : (int)limit;
        confirm += cancel ? "\n\nCancel future runs only. Work already running will continue."
            : $"\n\nEvery {minutes:N0} minutes · {count} runs maximum. Nothing will be published automatically.";
        if (!await ShowDecisionAsync(cancel ? "Stop scheduled runs?" : "Schedule this routine?", Description(confirm),
            cancel ? "Stop schedule" : "Schedule") || visit != lifetime ||
            !await model.ChangeScheduleAsync(selected, minutes, count, visit.Token) || visit != lifetime) return;

        var updated = model.Routines.FirstOrDefault(item => item.Id == selected.Id);
        await ShowDecisionAsync("Schedule updated", Description(updated?.Schedule?.Summary ?? "No active schedule."), null);
    }
}
