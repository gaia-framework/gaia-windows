using System;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Activity;
using GaiaDesktop.Shared.ViewModels.Activity;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ActivityPage
{
    private const string AuthorizeAction = "authorize";
    private const string ReleaseAction = "release";
    private const string SelectedScope = "selected";

    private static TextBlock Note(string text, bool strong = false) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
        IsTextSelectionEnabled = true
    };

    private sealed record SecondaryAction(string Label, Action Invoke);

    private async Task<bool> ShowAsync(string title, FrameworkElement content, string primary = "",
        string close = "Close", Func<bool>? validate = null, SecondaryAction? secondary = null,
        bool defaultToClose = false)
    {
        if (disposed || !vm.Current || dialog != null || XamlRoot == null)
            return false;

        dialog = new ContentDialog
        {
            Title = title,
            XamlRoot = XamlRoot,
            PrimaryButtonText = primary,
            CloseButtonText = close,
            SecondaryButtonText = secondary?.Label ?? "",
            DefaultButton = (defaultToClose, validate) switch
            {
                (true, _) => ContentDialogButton.Close,
                (_, null) => ContentDialogButton.None,
                _ => ContentDialogButton.Primary
            },
            RequestedTheme = ActualTheme,
            Content = new ScrollViewer
            {
                MaxHeight = Math.Max(140, XamlRoot.Size.Height - 240),
                Padding = new Thickness(0, 0, 16, 0),
                Content = content
            }
        };
        if (validate != null)
            dialog.PrimaryButtonClick += (_, args) => args.Cancel = !validate();

        try
        {
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Secondary && !disposed && vm.Current)
                secondary?.Invoke();

            return result == ContentDialogResult.Primary && !disposed && vm.Current;
        }
        finally
        {
            dialog = null;
        }
    }

    private async void Delegate(object sender, RoutedEventArgs args) => await ComposeAsync();

    private async void Freeze(object sender, RoutedEventArgs args)
    {
        if (!vm.CanFreeze || vm.Capabilities is not { } reviewed)
            return;

        var warning = reviewed.Frozen
            ? "Allow new changes to be approved for this account again. Each change still needs your review."
            : "Block new approvals on every device and revoke pending reminder and release permissions. Monitoring and checks will continue. Already dispatched work may still finish.";
        if (await ShowAsync(vm.PolicyAction, Note(warning), vm.PolicyAction, CancelLabel, defaultToClose: true))
        {
            await vm.SetFrozenAsync(reviewed, token);
            Render();
            updates?.InvalidateActivity();
        }
    }

    private async Task ComposeAsync(ActivityDraft? initial = null)
    {
        if (!vm.CanDelegate || !vm.CanAct)
            return;

        var destination = origin == null ? vm.DraftDestination(showBriefing) : vm.Resolve(origin.ProjectId, origin.AssistantId);
        var draft = initial ?? vm.Draft ?? new ActivityDraft(origin?.Objective ?? "", string.Join(Environment.NewLine, origin?.Steps ?? []),
            "track", destination, null, origin?.GoalId, DestinationLocked: origin != null);
        origin = null;

        while (!disposed && vm.CanDelegate && vm.CanAct)
        {
            var edit = await EditAsync(draft);
            if (edit == null)
            {
                vm.DiscardDraft();
                return;
            }

            draft = edit.Value.Draft;
            if (edit.Value.Link is { } safeLink)
            {
                draft = await AddLinkAsync(draft, safeLink);
                continue;
            }

            await vm.ProposeAsync(draft, token);
            Render();
            if (vm.Proposal is not { } plan)
                return;

            if (!await ReviewProposalAsync(plan))
                return;
        }
    }

    private async Task<bool> ReviewProposalAsync(Assignment plan)
    {
        var action = plan.Permission is SelectedScope or ReleaseAction ? AuthorizeAction : "start";
        if (!plan.Actions.Contains(action) || !vm.Allows(plan, action))
        {
            await ShowAsync("Plan unavailable", Note(plan.Detail));
            return false;
        }

        var revise = false;
        var label = plan.Permission switch
        {
            SelectedScope => "Authorize once",
            ReleaseAction => "Authorize release",
            _ => "Start"
        };
        if (await ShowAsync("Review assignment", Review(plan), label, "Review later",
            secondary: plan.Actions.Contains("stop") ? new("Discard and edit", () => revise = true) : null,
            defaultToClose: true))
        {
            await SubmitAsync(plan, action);
            return false;
        }

        if (disposed || !vm.Current)
            return false;

        if (!revise)
        {
            vm.DiscardDraft();
            await vm.RefreshAsync(token, plan.SourceId);
            Render(true);
            return false;
        }

        await SubmitAsync(plan, "stop");
        return vm.Message.Length == 0;
    }

    private async Task<ActivityDraft> AddLinkAsync(ActivityDraft draft, string safeLink)
    {
        var selected = await vm.SelectLinkAsync(draft.Destination, safeLink, token);
        var reference = await PreviewAsync(selected);
        if (reference != null)
            draft = draft with
            {
                Steps = string.Join(Environment.NewLine, new[] { draft.Steps }.Concat(reference.Steps)),
                DestinationLocked = true
            };
        else if (vm.Message.Length > 0)
            await ShowAsync("Couldn’t add link", Note(vm.Message));

        return draft;
    }

    private async Task<(ActivityDraft Draft, string? Link)?> EditAsync(ActivityDraft draft)
    {
        var objective = new TextBox
        {
            Header = "What should GAIA achieve?",
            PlaceholderText = "Track the Framework release",
            Text = draft.Objective,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 110
        };
        var destination = new ComboBox
        {
            Header = "Destination",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = vm.Destinations.Append(draft.Destination).Distinct().ToArray(),
            DisplayMemberPath = nameof(ActivityDestination.Label),
            SelectedItem = draft.Destination,
            IsEnabled = draft.GoalId == null && !draft.DestinationLocked
        };
        string[] Available() => AvailablePermissions(draft, destination);

        var choices = Available();
        var permission = new ComboBox
        {
            Header = "Permission",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = choices.Select(ActivityRow.PermissionLabel).ToArray(),
            SelectedIndex = Math.Max(0, choices.ToList().IndexOf(draft.Permission))
        };
        var explanation = Note("");
        void Explain()
        {
            ExplainPermission(explanation, choices.ElementAtOrDefault(permission.SelectedIndex));
        }

        Explain();
        permission.SelectionChanged += (_, _) => Explain();
        destination.SelectionChanged += (_, _) =>
        {
            var previous = choices.ElementAtOrDefault(permission.SelectedIndex);
            choices = Available();
            permission.ItemsSource = choices.Select(ActivityRow.PermissionLabel).ToArray();
            permission.SelectedIndex = Math.Max(0, Array.IndexOf(choices, previous));
            Explain();
        };

        var steps = new TextBox
        {
            Header = "Steps or references · one per line",
            Text = draft.Steps,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 86,
            MaxHeight = 180,
            PlaceholderText = "pr owner/repo#123\nCheck the release notes"
        };
        int?[] days = [null, 1, 7, 14, 30, 90];
        var expiry = new ComboBox
        {
            Header = "Expiration",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[] { "Server default", "1 day", "7 days", "14 days", "30 days", "90 days" },
            SelectedIndex = Math.Max(0, Array.IndexOf(days, draft.Days))
        };
        var examples = new Expander
        {
            Header = "Supported references",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = Note("pr owner/repo#123\nrelease owner/repo v1.2.3\nnpm @scope/package@1.2.3\n" +
                "artifact name@1.2.3 sha512-... · use the full integrity value to verify the npm tarball\n" +
                "consumer owner/repo @scope/package@1.2.3\nlock owner/repo @scope/package@1.2.3\n" +
                "asset owner/repo v1.2.3 filename\nchecks owner/repo#123 <commit SHA> <check name>\n" +
                $"wait {ExampleAt(1)}\nworkspace <run ID> · recorded tests\n\n" +
                "Release checks · use full 40-character commit IDs\n" +
                "ready owner/repo#42 HEAD_SHA BASE_SHA\nmerged owner/repo#42 HEAD_SHA main MERGE_SHA\n" +
                "published owner/repo v1.2.3 SHA\nsync owner/repo SHA develop\nbuild owner/repo SHA Build\n" +
                "provenance owner/repo @org/name@1.2.3 latest SHA · check public npm provenance\n" +
                "dependency owner/repo SHA packages/app package@1.2.3\n" +
                "patch owner/repo SHA package@1.2.3 · prepare privately\n" +
                (vm.Capabilities?.ResolverAvailable == true
                    ? "patch owner/repo SHA packages/app @org/name@1.2.3 other@2.0.0\n\n"
                    : "This server can prepare one root npm dependency with no dependencies of its own.\n\n") +
                "Use earlier step numbers to link checks. For example, after 1,2: npm package@1.2.3\n" +
                "Run a check independently with after none: npm package@1.2.3" +
                ActionHints() +
                "\n\nUse plain text for a step you’ll confirm yourself.")
        };
        var link = new TextBox
        {
            Header = "GitHub link · optional",
            PlaceholderText = "Paste a pull request or release URL",
            MaxLength = 2048,
            IsSpellCheckEnabled = false,
            Visibility = Show(vm.CanClaim)
        };
        var error = Note("");
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Note(DraftIntroduction(draft)));
        panel.Children.Add(objective);
        panel.Children.Add(destination);
        panel.Children.Add(permission);
        panel.Children.Add(explanation);
        panel.Children.Add(steps);
        using var picker = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(token);
        var appointment = AppointmentPicker(destination, steps, picker.Token);
        var releaseActions = ReleaseHelp();
        var draftPullRequest = DraftPullRequest(steps);
        var readBuilder = StepBuilder(steps, vm.Capabilities!, false);
        var writeBuilder = StepBuilder(steps, vm.Capabilities!, true);
        var budget = ChangeBudget(draft, out var limit);
        void ShowOptions()
        {
            var selected = choices.ElementAtOrDefault(permission.SelectedIndex);
            steps.PlaceholderText = selected == ReleaseAction
                ? "Choose a format from Available release actions"
                : "pr owner/repo#123\nCheck the release notes";
            appointment.Visibility = Show(selected != ReleaseAction &&
                destination.SelectedItem is ActivityDestination { ProjectId: null, AssistantId: null });
            var hasChanges = selected is "review" or ReleaseAction;
            releaseActions.Visibility = Show(hasChanges && releaseActions.Content != null);
            readBuilder.Visibility = Show(!hasChanges && selected != SelectedScope);
            writeBuilder.Visibility = Show(hasChanges);
            budget.Visibility = Show(hasChanges || selected == SelectedScope);
            draftPullRequest.Visibility = Show(hasChanges && vm.Capabilities is { Drafts: true, MaxSteps: >= 2 } &&
                ActivityDraft.DraftTarget(steps.Text) != null);
        }

        permission.SelectionChanged += (_, _) => ShowOptions();
        destination.SelectionChanged += (_, _) => ShowOptions();
        steps.TextChanged += (_, _) => ShowOptions();
        ShowOptions();
        panel.Children.Add(draftPullRequest);
        panel.Children.Add(readBuilder);
        panel.Children.Add(writeBuilder);
        panel.Children.Add(budget);
        panel.Children.Add(appointment);
        panel.Children.Add(releaseActions);
        panel.Children.Add(link);
        panel.Children.Add(examples);
        panel.Children.Add(expiry);
        panel.Children.Add(error);

        ActivityDraft? ReadDraft()
        {
            if (permission.SelectedIndex < 0 || expiry.SelectedIndex < 0 || destination.SelectedItem is not ActivityDestination selected)
                return null;

            return draft with
            {
                Objective = objective.Text, Steps = steps.Text, Permission = choices[permission.SelectedIndex],
                Destination = selected, Days = days[expiry.SelectedIndex],
                ChangeLimit = SelectedBudget(budget, limit)
            };
        }

        bool Valid()
        {
            return ValidateDraft(ReadDraft(), link, error);
        }

        var accepted = await ShowAsync("Delegate", panel, "Review plan", CancelLabel, Valid);
        await picker.CancelAsync();
        if (!accepted || ReadDraft() is not { } next)
            return null;

        var safeLink = ActivityClient.CanonicalGitHubLink(link.Text);
        link.Text = "";
        return (next, safeLink);
    }

    private static string DraftIntroduction(ActivityDraft draft)
    {
        return draft switch
        {
            { Replaces: not null } => "Starting this revision will stop the paused plan and check each step again.",
            { GoalId: not null } => "This assignment links to your selected goal. Review the remaining steps before starting.",
            _ => "Review the objective and steps. No chat history is included."
        };
    }

    private static int? SelectedBudget(FrameworkElement budget, ComboBox limit)
    {
        return budget.Visibility == Visibility.Visible && limit.SelectedIndex > 0 ? limit.SelectedIndex - 1 : null;
    }

    private bool ValidateDraft(ActivityDraft? draft, TextBox link, TextBlock error)
    {
        if (draft is not { } next)
            return false;

        error.Text = next.Validate(vm.Capabilities);
        if (!string.IsNullOrWhiteSpace(link.Text) && ActivityClient.CanonicalGitHubLink(link.Text) == null)
            error.Text = "Choose a github.com pull request or release URL.";
        if (error.Text.Length > 0)
            error.StartBringIntoView();

        return error.Text.Length == 0;
    }

    private static void ExplainPermission(TextBlock explanation, string? selected)
    {
        explanation.Text = selected switch
        {
            "prepare" => "Prepare a private report or dependency diff without publishing changes.",
            "review" => "Ask you to approve each supported change before it runs.",
            SelectedScope => "End with one remind step. After authorization, GAIA can schedule it when all checks pass. No other changes are allowed.",
            ReleaseAction => "Review the plan once. Include at least one GitHub action and use automatic checks only. GAIA can run each listed action once.",
            _ => "Check progress without making changes."
        };
        if (selected is "prepare" or "review" or ReleaseAction)
            explanation.Text += " Patches pin direct dependency ranges to exact versions and may query the public npm registry.";
    }

    private string[] AvailablePermissions(ActivityDraft draft, ComboBox destination)
    {
        return ActivityDraft.Permissions(vm.Capabilities)
            .Where(p => p switch
            {
                SelectedScope => draft.Replaces == null &&
                    destination.SelectedItem is ActivityDestination { ProjectId: null, AssistantId: null },
                ReleaseAction => draft.Replaces == null,
                _ => true
            })
            .ToArray();
    }

    private static string ExampleAt(int hours) =>
        DateTime.UtcNow.AddHours(hours).ToString("yyyy-MM-dd'T'HH:mm:00'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static Expander DraftPullRequest(TextBox steps)
    {
        var content = new StackPanel { Spacing = 8 };
        var destination = new TextBox
        {
            Header = "Target branch", PlaceholderText = "develop", MaxLength = 91, IsSpellCheckEnabled = false
        };
        var add = new Button { Content = "Add draft PR step", IsEnabled = false };
        var preview = Note("");
        content.Children.Add(Note("Propose a draft from the new patch branch. You can edit both steps before reviewing the plan."));
        content.Children.Add(destination);
        content.Children.Add(preview);
        content.Children.Add(add);

        void Update()
        {
            var source = ActivityDraft.DraftTarget(steps.Text);
            var target = destination.Text.Trim();
            add.IsEnabled = source != null && ActivityDraft.ValidBase(source, target);
            if (add.IsEnabled)
                preview.Text = $"{source} {target}";
            else if (target.Length == 0)
                preview.Text = "";
            else
                preview.Text = "Enter a different, valid branch name.";
        }

        destination.TextChanged += (_, _) => Update();
        steps.TextChanged += (_, _) => Update();
        add.Click += (_, _) =>
        {
            Update();
            if (add.IsEnabled)
                steps.Text = steps.Text.Trim() + Environment.NewLine + preview.Text;
        };
        return new Expander
        {
            Header = "Add a draft pull request",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = content
        };
    }

    private Expander ReleaseHelp()
    {
        var expander = new Expander
        {
            Header = "Available release actions",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        if (vm.Capabilities is not { } policy)
            return expander;

        var content = new StackPanel { Spacing = 10 };
        foreach (var action in ReleaseOperation.Known.Where(action => action.Allowed(policy)))
        {
            content.Children.Add(Note(action.Title, true));
            content.Children.Add(Note(action.Effect));
            content.Children.Add(Note($"{action.Verb} {action.Target}"));
        }

        if (content.Children.Count > 0)
            expander.Content = content;

        return expander;
    }

    private string ActionHints()
    {
        if (vm.Capabilities is not { Mode: "execute", Frozen: false } policy)
            return "";

        if (!policy.Workflows && !policy.Reminders)
            return "";

        return "\n\nWith Ask before changes" +
            (policy.Workflows ? "\nworkflow <ID> · published workflow" : "") +
            (policy.Reminders ? $"\nremind {ExampleAt(2)} Review notes" : "");
    }

    private StackPanel Review(Assignment plan, bool singleStep = false)
    {
        var row = new ActivityRow(plan, vm.Resolve(plan.ProjectId, plan.AssistantId).Label);
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Note(plan.Objective, true));
        panel.Children.Add(Note(row.Destination));
        panel.Children.Add(Note(row.Terms));
        if (plan.Permission == SelectedScope && plan.Status == "proposed")
            panel.Children.Add(Note(ActivityDecision.For(AuthorizeAction)!.Warning!, true));
        if (plan.Permission == ReleaseAction && plan.Status == "proposed")
            panel.Children.Add(Note(ReleaseOperation.Warning, true));
        if (plan.Replaces is { } prior)
            panel.Children.Add(Note($"Replaces paused revision {prior.Revision}. Starting stops the previous assignment.", true));
        if (!singleStep)
            panel.Children.Add(Note(plan.Detail));

        foreach (var step in row.Evidence)
        {
            if (singleStep && step.Step.Status is "confirmed" or "verified")
                continue;

            panel.Children.Add(ReviewCard(step, singleStep));

            if (singleStep)
                break;
        }

        return panel;
    }

    private Border ReviewCard(ActivityEvidence step, bool singleStep)
    {
        var content = new StackPanel { Spacing = 6 };
        content.Children.Add(Note(step.Title, true));
        if (step.Dependencies.Length > 0)
            content.Children.Add(Note(step.Dependencies));

        if (!singleStep)
            content.Children.Add(Note(step.Evidence));

        if (step.Operation is { } operation)
            content.Children.Add(Note(operation.Effect));

        if (step.Target.Length > 0)
        {
            var target = Note(step.Target);
            target.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas");
            content.Children.Add(target);
        }

        if (!string.IsNullOrWhiteSpace(step.Step.Detail))
            content.Children.Add(Note(step.Step.Detail));

        if (step.HasPatch)
            content.Children.Add(PatchDetails(step.Step.Patch!));

        return new Border { Style = (Style)Resources["Card"], Child = content };
    }

    private async void Decide(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ActivityDecision choice } ||
            vm.Selected?.Assignment is not { } reviewed || !vm.CanAct)
            return;

        if (choice.Warning != null)
        {
            var panel = Review(reviewed, choice.Command is "confirm" or "approve" or "reject");
            if (choice.Command != AuthorizeAction)
                panel.Children.Insert(0, Note(choice.Warning, true));
            var confirm = choice.Command switch
            {
                AuthorizeAction when reviewed.Permission == ReleaseAction => "Authorize release",
                "approve" => "Approve this change",
                _ => choice.Label
            };
            if (!await ShowAsync(choice.Label, panel, confirm, CancelLabel, defaultToClose: true))
                return;
        }

        await SubmitAsync(reviewed, choice.Command);
    }

    private async Task SubmitAsync(Assignment plan, string command)
    {
        await vm.DecideAsync(plan, command, token);
        if (!disposed && vm.Current)
        {
            Render(true);
            if (vm.Message.Length == 0)
                updates?.InvalidateActivity();
        }
    }

    private async void Claim(object sender, RoutedEventArgs args)
    {
        var input = new TextBox { Header = "One-time code", MaxLength = 256, IsSpellCheckEnabled = false };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Note("Open an assignment from another device signed into this account. No approvals are transferred."));
        panel.Children.Add(input);
        if (await ShowAsync("Continue here", panel, "Open assignment", CancelLabel,
            () => !string.IsNullOrWhiteSpace(input.Text)))
        {
            await vm.ClaimAsync(input.Text, token);
            Render(true);
        }

        input.Text = "";
    }

    private async void Share(object sender, RoutedEventArgs args)
    {
        if (vm.Selected?.Assignment is not { } current || !vm.CanShare)
            return;

        await vm.ShareAsync(current, token);
        Render();
        if (disposed || vm.Handoff is not { } invite)
            return;

        var code = Note(invite.Code, true);
        code.FontSize = 22;
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Note("On your other device, open Activity and choose Continue with a code. Use the same account."));
        panel.Children.Add(code);
        panel.Children.Add(Note($"Valid once until {invite.ExpiresAt.LocalDateTime:T}. No approvals are transferred."));
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timeout.Tick += (_, _) =>
        {
            if (vm.Now >= invite.ExpiresAt)
            {
                code.Text = "Code expired";
                timeout.Stop();
            }
        };

        timeout.Start();
        try
        {
            await ShowAsync("Continue on another device", panel, close: "Close and revoke");
        }
        finally
        {
            timeout.Stop();
            code.Text = "";
        }

        if (!disposed)
            await vm.RevokeAsync(token);
    }
}
