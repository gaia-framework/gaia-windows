#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.ViewModels.Insights;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private static async Task VerifyControlsAsync(Window window, Frame frame, InsightsPage page,
        InsightsViewModel vm, InsightsClient client, InsightPreferences saved)
    {
        var status = await client.GetStatusAsync();
        Require(!status.Shadow && !(saved.Shadow ?? true) && !(saved.RespectAvailability ?? true) &&
            saved.HasFocusUntil && saved.FocusUntil == null && !saved.Toast && !saved.Push && !saved.Voice,
            "Use a disposable Insights owner with idle delivery controls and all channels disabled.");
        Invoke((Button)page.FindName("SettingsButton"));
        await Until(() => vm.Settings != null && !vm.Busy);
        var tabs = (ListView)page.FindName("SettingsTabs");
        var editor = (InsightPreferencesView)page.FindName("PreferencesEditor");
        var shadow = (ToggleSwitch)editor.FindName("PreviewOnly");
        var availability = (CheckBox)editor.FindName("RespectAvailability");
        var focus = (ComboBox)editor.FindName("FocusDuration");
        var limit = (NumberBox)editor.FindName("AlertLimit");
        var model = (NumberBox)editor.FindName("ModelLimit");
        var reflections = (CheckBox)editor.FindName("ReflectOnFeedback");
        async Task<InsightPreferences> SaveAsync()
        {
            var draft = vm.Settings;
            Invoke((Button)page.FindName("SaveSettings"));
            await Until(() => !vm.Busy && vm.Settings != null && !ReferenceEquals(vm.Settings, draft));
            return await client.GetPreferencesAsync();
        }

        await ToggleSettingAsync(shadow, vm);
        await Until(() => vm.Settings is { Shadow: true });
        await Shot(page, "preview-only.png");
        tabs.SelectedItem = "Connected sources";
        await Shot(page, "connected-sources.png");
        tabs.SelectedItem = "Delivery and escalation";
        await Until(() => limit.ActualHeight > 0);
        limit.Value = 0;
        await Until(() => vm.Settings?.DailyLimit == 0);
        tabs.SelectedItem = "Availability and interruptions";
        focus.SelectedIndex = 1;
        availability.IsChecked = true;
        await Shot(page, "pause-alerts.png");
        Require(focus.ActualHeight > 0 && availability.ActualHeight > 0 && limit.Maximum == status.NotificationCeiling,
            "Missing pause controls or server limit.");
        window.AppWindow.Resize(new(460, 850));
        ((Grid)frame.Parent).RequestedTheme = ElementTheme.Light;
        await Shot(page, "compact-delivery.png");
        tabs.SelectedItem = "Background activity and diagnostics";
        await Until(() => model.ActualHeight > 0);
        model.Value = 0;
        await Until(() => vm.Settings?.DailyModelLimit == 0);
        await Shot(page, "compact-feedback.png");
        Require(model.Maximum == status.ModelRequestCeiling && !reflections.IsEnabled,
            "Unexpected model budget or reflections permission.");
        var updated = await SaveAsync();
        try
        {
            Require((updated.Shadow ?? false) && (updated.RespectAvailability ?? false) &&
                updated.FocusUntil > vm.Now.AddMinutes(58) && updated.DailyModelLimit == 0 &&
                updated.DailyLimit == 0 && saved.Sources.ToHashSet().SetEquals(updated.Sources),
                "Settings did not round trip or changed source permissions.");
            Require((await client.GetStatusAsync()).Shadow && (await client.ListAsync()).Items.Count == 0,
                "Preview mode must hide the inbox.");
            Trace("Live SDK confirmed silent evaluation, paused alerts, availability and both zero caps.");
        }
        finally
        {
            await client.SavePreferencesAsync(saved with { Revision = updated.Revision });
        }

        Require(!(await client.GetStatusAsync()).Shadow && (await client.GetPreferencesAsync()).FocusUntil == null,
            "Could not restore the original settings.");
        window.AppWindow.Resize(new(1250, 880));
        Invoke(Desc<Button>(page).First(button => button.Content as string == "Cancel"));
        await Until(() => !vm.Busy && vm.Tab == InsightTab.Inbox && vm.Rows.Any(r => r.Data.ConfirmedDueAt != null));
        var index = vm.Rows.ToList().FindIndex(row => row.Data.ConfirmedDueAt != null);
        var list = (ListView)page.FindName("Inbox");
        await Until(() => list.ContainerFromIndex(index) != null);
        var item = (ListViewItem)list.ContainerFromIndex(index);
        ((IInvokeProvider)new ListViewItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => !vm.Busy && vm.Selected != null);
        var action = Desc<Button>(page).First(b => b.Tag is InsightAction { Id: "create_reminder" });
        Invoke(action);
        await Until(() => OpenDialog(frame)?.PrimaryButtonText == "Preview reminder");
        var picker = OpenDialog(frame)!;
        await Shot(picker, "reminder-timing.png");
        var choices = Desc<ComboBox>(picker).First(b => b.Header as string == "Remind me");
        choices.SelectedItem = choices.Items.Cast<ComboBoxItem>().First(i => i.Tag as string == "custom");
        await Shot(picker, "reminder-custom.png");
        var zone = TimeZoneInfo.FindSystemTimeZoneById(saved.TimeZone);
        var suggested = TimeZoneInfo.ConvertTime(vm.Now.AddHours(1), zone).Date;
        Require(Desc<CalendarDatePicker>(picker).Single().Date?.LocalDateTime.Date == suggested,
            "Custom reminder calendar shifted the suggested day.");
        choices.SelectedItem = choices.Items.Cast<ComboBoxItem>().First(i => i.Tag as string == "before_1h" && i.IsEnabled);
        Invoke(Desc<Button>(picker).First(b => b.Content as string == "Preview reminder"));
        await Until(() => OpenDialog(frame)?.PrimaryButtonText == "Confirm");
        var preview = OpenDialog(frame)!;
        await VerifyReminderPreviewAsync(preview, vm);
        if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_CONFIRM") == "true")
        {
            Invoke(Desc<Button>(preview).First(b => b.Content as string == "Confirm"));
            await Until(() => !vm.Busy);
            Require(vm.Receipt is { ConversationId.Length: > 0 } && ReferenceEquals(frame.Content, page),
                "Expected a linked reminder chat and no navigation away from Insights.");
            Trace("Confirmed one test reminder. A chat was linked and the current page stayed open.");
        }
        else
            preview.Hide();
    }

    private static async Task VerifyReminderPreviewAsync(ContentDialog preview, InsightsViewModel vm)
    {
        await Shot(preview, "reminder-preview.png");
        Require(preview.DefaultButton == ContentDialogButton.Close && vm.Receipt == null, "Preview scheduled a reminder.");
        var details = Desc<Expander>(preview).Single(box => box.Header as string == "Exact parameters (JSON)");
        var terms = Desc<TextBlock>(preview).Single(text => text.Text.Contains("Preview expires", StringComparison.Ordinal));
        Require(!details.IsExpanded && terms.Text.Contains("Provider charges", StringComparison.Ordinal) &&
            !terms.Text.Contains("commitmentMemoryId", StringComparison.Ordinal), "Keep approval terms visible and separate from JSON.");
        details.IsExpanded = true;
        await Until(() => details.Content is TextBlock { ActualHeight: > 0 });
        Require(details.Content is TextBlock { IsTextSelectionEnabled: true } raw &&
            raw.Text.Contains("commitmentMemoryId", StringComparison.Ordinal), "Missing selectable reminder parameters.");
        details.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0 });
        await Shot(preview, "reminder-parameters.png");
        details.IsExpanded = false;
        Require(vm.Receipt == null, "Inspecting parameters must never approve the action.");
    }
}
