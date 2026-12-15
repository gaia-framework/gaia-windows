using System;
using System.Threading.Tasks;
using GaiaDesktop.Shared.ViewModels.Insights;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class InsightsPage
{
    private async Task<InsightReminderChoice?> ChooseReminderTimeAsync(InsightReminderSchedule schedule)
    {
        if (dialog != null || token.IsCancellationRequested || !viewModel.Current || XamlRoot == null)
            return null;

        var content = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 18, 0) };
        content.Children.Add(new TextBlock { Text = schedule.Description, TextWrapping = TextWrapping.Wrap });
        var choices = new ComboBox { Header = "Remind me", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var option in schedule.Options)
        {
            var item = new ComboBoxItem { Content = option.Label, Tag = option.Timing, IsEnabled = option.Available };
            choices.Items.Add(item);
            if (option.Available && choices.SelectedIndex < 0)
                choices.SelectedItem = item;
        }

        content.Children.Add(choices);
        var custom = new StackPanel { Spacing = 8 };
        var date = new CalendarDatePicker
        {
            Header = "Reminder date",
            // The native calendar displays an instant in device time. Keep the selected civil day.
            Date = new DateTimeOffset(schedule.InitialDate.Date.AddHours(12)),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var time = new TimePicker
        {
            Header = "Reminder time",
            ClockIdentifier = "24HourClock",
            Time = new TimeSpan(schedule.InitialDate.Hour, schedule.InitialDate.Minute, 0)
        };
        custom.Children.Add(date);
        custom.Children.Add(time);
        content.Children.Add(custom);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(error, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        content.Children.Add(error);
        content.Children.Add(new TextBlock
        {
            Text = "Confirming creates a new regular chat for final approval. Previewing creates no chat.",
            TextWrapping = TextWrapping.Wrap
        });

        void UpdateChoice()
        {
            custom.Visibility = Visible(choices.SelectedItem is ComboBoxItem { Tag: "custom" });
            error.Visibility = Visibility.Collapsed;
        }

        choices.SelectionChanged += (_, _) => UpdateChoice();
        UpdateChoice();
        var picker = new ContentDialog
        {
            Title = "Choose a reminder time",
            RequestedTheme = ActualTheme,
            XamlRoot = XamlRoot,
            Content = new ScrollViewer { Content = content, MaxHeight = 380 },
            PrimaryButtonText = "Preview reminder",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        InsightReminderChoice? result = null;
        picker.PrimaryButtonClick += (_, args) =>
        {
            try
            {
                var timing = (choices.SelectedItem as ComboBoxItem)?.Tag as string;
                result = schedule.Choose(timing ?? "", date.Date?.LocalDateTime.Date, time.Time);
            }
            catch (ArgumentException ex)
            {
                args.Cancel = true;
                error.Text = ex.Message;
                error.Visibility = Visibility.Visible;
                error.StartBringIntoView();
            }
        };

        dialog = picker;
        try
        {
            return await picker.ShowAsync() == ContentDialogResult.Primary && viewModel.Current && !token.IsCancellationRequested
                ? result : null;
        }
        finally
        {
            dialog = null;
        }
    }
}
