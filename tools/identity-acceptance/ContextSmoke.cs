#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.ViewModels.Activity;
using GaiaDesktop.Shared.ViewModels.Dialogs;
using GaiaDesktop.Shared.ViewModels.Insights;
using GaiaDesktop.WinUI.Views.Dialogs;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private static void ConfigureContext(IServiceCollection services, Access access)
    {
        services.AddSingleton<GaiaDesktop.Shared.Services.Models.IModelManagerService>(new ContextModels());
        var server = new ContextServer();
        var transport = new HttpClient(server);
        services.AddSingleton(server);
        services.AddSingleton(new Gaia.Sdk.Projects.ProjectsClient(transport, access, access, access));
        services.AddSingleton<Gaia.Sdk.Assistants.IAssistantsClient>(
            new Gaia.Sdk.Assistants.AssistantsClient(transport, access, access, access));
        services.AddSingleton<Gaia.Sdk.Memories.IMemoriesClient>(
            new Gaia.Sdk.Memories.MemoriesClient(transport, access, access, access));
        var insights = new InsightsClient(transport, access, access, access);
        var activity = new ActivityClient(transport, access, access, access);
        services.AddTransient(_ => new InsightsViewModel(insights, access, access));
        services.AddTransient(_ => new ActivityViewModel(activity, access, access));
    }

    private sealed class ContextModels : GaiaDesktop.Shared.Services.Models.IModelManagerService
    {
        public string DefaultModel => "Local model";

        public Task RefreshDynamicModelsAsync() => Task.CompletedTask;

        public Task<List<string>> FetchModelsFromApi() => Task.FromResult(new List<string> { DefaultModel });

        public Task<List<string>> FetchImageModelsFromApi() => Task.FromResult(new List<string>());

        public bool SupportsInput(string modelId, string modality) => false;

        public Gaia.Sdk.Contracts.Models.Model.ModelInfo? FindModel(string modelId) => null;
    }

    private sealed class ContextServer : HttpMessageHandler
    {
        private const string ReviewTitle = "Review SDK changes";

        public int Reads { get; private set; }

        public int Writes { get; private set; }

        private const string Step = "sync demo/framework 0123456789abcdef0123456789abcdef01234567 main";
        public const string Check = "build demo/framework 0123456789abcdef0123456789abcdef01234567 SDK compatibility";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            var goal = "aaaabbbb-1111-4222-8333-000000000000";
            var other = "aaaabbbb-1111-4222-8333-111111111111";
            var path = request.RequestUri!.AbsolutePath;
            DateTimeOffset? target = null;
            Require(request.RequestUri.IsLoopback, "Expected an isolated request.");
            if (request.Method != HttpMethod.Get)
            {
                if (request.Method != HttpMethod.Post ||
                    path is not ("/api/v1/me/insights/planning/next" or "/api/v1/me/insights/planning/scenario" or "/api/v1/me/delegations/advice"))
                {
                    Writes++;
                    throw new InvalidOperationException("Unexpected state change.");
                }

                Reads++;
                var data = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
                Require(data.GetProperty("revision").GetInt32() == 4, "Wrong preview revision.");
                if (path.EndsWith("/advice", StringComparison.Ordinal))
                    Require(data.GetProperty("planId").GetString() == goal &&
                        data.GetProperty("steps")[0].GetString() == Step, "Wrong saved draft.");
                if (path.EndsWith("/next", StringComparison.Ordinal))
                    Require(data.GetProperty("goalId").GetString() == goal && data.GetProperty("availableMinutes").GetInt32() == 20,
                        "Wrong focus goal or time budget.");
                if (path.EndsWith("/scenario", StringComparison.Ordinal))
                {
                    target = data.GetProperty("scenario").GetProperty("targetAt").GetDateTimeOffset();
                    Require(data.GetProperty("scenario").GetProperty("type").GetString() == "target" &&
                        data.GetProperty("goalId").GetString() == goal, "Wrong target scenario.");
                }
            }

            var outlook = new InsightOutlook("on_track", "The review fits before the release window.",
                now.AddHours(4), now.AddMinutes(60), (InsightPlannedMilestone[])[new(ReviewTitle, 12, now, now.AddMinutes(12))],
                (string[])["The build passed."], [], "Review the SDK compatibility report.", []);
            object value = path switch
            {
                "/api/v1/assistants" => new { assistants = Array.Empty<object>() },
                "/api/v1/projects" => Array.Empty<object>(),
                "/api/v1/memories/chat-default" => new { fresh = true, workUpdatesSupported = true },
                "/api/v1/me/insights/status" => new InsightStatus(true, false, true, null, true, true, now)
                    { ReviewEnabled = true, ContinuityEnabled = true },
                "/api/v1/me/insights/preferences" => new InsightPreferences
                    { Enabled = true, Personalize = true, Sources = ["project:release"], Categories = ["commitment"], TimeZone = "America/New_York" },
                "/api/v1/me/insights/sources" => new { sources = new InsightSource[] { new("project:release", "Release", "project", "") } },
                "/api/v1/me/insights" => new InsightPage([], null),
                "/api/v1/me/insights/continuity" => new InsightContinuity(4, true, true, false, false,
                    (InsightGoal[])[new(goal, ReleaseChatTitle, "active", (InsightMilestone[])[new(ReviewTitle, false, "") { Minutes = 12 }, new("pr demo/framework#2", false, "")], []),
                        new(other, "Downstream testing", "active", (InsightMilestone[])[new("Review downstream results", false, "")], []),
                        new("aaaabbbb-1111-4222-8333-999999999999",
                            "Review the release checklist and compatibility notes for each supported desktop and mobile operating system before publication",
                            "active", (InsightMilestone[])[new("Review notes", false, "")], [])],
                    [], [], [])
                    {
                        ContextualPlanning = true,
                        Situations = (InsightSituation[])[new(goal, ReleaseChatTitle, "One milestone remains.", now, [], []) { Outlook = outlook }]
                    },
                "/api/v1/me/insights/planning/next" => new InsightNextAction(4, now, 19, "recommended",
                    new(ReleaseChatTitle, 12, "owner", "The review unblocks the Framework release.", goal, Step: ReviewTitle),
                    (string[])["Calendar coverage ends after your next meeting."]),
                "/api/v1/me/insights/planning/scenario" => new InsightComparison(4, now,
                    "Move the Framework release to tomorrow.", outlook, outlook with
                    {
                        Summary = "The release would still fit, with less time for downstream testing.",
                        TargetAt = target,
                        Risks = (string[])["The downstream test window shrinks to three hours."]
                    }, (InsightAffectedGoal[])[new(other, "Downstream testing", "on_track", "at_risk")], (string[])["No calendar time is reserved."]),
                "/api/v1/me/delegations/capabilities" => new DelegationCapabilities(true, "observe", false, 16),
                "/api/v1/me/activity" => new ActivityFeed([], null, now, 0, 0, []),
                "/api/v1/me/activity/continuity" => new ActivityContinuity(4, now, [], 0, [], "inbox", true,
                    [], (ActivityRoutine[])[new(other, "Release checklist", (string[])[ReviewTitle], 4) { Version = 1 }], [], [],
                    Plan: new(goal, ReleaseChatTitle,
                        (string[])[Step], [], [], [], "track"))
                    { ContextualAdvice = true, Planning = new(true, false, true, 1, 1) },
                "/api/v1/me/delegations/advice" => new ActivityAdviceResult(4,
                    new("aaaabbbb-1111-4222-8333-222222222222", "Verify SDK compatibility", "Three comparable releases included this check.",
                        (ActivityAdviceExample[])[new(other, "Previous release with a compatibility review of all supported desktop and mobile operating systems")], Check)),
                _ => throw new InvalidOperationException("Unexpected route " + path)
            };
            return new() { Content = JsonContent.Create(value) };
        }
    }

    private static async Task RefreshPlanningAsync(InsightsPage page, InsightsViewModel vm, InsightContinuityView pane)
    {
        var original = vm.Continuity?.Planning ?? throw new InvalidOperationException("Planning is unavailable.");
        var heading = original.Next?.Title ?? original.Comparison?.Title ??
            throw new InvalidOperationException("No preview to refresh.");
        var title = (TextBlock)pane.FindName(original.HasNext ? "NextTitle" : "ComparisonTitle");
        for (var refresh = 0; refresh < 3; refresh++)
        {
            var previous = vm.Continuity;
            Invoke((Button)page.FindName("ReloadButton"));
            await Until(() => !vm.Busy && vm.Continuity != previous);
            var current = vm.Continuity?.Planning;
            Require(current?.HasNext == original.HasNext && current.HasComparison == original.HasComparison,
                "Refresh lost the unsaved planning preview.");
            await Until(() => title.ActualHeight > 0 && title.Text == heading);
        }

        Trace($"Refreshed {title.Name} three times with its original preview visible.");
    }

    private static async Task ChangePlanningScopeAsync(InsightsPage page, InsightsViewModel vm)
    {
        var project = (ComboBox)page.FindName("Project");
        project.SelectedIndex = 1;
        await Until(() => !vm.Busy && vm.Scope.ProjectId == "release");
        Require(vm.Continuity?.Planning is { HasResult: false }, "Personal preview survived a project change.");
        project.SelectedIndex = 0;
        await Until(() => !vm.Busy && vm.Scope.ProjectId == null);
        Require(vm.Continuity?.Planning is { HasResult: false }, "Returning to Personal restored a stale preview.");
        Trace("Changing projects cleared the preview even with matching goals and revision.");
    }

    private async Task VerifyContextAsync(INavigationService navigation, Access access, bool synthetic)
    {
        var frame = new Frame();
        navigation.MainFrame = frame;
        var surface = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" RequestedTheme="Dark" Background="{ThemeResource SolidBackgroundFillColorBaseBrush}" />
            """);
        surface.Children.Add(frame);
        var window = new Window { Content = surface, Title = "GAIA isolated planning acceptance" };
        typeof(App).GetProperty(nameof(MainWindow))!.SetValue(null, window);
        window.AppWindow.MoveAndResize(new(-3500, 40, 1280, 940));
        window.Activate();
        var server = synthetic ? ServiceHost.Services.GetRequiredService<ContextServer>() : null;
        using var transport = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        var insights = new InsightsClient(transport, access, access, access);
        var baseline = synthetic ? null : await insights.GetContinuityAsync();
        frame.Navigate(typeof(InsightsPage));
        await Until(() => frame.Content is InsightsPage { IsLoaded: true });
        var page = (InsightsPage)frame.Content;
        var vm = (InsightsViewModel)page.DataContext;
        await Until(() => !vm.Busy && vm.CanUseContinuity);
        var pane = await OpenContinuityAsync(page, vm);
        Require(server == null || server.Reads == 0, "Loading Insights triggered a planning request.");
        Require(vm.Continuity?.Planning != null, "Contextual planning must be enabled.");

        Trace("Opened Goals & learning with no automatic evaluation.");
        Invoke(PlanningButton(pane, "What can I get done?"));
        var next = await WaitForPlanningPromptAsync(frame, "What can I get done?");
        if (synthetic)
        {
            var focus = (ComboBox)((InsightPlanningForm)next.Content).FindName("FocusGoal");
            Require(focus.Items.Count == 4 && focus.SelectedIndex == 0, "All work must be the default.");
            var budget = (NumberBox)((InsightPlanningForm)next.Content).FindName("Minutes");
            window.AppWindow.Resize(new(420, 810));
            focus.SelectedIndex = 3;
            await Shot(next, "long-focus.png");
            budget.Text = "not a number";
            Invoke(PlanningButton(next, "Find a step"));
            await Until(() => ((TextBlock)((InsightPlanningForm)next.Content).FindName("Error")).Visibility == Visibility.Visible);
            Require(server?.Reads == 0, "Invalid text submitted a previous budget.");
            await Shot(next, "invalid-minutes.png");
            budget.Text = "20";
            focus.SelectedIndex = 1;
            window.AppWindow.Resize(new(1280, 940));
            Require(((InsightPlanningForm)next.Content).Validate(DateTimeOffset.UtcNow), "Corrected budget still invalid.");
            await Shot(next, "focused-time.png");
        }

        Require(next.DefaultButton == ContentDialogButton.Primary, "The time preview needs a keyboard default.");
        Invoke(PlanningButton(next, "Find a step"));
        await Until(() => !vm.Busy && (vm.Continuity?.Planning?.HasNext ?? false));
        if (synthetic)
            Require(vm.Continuity?.Planning?.Next is { Focus: "Framework release", Title: "Review SDK changes" },
                "The step must be the heading, with its goal shown once.");

        await RefreshPlanningAsync(page, vm, pane);
        await Shot(surface, "time-fit.png");
        Trace(synthetic ? "Requested 20 minutes and displayed a 12-minute action inside 19 minutes." :
            "Received and displayed a server decision for a 20-minute window.");
        if (synthetic)
        {
            window.AppWindow.Resize(new(425, 910));
            surface.RequestedTheme = ElementTheme.Light;
            await Shot(surface, "time-fit-narrow.png");
            window.AppWindow.Resize(new(1280, 940));
            surface.RequestedTheme = ElementTheme.Dark;
            await Task.Delay(300);
            await ChangePlanningScopeAsync(page, vm);
        }

        await VerifyComparisonAsync(frame, window, surface, page, vm, pane, synthetic);
        if (server == null)
        {
            var after = await insights.GetContinuityAsync();
            Require(baseline?.Revision == after.Revision &&
                JsonSerializer.Serialize(baseline.Goals) == JsonSerializer.Serialize(after.Goals),
                "A read-only forecast changed the owner's goals.");
            var memory = new Gaia.Sdk.Memories.MemoriesClient(transport, access, access, access);
            Require((await memory.GetChatDefaultAsync()).WorkUpdatesSupported ?? false, "Missing work update control.");
            Trace("Verified unchanged goal data and revision, and the chat policy capability.");
            return;
        }

        await VerifyUnsavedDraftAsync(frame, window, surface, server);

        await VerifyWorkUpdateChoicesAsync(frame, window, surface, server);
    }

    private async Task VerifyWorkUpdateChoicesAsync(Frame frame, Window window, Grid surface, ContextServer server)
    {
        var edit = ActivatorUtilities.CreateInstance<EditChatDialogViewModel>(this.ServiceHost.Services);
        edit.CurrentChat = new() { Id = "fixture", Title = "Movies", Fresh = false, WorkUpdates = "inherit" };
        var settings = new EditChatDialog { XamlRoot = frame.XamlRoot, RequestedTheme = surface.ActualTheme, DataContext = edit };
        var open = settings.ShowAsync();
        await Until(() => settings.IsLoaded && Desc<ComboBox>(settings).Any(box => box.Header as string == "Work updates"));
        var work = Desc<ComboBox>(settings).Single(box => box.Header as string == "Work updates");
        work.SelectedIndex = 1;
        await Until(() => edit.CurrentChat.WorkUpdates == "on_request");
        await Shot(settings, "quiet-chat.png");
        settings.RequestedTheme = ElementTheme.Dark;
        window.AppWindow.Resize(new(435, 935));
        await Shot(settings, "quiet-chat-narrow.png");
        edit.Fresh = true;
        await Until(() => !work.IsEnabled);
        await Shot(settings, "fresh-chat.png");
        settings.Hide();
        await open;
        Trace("Only when I ask preserved memory and Fresh disabled the setting.");

        var create = new NewChatDialog { XamlRoot = frame.XamlRoot, RequestedTheme = ElementTheme.Light };
        var creating = create.ShowAsync();
        await Until(() => create.IsLoaded && create.ViewModel.SupportsWorkUpdates);
        var choices = Desc<ComboBox>(create).Single(box => box.Header as string == "Work updates");
        var memoryChoice = Desc<ComboBox>(create).Single(box => box.Header as string == "Memory");
        Require(!choices.IsEnabled && memoryChoice.SelectedIndex == 0, "Account Fresh default did not win.");
        await Until(() => Desc<TextBlock>(create).Any(text => text.Text.Contains("Fresh chats by default")));
        memoryChoice.StartBringIntoView();
        await Shot(create, "new-chat-default.png");
        memoryChoice.SelectedIndex = 2;
        await Until(() => choices.IsEnabled && Desc<TextBlock>(create).Any(text => text.Text.Contains("keeps your memory settings")));
        choices.SelectedIndex = 1;
        await Until(() => create.ViewModel.WorkUpdatesIndex == 1);
        await Shot(create, "new-chat-quiet.png");
        memoryChoice.SelectedIndex = 1;
        await Until(() => !choices.IsEnabled && Desc<TextBlock>(create).Any(text => text.Text.Contains("Fresh chats skip")));
        await Shot(create, "new-chat-fresh.png");
        create.Hide();
        await creating;
        Require(server.Writes == 0, "Chat previews should never create a conversation.");
        Trace("New chat honored inherited Fresh, explicit memory and explicit Fresh without creating a conversation.");
    }

    private static Button PlanningButton(DependencyObject root, string label) =>
        Desc<Button>(root).First(button => button.Content as string == label && button.IsLoaded && button.IsEnabled);

    private static async Task<ContentDialog> WaitForPlanningPromptAsync(Frame frame, string title)
    {
        await Until(() => OpenDialog(frame)?.Title as string == title);
        await Task.Delay(350);
        return OpenDialog(frame)!;
    }

    private static async Task VerifyComparisonAsync(Frame frame, Window window, Grid surface, InsightsPage page,
        InsightsViewModel vm, InsightContinuityView pane, bool synthetic)
    {
        bool CanExplore(Button button) => button.Content as string == "Explore a change" && button.IsLoaded &&
            button.IsEnabled && button.DataContext is InsightGoalCard { CanCompare: true } goal &&
            vm.Continuity is { } panel && panel.Goals.Any(current => ReferenceEquals(current, goal));

        await Until(() => Desc<Button>(pane).Any(CanExplore));
        var explore = Desc<Button>(pane).First(CanExplore);
        Require(AutomationProperties.GetName(explore).Contains(((InsightGoalCard)explore.DataContext).Title, StringComparison.Ordinal),
            "The Explore command needs an accessible goal name.");
        Invoke(explore);
        var comparison = await WaitForPlanningPromptAsync(frame, "Explore a change");
        Require(comparison.DefaultButton == ContentDialogButton.Primary, "The forecast preview needs a keyboard default.");
        var form = (InsightPlanningForm)comparison.Content;
        if (synthetic)
        {
            var mode = (ComboBox)form.FindName("Mode");
            Require(mode.Items.Count == 6, "Expected all six scenario types.");
            foreach (var name in new[] { "Step", "Other" })
            {
                mode.SelectedIndex = name == "Step" ? 4 : 5;
                var option = (ComboBox)form.FindName(name);
                await Until(() => option.Visibility == Visibility.Visible && option.ActualHeight > 0);
                option.SelectedIndex = 0;
                Require(form.Validate(DateTimeOffset.Now),
                    $"Invalid {name} selection. {((TextBlock)form.FindName("Error")).Text}");
                await Shot(comparison, name + "-selection.png");
            }

            mode.SelectedIndex = 0;
        }

        var continuity = vm.Continuity ?? throw new InvalidOperationException("Planning context is missing.");
        var tomorrow = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, continuity.PlanningZone ?? TimeZoneInfo.Utc).AddDays(1);
        // CalendarDatePicker displays device-local dates. The editor converts the day and
        // time the user sees to the selected planning zone when the user presses Compare.
        Desc<CalendarDatePicker>(form).First().Date = new DateTimeOffset(tomorrow.Date.AddHours(12));
        await Until(() => ((InsightPlanningEditor)form.DataContext).StartDate?.Date == tomorrow.Date);
        await Shot(comparison, "scenario-input.png");
        Invoke(PlanningButton(comparison, "Compare"));
        await Until(() => !vm.Busy && (vm.Continuity?.Planning?.HasComparison ?? false));
        Require(vm.Continuity?.Planning?.Comparison is { HasCurrent: true, HasProposed: true },
            "Both forecasts are expected for this fixture.");

        await RefreshPlanningAsync(page, vm, pane);
        await Shot(surface, "forecast-wide.png");
        var right = (StackPanel)pane.FindName("Hypothetical");
        Require(Grid.GetColumn(right) == 1 && right.ActualWidth > 260, "Wide forecasts should be side by side.");
        window.AppWindow.Resize(new(425, 975));
        surface.RequestedTheme = ElementTheme.Light;
        await Until(() => Grid.GetRow(right) == 1);
        await Shot(surface, "forecast-narrow.png");
        Trace("Compared forecasts side by side and stacked in light mode.");
        Invoke(PlanningButton(pane, "Close preview"));
        await Until(() => !(vm.Continuity?.Planning?.HasResult ?? true));
    }

    private static async Task VerifyUnsavedDraftAsync(Frame frame, Window window, Grid surface, ContextServer server)
    {
        window.AppWindow.Resize(new(1250, 980));
        frame.Navigate(typeof(ActivityPage));
        await Until(() => frame.Content is ActivityPage { IsLoaded: true });
        var activity = (ActivityPage)frame.Content;
        var view = (ActivityViewModel)activity.DataContext;
        await Until(() => !view.Busy && view.SupportsBriefing);
        ((SelectorBar)activity.FindName("Tabs")).SelectedItem = (SelectorBarItem)activity.FindName("BriefingTab");
        await Until(() => !view.Busy && ((ScrollViewer)activity.FindName("BriefingPane")).Visibility == Visibility.Visible);
        await Shot(surface, "briefing.png");
        await Until(() => Desc<Button>(activity).Any(button => button.Content as string == "Edit draft" && button.IsLoaded && button.IsEnabled));
        Invoke(PlanningButton(activity, "Edit draft"));
        var draft = await WaitForPlanningPromptAsync(frame, "Edit draft");
        Invoke(PlanningButton(draft, "Review past outcomes"));
        await Until(() => Desc<Button>(draft).Any(b => b.Content as string == "Add check to draft"));
        await Shot(draft, "draft-advice.png");
        var examples = Desc<Expander>(draft).Single(item => item.Header as string == "Supporting outcomes");
        examples.IsExpanded = true;
        await Shot(draft, "draft-evidence.png");
        examples.IsExpanded = false;
        draft.RequestedTheme = ElementTheme.Dark;
        await Shot(draft, "draft-advice-dark.png");
        window.AppWindow.Resize(new(425, 925));
        await Shot(draft, "draft-advice-narrow.png");
        window.AppWindow.Resize(new(1250, 980));
        await Task.Delay(300);
        Invoke(PlanningButton(draft, "Add check to draft"));
        await Until(() => Desc<TextBox>(draft).Any(box => box.Text.Contains(ContextServer.Check, StringComparison.Ordinal)));
        await Shot(draft, "draft-added.png");
        draft.Hide();
        await Until(() => OpenDialog(frame) == null);
        Require(server.Reads == 3 && server.Writes == 0, "Unexpected request count or mutation.");
        Trace("Added an SDK check to the unsaved draft. No mutation or approval was sent.");
    }
}
