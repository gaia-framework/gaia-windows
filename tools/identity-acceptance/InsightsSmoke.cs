#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.Models.Session;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.Services.Session;
using GaiaDesktop.Shared.ViewModels.Insights;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private static bool TestInsights => Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE") == "true";

    private static readonly System.Text.Json.JsonSerializerOptions DraftText = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private async Task VerifyInsightsAsync(INavigationService navigation)
    {
        var client = ServiceHost.Services.GetRequiredService<InsightsClient>();
        var saved = await client.GetPreferencesAsync();
        var frame = new Frame();
        navigation.MainFrame = frame;
        var surface = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" RequestedTheme="Dark" Background="{ThemeResource SolidBackgroundFillColorBaseBrush}" />
            """);
        surface.Children.Add(frame);
        var window = new Window { Content = surface, Title = "GAIA Insights acceptance" };
        typeof(App).GetProperty(nameof(MainWindow))!.SetValue(null, window);
        window.AppWindow.MoveAndResize(new(-3500, 40, 1300, 860));
        window.Activate();
        frame.Navigate(typeof(InsightsPage));
        await Until(() => frame.Content is InsightsPage { IsLoaded: true });
        var page = (InsightsPage)frame.Content;
        var vm = (InsightsViewModel)page.DataContext;
        await Until(() => !vm.Busy && (vm.Health.Length > 0 || vm.Message.Length > 0));
        if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_HORIZON") == "true")
        {
            await VerifyHorizonAsync(window, frame, page, vm, client);
            return;
        }

        if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_SETUP") == "true")
        {
            await VerifySetupAsync(window, page, vm, client, saved);
            return;
        }
        if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_SITUATIONS") == "true")
        {
            await VerifySituationsAsync(window, frame, page, vm, client);
            if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_QUESTIONS") == "true")
                await VerifyClarificationAsync(window, page, vm, client);

            return;
        }
        if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_TIMING") == "true")
        {
            await VerifyTimingAsync(page, vm, client, saved);
            return;
        }
        if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_RANKING") == "true")
        {
            await VerifyRankingAsync(page, vm, client, saved);
            return;
        }
        if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_RELIABILITY") == "true")
        {
            await VerifyReliabilityAsync(window, frame, page, vm, client, saved);
            return;
        }
        if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_CONTINUITY") == "true")
        {
            await VerifyContinuityAsync(window, frame, page, vm, client);
            return;
        }
        Require(vm.CanReview && vm.Rows.Count > 0, "Expected a review-capable server and active inbox.");
        await Shot(page, "private-inbox.png");
        if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_CONTROLS") == "true")
        {
            await VerifyControlsAsync(window, frame, page, vm, client, saved);
            return;
        }
        await VerifyInboxAsync(window, frame, surface, page, vm, client, saved);
    }

    private async Task VerifyInboxAsync(Window window, Frame frame, Grid surface, InsightsPage page,
        InsightsViewModel vm, InsightsClient client, InsightPreferences saved)
    {
        Require(Desc<TextBlock>(page).Any(text => text.Text == vm.DeliverySummary && text.ActualHeight > 0),
            "Inbox is missing the current delivery channels.");
        var personal = (StackPanel)page.FindName("PersonalScope");
        var onlyPersonal = vm.Projects.Count == 1 && vm.Assistants.Count == 1;
        Require((personal.Visibility == Visibility.Visible) == onlyPersonal, "Unexpected Personal view label.");
        Require(((ComboBox)page.FindName("Project")).Visibility == (onlyPersonal ? Visibility.Collapsed : Visibility.Visible),
            "Show the project selector only when there are destination choices.");
        var tabs = (SelectorBar)page.FindName("Tabs");
        var compact = (ComboBox)page.FindName("CompactTabs");

        async Task SelectAsync(InsightTab tab)
        {
            if (compact.Visibility == Visibility.Visible)
                compact.SelectedIndex = (int)tab;
            else
                tabs.SelectedItem = tabs.Items[(int)tab];

            await Until(() => !vm.Busy && vm.Tab == tab);
            await Task.Delay(300);
        }

        await SelectAsync(InsightTab.CatchUp);
        Require(vm.CanAcknowledge && vm.Rows.Count > 0 && vm.Rows[0].GroupHeading.Length > 0, "Need a new review batch.");
        await Shot(page, "catch-up.png");
        var inbox = (ListView)page.FindName("Inbox");
        var item = (ListViewItem)inbox.ContainerFromIndex(0);
        ((IInvokeProvider)new ListViewItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => vm.Selected != null);
        Require(vm.Selected?.Citations.Count > 0, "Missing supporting evidence.");
        await Shot(page, "review-detail.png");
        window.AppWindow.Resize(new(460, 540));
        surface.RequestedTheme = ElementTheme.Light;
        await Shot(page, "compact-detail.png");
        Require(((Grid)page.FindName("InboxPanel")).Visibility == Visibility.Collapsed, "Detail must use the full narrow window.");
        Invoke((Button)page.FindName("CloseItem"));
        await Until(() => vm.Selected == null);
        await Shot(page, "short-catch-up.png");
        Require(inbox.ActualHeight > 100 && ((Button)page.FindName("MarkReviewed")).ActualHeight > 0,
            "The review batch must stay scrollable in a short window.");
        Trace("Grouped review batch and evidence opened. Resizing kept the selected insight and the review list accessible.");

        window.AppWindow.Resize(new(460, 840));
        await Shot(page, "compact-catch-up.png");
        Require(compact.Visibility == Visibility.Visible, "Missing compact selector.");
        await SelectAsync(InsightTab.Quiet);
        await VerifyDeliverySimulationAsync(window, page, surface, vm, client, saved);
        await VerifyDeliveryEditorAsync(window, page, surface, vm, client, saved);

        await SelectAsync(InsightTab.CatchUp);
        Require(vm.CanAcknowledge, "Opening the batch should not acknowledge it.");
        if (Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_REVIEW") == "true")
            await VerifyReviewEventAsync(page, vm, client);
        else
            await VerifyDiscussionAsync(frame, page, vm);
    }

    private static async Task VerifyDeliverySimulationAsync(Window window, InsightsPage page, Grid surface,
        InsightsViewModel vm, InsightsClient client, InsightPreferences saved)
    {
        Require(vm.Quiet != null, "Quiet view failed.");
        await Shot(page, "compact-quiet.png");
        var limit = (NumberBox)page.FindName("PreviewLimit");
        var replacement = saved.DailyLimit == 0 ? 1 : 0;
        limit.Value = replacement;
        await Until(() => vm.Quiet?.DailyLimit == replacement);
        Invoke((Button)page.FindName("CompareButton"));
        await Until(() => !vm.Busy && ((vm.Quiet?.HasPreview ?? false) || vm.Message.Length > 0));
        Require(vm.Quiet?.HasPreview ?? false, "Expected a delivery simulation.");
        await Shot(page, "compact-comparison.png");
        window.AppWindow.Resize(new(1280, 900));
        await Shot(page, "comparison.png");
        surface.RequestedTheme = ElementTheme.Dark;
        await Shot(page, "dark-comparison.png");
        Invoke((Button)page.FindName("SettingsButton"));
        await Until(() => vm.Settings != null);
        Require(vm.Settings?.DailyLimit == saved.DailyLimit && (await client.GetPreferencesAsync()).Revision == saved.Revision,
            "The simulation changed saved preferences.");
    }

    private static async Task VerifyDeliveryEditorAsync(Window window, InsightsPage page, Grid surface,
        InsightsViewModel vm, InsightsClient client, InsightPreferences saved)
    {
        var settingsTabs = (ListView)page.FindName("SettingsTabs");
        var editor = (InsightPreferencesView)page.FindName("PreferencesEditor");
        await Shot(page, "general-settings.png");
        saved = await VerifyDateQuestionsAsync(window, page, surface, editor, vm, client, saved);

        var pause = (ToggleSwitch)editor.FindName("Pause");
        await ToggleSettingAsync(pause, vm);
        await Until(() => vm.Settings is { Paused: true });
        await Shot(page, "pause-controls.png");
        await ToggleSettingAsync(pause, vm);
        await Until(() => vm.Settings is { Paused: false });
        settingsTabs.SelectedItem = "Connected sources";
        await Shot(page, "sources-and-scope.png");
        surface.RequestedTheme = ElementTheme.Light;
        settingsTabs.SelectedItem = "Delivery and escalation";
        await Shot(page, "delivery-and-quiet-hours.png");
        window.AppWindow.Resize(new(460, 840));
        await Shot(page, "compact-delivery.png");
        settingsTabs.SelectedItem = "Background activity and diagnostics";
        await Shot(page, "compact-model-permissions.png");
        var modelLimit = (NumberBox)editor.FindName("ModelLimit");
        var status = await client.GetStatusAsync();
        if (status.ModelRequestCeiling is { } ceiling)
        {
            Require(modelLimit.ActualHeight > 0 && modelLimit.Maximum == ceiling &&
                modelLimit.Value == Math.Min(ceiling, saved.DailyModelLimit ?? ceiling), "Incorrect daily model budget.");
            modelLimit.Value = 0;
            await Until(() => vm.Settings?.DailyModelLimit == 0);
            window.AppWindow.Resize(new(1280, 900));
            await Shot(page, "model-budget-zero.png");
            window.AppWindow.Resize(new(460, 840));
        }
        else
            Require(modelLimit.ActualHeight == 0, "Daily model budget should be hidden on a legacy server.");
        settingsTabs.SelectedItem = "General behavior";
        await Shot(page, "compact-controls.png");
        Require((await client.GetPreferencesAsync()).Revision == saved.Revision,
            "Unsaved channel choices changed permissions.");
        Invoke(Desc<Button>(page).First(button => button.Content as string == "Cancel"));
        await Until(() => !vm.Busy && vm.Tab == InsightTab.Quiet);
        Trace("Compact and desktop delivery previews left settings unchanged.");
    }

    private static async Task<InsightPreferences> VerifyDateQuestionsAsync(Window window, InsightsPage page, Grid surface,
        InsightPreferencesView editor, InsightsViewModel vm, InsightsClient client, InsightPreferences saved)
    {
        var dateQuestions = (StackPanel)editor.FindName("DateQuestions");
        var clarify = (CheckBox)editor.FindName("ClarifyDates");
        var saveDates = Environment.GetEnvironmentVariable("GAIA_INSIGHTS_SMOKE_DATES") == "true";
        if (saveDates)
            Require(saved.ClarifyDates.HasValue && saved.Enabled && saved.Sources.Contains("learned") &&
                saved.Categories.Contains("commitment") && clarify.IsEnabled, "Date questions need both grants.");
        Require((dateQuestions.Visibility == Visibility.Visible) == saved.ClarifyDates.HasValue,
            "Inline date questions must follow server support.");
        if (saved.ClarifyDates is { } prior)
        {
            Require(clarify.IsChecked == prior, "Incorrect date question preference.");
            await Shot(page, "date-questions-desktop.png");
            if (clarify.IsEnabled)
            {
                clarify.IsChecked = !prior;
                await Until(() => vm.Settings is { } settings && settings.ClarifyDates != prior);
                var draft = vm.Settings?.ToRequest() ?? throw new InvalidOperationException("Date preferences are missing.");
                Require(draft.ClarifyDates == !prior && draft.Voice == saved.Voice &&
                    draft.Push == saved.Push && draft.Toast == saved.Toast, "Date questions changed other channels.");
                window.AppWindow.Resize(new(460, 900));
                surface.RequestedTheme = ElementTheme.Light;
                await Shot(page, "date-questions-compact.png");
                if (saveDates)
                {
                    saved = await SaveDateQuestionsAsync(page, vm, client, saved, !prior);
                    await Shot(page, "date-questions-saved.png");
                }
                clarify.IsChecked = prior;
                if (saveDates)
                    saved = await SaveDateQuestionsAsync(page, vm, client, saved, prior);
                window.AppWindow.Resize(new(1280, 900));
                surface.RequestedTheme = ElementTheme.Dark;
            }
            Trace(saveDates ? "Saved, reloaded and restored inline date questions with other permissions unchanged."
                : "Checked inline date questions without saving or enabling alerts.");
        }

        return saved;
    }

    private static async Task ToggleSettingAsync(ToggleSwitch control, InsightsViewModel vm)
    {
        // A settings card binds its switch when the native template is loaded.
        await Until(() => control.IsLoaded && control.IsEnabled && control.ActualHeight > 0 &&
            ReferenceEquals(control.DataContext, vm.Settings));
        ((IToggleProvider)new ToggleSwitchAutomationPeer(control).GetPattern(PatternInterface.Toggle)).Toggle();
    }

    private static async Task VerifySetupAsync(Window window, InsightsPage page, InsightsViewModel vm,
        InsightsClient client, InsightPreferences saved)
    {
        Require(!saved.Enabled && saved.Sources.Length == 0 && vm.ShowSetup, "Start with Insights off and no permissions.");
        await Shot(page, "setup.png");
        Invoke((Button)page.FindName("StartSetup"));
        await Until(() => !vm.Busy && vm.Settings != null);
        var editor = (InsightPreferencesView)page.FindName("PreferencesEditor");
        var tabs = (ListView)page.FindName("SettingsTabs");
        var master = (ToggleSwitch)editor.FindName("Master");
        Require(!master.IsOn, "Opening setup silently enabled Insights.");
        await ToggleSettingAsync(master, vm);
        await Until(() => vm.Settings is { Enabled: true });
        Invoke((Button)editor.FindName("ChooseSources"));
        await Until(() => tabs.SelectedItem as string == "Connected sources");
        var memory = Desc<CheckBox>(editor).First(box => box.DataContext is InsightOption { Id: "memory" } && box.IsEnabled);
        memory.IsChecked = true;
        await Until(() => vm.Settings is { } settings && settings.ToRequest().Sources.SequenceEqual(["memory"]));
        await Shot(page, "setup-source.png");
        tabs.SelectedItem = "General behavior";
        window.AppWindow.Resize(new(460, 860));
        ((Grid)window.Content).RequestedTheme = ElementTheme.Light;
        await Shot(page, "setup-compact.png");
        var delivery = (HyperlinkButton)editor.FindName("ChooseDelivery");
        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(delivery).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => tabs.SelectedItem as string == "Delivery and escalation");
        await Shot(page, "setup-delivery.png");
        var draft = Required(vm.Settings).ToRequest();
        Require(!draft.Push && !draft.Toast && !draft.Voice && !draft.Personalize && !draft.Model,
            "Choosing memory should not opt into alerts, personalization or model use.");
        Invoke(Desc<Button>(page).First(button => button.Content as string == "Cancel"));
        await Until(() => vm.ShowSetup && !vm.Busy);
        var after = await client.GetPreferencesAsync();
        Require(after.Revision == saved.Revision && !after.Enabled && after.Sources.Length == 0,
            "Cancelling setup persisted permissions.");
        Trace("First setup stayed opt-in. Chose saved memory, reviewed channels and cancelled without granting access.");
    }

    private static async Task<InsightPreferences> SaveDateQuestionsAsync(InsightsPage page, InsightsViewModel vm,
        InsightsClient client, InsightPreferences original, bool desired)
    {
        await Until(() => vm.Settings?.ClarifyDates == desired && !vm.Busy);
        var before = vm.Settings;
        Invoke((Button)page.FindName("SaveSettings"));
        await Until(() => !vm.Busy && vm.Settings != null && !ReferenceEquals(vm.Settings, before));
        var saved = await client.GetPreferencesAsync();
        Require(saved.Revision > original.Revision && saved.ClarifyDates == desired && vm.Settings?.ClarifyDates == desired,
            "Saved inline questions did not reload.");
        Require(saved.Voice == original.Voice && saved.Push == original.Push && saved.Toast == original.Toast &&
            saved.Model == original.Model && saved.Semantic == original.Semantic && saved.DailyLimit == original.DailyLimit &&
            saved.DailyModelLimit == original.DailyModelLimit && saved.BriefingTime == original.BriefingTime &&
            saved.Sources.ToHashSet().SetEquals(original.Sources) && saved.Categories.ToHashSet().SetEquals(original.Categories),
            "Saving date questions changed other permissions.");
        return saved;
    }

    private static async Task VerifyDiscussionAsync(Frame frame, InsightsPage page, InsightsViewModel vm)
    {
        var inbox = (ListView)page.FindName("Inbox");
        var item = (ListViewItem)inbox.ContainerFromIndex(0);
        ((IInvokeProvider)new ListViewItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => !vm.Busy && vm.Selected != null);
        var summary = Required(vm.Selected).Summary;
        var discuss = (Button)page.FindName("DiscussButton");
        Invoke(discuss);
        await Until(() => OpenDialog(frame) != null);
        var dialog = OpenDialog(frame)!;
        Require(dialog.DefaultButton == ContentDialogButton.Close && dialog.PrimaryButtonText == "Open draft",
            "Discussion must require explicit confirmation.");
        await Shot(dialog, "discuss-review.png");
        dialog.Hide();
        await Until(() => !vm.Busy && OpenDialog(frame) == null);
        Require(ReferenceEquals(frame.Content, page) && vm.Selected != null, "Cancel must leave the insight open.");
        Invoke(discuss);
        await Until(() => OpenDialog(frame) != null);
        await Task.Delay(400);
        Invoke(Desc<Button>(OpenDialog(frame)).Single(button => button.Content as string == "Open draft"));
        await Until(() => frame.Content is ChatPage { IsLoaded: true } chat && chat.ChatViewModel.HasDiscussionDraft);
        var composer = (ChatPage)frame.Content;
        var draft = composer.ChatViewModel;
        var editor = (TextBox)composer.FindName("InputTextBox");
        var quoted = System.Text.Json.JsonSerializer.Serialize(summary, DraftText);
        await Until(() => editor.Text.Contains(quoted, StringComparison.Ordinal));
        Require(draft.CurrentConversation.Id == null && !(draft.CurrentConversation.Fresh ?? true) && draft.Messages.Count == 0,
            "Draft should be unsent and separate from existing chats.");
        await Shot(composer, "discuss-unsent-draft.png");
        Required(App.MainWindow).AppWindow.Resize(new(1100, 740));
        await Shot(composer, "discuss-wide-draft.png");
        editor.Text = "Edited locally";
        await Until(() => draft.UserInput == "Edited locally");
        Invoke((Button)composer.FindName("CancelDiscussion"));
        await Until(() => frame.Content is InsightsPage { IsLoaded: true, DataContext: InsightsViewModel { Busy: false, Selected: not null, Tab: InsightTab.CatchUp } });
        await Shot((InsightsPage)frame.Content, "discussion-return.png");
        Require(draft.CurrentConversation.Id == null && draft.Messages.Count == 0, "Cancel unexpectedly created a chat.");
        Trace("Cancelled a discussion, opened and edited an unsent draft, then returned to Insights without creating a chat.");
    }

    private async Task VerifyReviewEventAsync(InsightsPage page, InsightsViewModel vm, InsightsClient client)
    {
        var session = ServiceHost.Services.GetRequiredService<IUserSessionService>();
        var updates = (IInsightUpdates)ServiceHost.Services.GetRequiredService<INotificationService>();
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(InsightChange change)
        {
            if (change == InsightChange.Review)
                received.TrySetResult();
        }

        await session.EnsureStartedAsync();
        try
        {
            await Until(() => session.ConnectionState == UserSessionConnectionState.Open);
            await Task.Delay(1500);
            await Until(() => !vm.Busy && vm.CanAcknowledge);
            var reviewed = vm.Rows[0].Data;
            updates.InsightsChanged += Changed;
            Invoke((Button)page.FindName("MarkReviewed"));
            await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Until(() => !vm.Busy && vm.Rows.All(row => row.Data.Id != reviewed.Id));
            var current = await client.GetAsync(reviewed.Id);
            Require(current.Read == reviewed.Read && current.State == "active", "Review changed the inbox item.");
            await Shot(page, "reviewed.png");
            Trace("Acknowledged the batch, received the native review hint and verified unchanged read status.");
        }
        finally
        {
            updates.InsightsChanged -= Changed;
            await session.StopAsync();
        }
    }
}
