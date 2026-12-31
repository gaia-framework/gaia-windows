using Gaia.Sdk.Watchers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class WatcherDetailsDialog : ContentDialog
{
    public enum WatcherAction { None, Edit, DeviceRules, Toggle, WatchAgain, Delete }

    public WatcherAction Action { get; private set; }

    public WatcherDetailsDialog(Watcher watcher, IReadOnlyList<WatcherCheck> checks)
    {
        InitializeComponent();
        Title = watcher.Title;
        ConditionText.Text = watcher.Instruction;
        StatusText.Text = DisplayLabel(watcher.Status);
        SourceText.Text = $"Source · {watcher.Source}";
        if (watcher.NextCheckAt is { } next)
        {
            NextCheckText.Text = $"Next check {next.ToLocalTime():g}";
            NextCheckText.Visibility = Visibility.Visible;
        }

        if (!string.IsNullOrWhiteSpace(watcher.LastError))
        {
            ErrorText.Text = watcher.LastError;
            ErrorText.Visibility = Visibility.Visible;
        }

        ConfigureActions(watcher);

        History.ItemsSource = checks.Select(check => new WatcherHistoryRow(check)).ToArray();
        EmptyHistory.Visibility = checks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ConfigureActions(Watcher watcher)
    {
        var rule = watcher.Observe["kind"]?.ToString() == "device_rule";
        var completed = watcher.Status == "completed";
        var edit = rule ? WatcherAction.DeviceRules : WatcherAction.Edit;
        var editLabel = rule ? "Open device rule" : "Edit watcher";
        var toggleLabel = watcher.Status == "active" ? "Pause" : "Resume";
        var primary = watcher.Status switch
        {
            "completed" when !rule => WatcherAction.WatchAgain,
            "paused" or "needs_attention" => WatcherAction.Toggle,
            _ => edit
        };
        PrimaryButtonText = primary switch {
            WatcherAction.WatchAgain => "Watch again",
            WatcherAction.Toggle => toggleLabel,
            _ => editLabel
        };
        DefaultButton = primary == WatcherAction.Toggle ? ContentDialogButton.Close : ContentDialogButton.Primary;
        PrimaryButtonClick += (_, _) => Action = primary;
        EditItem.Text = editLabel;
        EditItem.Tag = edit;
        EditItem.Visibility = primary == edit ? Visibility.Collapsed : Visibility.Visible;
        ToggleItem.Text = toggleLabel;
        ToggleItem.Visibility = completed || primary == WatcherAction.Toggle ? Visibility.Collapsed : Visibility.Visible;
        DeleteSeparator.Visibility = EditItem.Visibility == Visibility.Visible || ToggleItem.Visibility == Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowWorkflowSource(string? checkId, string? notice)
    {
        PrimaryButtonText = string.Empty;
        DefaultButton = ContentDialogButton.Close;
        ManageWatcher.Visibility = Visibility.Collapsed;
        HistoryHeading.Text = checkId is null ? "Recent checks" : "Originating check";
        SourceNotice.Text = notice ?? checkId;
        SourceNotice.Visibility = Visibility.Visible;
        if (checkId is not null) EmptyHistory.Visibility = Visibility.Collapsed;
    }

    private void EditClick(object sender, RoutedEventArgs args) => Choose((WatcherAction)EditItem.Tag);
    private void ToggleClick(object sender, RoutedEventArgs args) => Choose(WatcherAction.Toggle);
    private void DeleteClick(object sender, RoutedEventArgs args) => Choose(WatcherAction.Delete);

    private void Choose(WatcherAction action)
    {
        Action = action;
        Hide();
    }

    internal static string DisplayLabel(string value) =>
        value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..].Replace('_', ' ');
}

public sealed class WatcherHistoryRow(WatcherCheck check)
{
    public string Outcome => (check.Decision ?? check.Status) switch {
        "notify" => "Match found",
        "quiet" => "Quiet check",
        "insufficient_evidence" => "Not enough information",
        var value => WatcherDetailsDialog.DisplayLabel(value)
    };
    public string Time => check.ScheduledAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    public string? Summary => check.Summary;
    public string? Gap => check.GapStartedAt is { } start && check.GapEndedAt is { } end
        ? $"Observation gap from {start.ToLocalTime():g} to {end.ToLocalTime():g}" : null;
    public string? Delivery => check.DeliveryStatus switch {
        null => null,
        "delivered" => "Delivered",
        "dispatching" => "Delivery in progress",
        var status => $"Delivery {status.Replace('_', ' ')}"
    };
    public Visibility SummaryVisibility => Visible(Summary);
    public Visibility GapVisibility => Visible(Gap);
    public Visibility DeliveryVisibility => Visible(Delivery);

    private static Visibility Visible(string? value) => string.IsNullOrWhiteSpace(value) ? Visibility.Collapsed : Visibility.Visible;
}
