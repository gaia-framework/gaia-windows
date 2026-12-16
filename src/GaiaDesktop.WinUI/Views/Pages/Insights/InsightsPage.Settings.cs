using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed class InsightSectionIconConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        InsightsPage.SectionIcon(value as string);

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed partial class InsightsPage
{
    private static readonly (string Key, string Label, string Icon, bool RequiresReliability)[] Sections =
    [
        ("General", "General behavior", "\uE713", false),
        ("Priorities", "Priorities and interests", "\uE734", true),
        ("Important", "Important alerts", "\uE7BA", true),
        ("Delivery", "Delivery and escalation", "\uEA8F", false),
        ("Availability", "Availability and interruptions", "\uE823", false),
        ("Sources", "Connected sources", "\uE71B", false),
        ("Learning", "Learning and reflections", "\uE82D", false),
        ("Standing", "Standing permissions", "\uE72E", true),
        ("Models", "Background activity and diagnostics", "\uE9D9", false)
    ];

    internal static string SectionIcon(string? label) =>
        Sections.FirstOrDefault(option => option.Label == label).Icon ?? "";

    private (bool Reliability, bool Availability)? capabilities;
    private string section = "General";
    private bool selectingSection;

    private void ArrangeSettings()
    {
        var settings = viewModel.Settings;
        var wide = Workspace.ActualWidth >= 810;
        SettingsTabs.Visibility = Visible(wide && settings != null);
        CompactSettings.Visibility = Visible(!wide && settings != null);
        if (settings == null)
        {
            SettingsStatus.Visibility = Visibility.Collapsed;
            return;
        }

        var availability = settings.HasAvailability || settings.HasFocus || settings.HasReliability;
        if (capabilities != (settings.HasReliability, availability))
        {
            capabilities = (settings.HasReliability, availability);
            var labels = Sections.Where(option => settings.HasReliability || !option.RequiresReliability)
                .Where(option => availability || option.Key != "Availability")
                .Select(option => option.Label).ToArray();
            SettingsTabs.ItemsSource = CompactSettings.ItemsSource = labels;
        }

        SelectSettingsSection(section);
    }

    private void SettingsTabChanged(object sender, SelectionChangedEventArgs args)
    {
        if (selectingSection || sender is not Selector { SelectedItem: string label })
            return;

        SelectSettingsSection(Sections.First(option => option.Label == label).Key);
        SettingsScroll.ChangeView(null, 0, null, true);
    }

    private void SelectSettingsSection(string key)
    {
        if (PreferencesEditor == null || viewModel.Settings == null)
            return;

        var choice = Sections.First(option => option.Key == key);
        if (!SettingsTabs.Items.Contains(choice.Label))
            choice = Sections[0];

        selectingSection = true;
        section = choice.Key;
        SettingsTabs.SelectedItem = CompactSettings.SelectedItem = choice.Label;
        PreferencesEditor.ShowSection(section);
        SettingsStatus.Visibility = Visible(section == "Models");
        selectingSection = false;
    }

    private void OpenSources(object? sender, EventArgs args) => FocusSettingsSection("Sources");

    private void OpenDelivery(object? sender, EventArgs args) => FocusSettingsSection("Delivery");

    private async void OpenAssignmentSettings(object? sender, EventArgs args)
    {
        if (viewModel.Settings?.Assignments is not { } reviewed || !viewModel.CanInteract || dialog != null || XamlRoot == null)
            return;

        var editor = new AssignmentOptions(reviewed, viewModel.AssignmentDestination);
        dialog = new ContentDialog
        {
            Title = "Assignment alerts & learning",
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Content = new ScrollViewer { Content = editor.Panel, MaxHeight = Math.Max(140, XamlRoot.Size.Height - 240) },
            PrimaryButtonText = "Save assignment settings",
            CloseButtonText = "Cancel"
        };

        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && editor.Change is { } change)
                await viewModel.SaveAssignmentSettingsAsync(reviewed, change, token);
        }
        finally
        {
            dialog = null;
            ArrangePanels();
        }
    }

    private void FocusSettingsSection(string key)
    {
        SelectSettingsSection(key);
        SettingsScroll.ChangeView(null, 0, null, true);
        Control navigation = SettingsTabs.Visibility == Visibility.Visible ? SettingsTabs : CompactSettings;
        navigation.Focus(FocusState.Programmatic);
    }
}
