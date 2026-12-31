using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Workflows;
using Gaia.Sdk.Runs;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Views.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class WorkflowsPage : Page, IDisposable
{
    private const string ToolsKey = "tools";

    private readonly WorkflowsPageViewModel model;
    private CancellationTokenSource? lifetime;
    private string? initialExecution;
    private ContentDialog? dialog;
    private TaskCompletionSource? dialogClosed;
    private bool leavingDraft;
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    public WorkflowsPage()
    {
        model = App.Current.ServiceHost.Services.GetRequiredService<WorkflowsPageViewModel>();
        InitializeComponent();
        DataContext = model;
        WorkflowSections.SelectedItem = DesignerTab;
        Diagram.InspectRequested += InspectNode;
        Diagram.AddRequested += InsertNode;
        Diagram.RemoveRequested += RemoveNode;
        Diagram.EditGroupRequested += EditGroup;
        KeyDown += DesignerKeyDown;
        refreshTimer.Tick += RefreshRunning;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        initialExecution = e.Parameter as string;
    }

    protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        base.OnNavigatingFrom(e);
        if (e.Cancel || leavingDraft || lifetime is null || !model.HasUnsavedChanges()) return;
        e.Cancel = true;
        if (dialog is not null) return;

        var frame = Frame;
        var target = e.SourcePageType;
        var parameter = e.Parameter;
        var mode = e.NavigationMode;
        var token = lifetime.Token;
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (dialog is not null || token.IsCancellationRequested || !ReferenceEquals(frame.Content, this)) return;
            try
            {
                if (!await CanLeaveDraftAsync(token)) return;
                leavingDraft = true;
                if (mode == NavigationMode.Back) frame.GoBack();
                else if (mode == NavigationMode.Forward) frame.GoForward();
                else frame.Navigate(target, parameter);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Navigation ended the pending workflow page request.
            }
            finally { leavingDraft = false; }
        });
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (lifetime is not null) return;
        lifetime = new CancellationTokenSource();
        refreshTimer.Start();
        await Act(async token =>
        {
            await model.LoadAsync(token);
            if (initialExecution is not null)
            {
                await model.InspectAsync(initialExecution, token);
                WorkflowSections.SelectedItem = HistoryTab;
            }
            initialExecution = null;
        });
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Dispose();

    public void Dispose()
    {
        searchGeneration++;
        searchLookup?.Cancel();
        refreshTimer.Stop();
        lifetime?.Cancel();
        dialog?.Hide();
        lifetime?.Dispose();
        lifetime = null;
    }

    private async void RefreshRunning(object? sender, object e)
    {
        if (lifetime is not { } session || dialog is not null) return;
        await model.PollAsync(session.Token);
        if (session == lifetime && !model.Busy) SyncExecutionSelection();
    }

    private async Task Act(Func<CancellationToken, Task> action)
    {
        if (lifetime is null) return;
        await model.PerformAsync(action, lifetime.Token);
        if (lifetime is null || model.Busy) return;
        if (clearSearchPending)
        {
            clearSearchPending = false;
            if (string.IsNullOrWhiteSpace(WorkflowSearch.Text))
                await model.PerformAsync(ClearSubmittedSearchAsync, lifetime.Token);
        }
        if (lifetime is null) return;
        if (!Equals(CatalogFilter.SelectedItem, model.Filter)) CatalogFilter.SelectedItem = model.Filter;
        var selected = model.Items.FirstOrDefault(item => item.Id == model.Current?.Id);
        if (!Equals(WorkflowPicker.SelectedValue, selected?.Id)) WorkflowPicker.SelectedValue = selected?.Id;
        SyncExecutionSelection();
    }

    private void SyncExecutionSelection()
    {
        if (!Equals(ExecutionPicker.SelectedValue, model.Active?.Id)) ExecutionPicker.SelectedValue = model.Active?.Id;
    }

    private async void MoreWorkflows(object sender, RoutedEventArgs args) => await Act(model.MoreWorkflowsAsync);

    private async void CatalogFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CatalogFilter.SelectedItem is WorkflowCatalogFilter filter && filter != model.Filter)
            await Act(async token =>
            {
                var hidesDraft = model.Current is not null && filter != WorkflowCatalogFilter.All
                    && model.IsArchived != (filter == WorkflowCatalogFilter.Archived);
                if (hidesDraft && !await CanLeaveDraftAsync(token)) return;
                await CancelSearchLookupAsync();
                WorkflowSearch.IsSuggestionListOpen = false;
                WorkflowSearch.ItemsSource = null;
                await model.FilterAsync(filter, WorkflowSearch.Text ?? "", token);
                submittedSearch = WorkflowSearch.Text?.Trim() ?? "";
                SearchStatus(model.Items.Count == 0 ? "No workflows match this filter." : "");
            });
    }

    private async void WorkflowChanged(object sender, SelectionChangedEventArgs e)
    {
        if (WorkflowPicker.SelectedItem is Workflow item && model.Current?.Id != item.Id)
            await Act(async token =>
            {
                if (!await CanLeaveDraftAsync(token)) return;

                await OpenSelectedWorkflowAsync(item.Id, token);
            });
    }

    private Task OpenSelectedWorkflowAsync(string id, CancellationToken token) =>
        model.OpenAsync(id, token, showHistory: WorkflowSections.SelectedItem == HistoryTab);

    private async void ExecutionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ExecutionPicker.SelectedItem is WorkflowExecution item && item.Id != model.Active?.Id)
            await Act(token => model.InspectAsync(item.Id, token, CanLeaveDraftAsync));
    }

    private async void NewClick(object sender, RoutedEventArgs e)
    {
        await Act(async token =>
        {
            if (!await CanLeaveDraftAsync(token)) return;
            WorkflowPicker.SelectedItem = null;
            await model.NewAsync(token);
            WorkflowSections.SelectedItem = DesignerTab;
        });
    }

    private async void SectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (HistorySection is null || sender.SelectedItem is not { } tab) return;
        DesignerSection.Visibility = tab == DesignerTab ? Visibility.Visible : Visibility.Collapsed;
        VersionsSection.Visibility = tab == VersionsTab ? Visibility.Visible : Visibility.Collapsed;
        TriggersSection.Visibility = tab == TriggersTab ? Visibility.Visible : Visibility.Collapsed;
        RunSection.Visibility = tab == RunTab ? Visibility.Visible : Visibility.Collapsed;
        HistorySection.Visibility = tab == HistoryTab ? Visibility.Visible : Visibility.Collapsed;

        if (tab == HistoryTab && !model.Busy && model.Active is null && model.Current is not null)
            await Act(model.OpenHistoryAsync);
    }

    private void StepSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListView { SelectedItem: { } step } list) return;

        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsLoaded && ReferenceEquals(list.SelectedItem, step))
                list.ScrollIntoView(step);
        });
    }

    private async void AddClick(object sender, RoutedEventArgs e)
    {
        if (Kind.SelectedItem is not string kind || (Target.SelectedItem as string ?? (model.Targets.Count > 0 ? model.Targets[0] : null)) is not { } target) return;
        await Act(async token =>
        {
            var node = WorkflowDraftEditor.NewStep(kind);
            if (await EditNodeFields(node, "Insert step", token, target)) model.Insert(node.ToJsonString(), target);
        });
    }

    private static TextBox EditorField(string name, JsonNode? value, bool step)
    {
        var header = name switch
        {
            "label" => "Step label (optional)",
            "id" when step => "Step ID",
            "prompt" => "Decision prompt",
            "timeoutMs" => "Timeout (milliseconds)",
            "delayMs" => "Delay (milliseconds)",
            "maxConcurrency" => "Maximum concurrent tasks",
            "when" => "Condition (JSON)",
            "arguments" => "Arguments (JSON)",
            _ => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..]
        };

        return new TextBox
        {
            Header = header,
            Text = value?.ToString() ?? "null",
            TextWrapping = TextWrapping.Wrap,
            PlaceholderText = name == "label" ? "Name this step on the canvas" : "",
            AcceptsReturn = name == "prompt"
        };
    }

    private Expander TeamPicker(JsonObject value, Action<WorkflowTeamSelection?> select, CancellationToken token)
    {
        var selected = new TextBlock
        {
            Text = value["teamId"] == null ? "Single agent" : $"Saved team · Revision {value["teamRevision"]}",
            TextWrapping = TextWrapping.Wrap
        };
        var notice = new TextBlock { Text = TeamRevisionHint, TextWrapping = TextWrapping.Wrap };
        var expander = new Expander
        {
            Header = "Agent Teams",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel { Spacing = 8, Children = { selected, notice } }
        };
        expander.Expanding += async (_, _) =>
        {
            if (expander.Content is not StackPanel details || details.Children.Count != 2) return;
            var choices = new ComboBox { Header = "Team", DisplayMemberPath = "Label", HorizontalAlignment = HorizontalAlignment.Stretch };
            details.Children.Add(choices);
            try
            {
                var teams = Services.GetRequiredService<Gaia.Sdk.Subagents.IAgentTeamsClient>();
                var options = WorkflowTeamSelection.Options(await teams.GetCapabilitiesAsync(token), model.Current?.ProjectId);
                if (token.IsCancellationRequested) return;
                BindTeamOptions(value, options, choices, selected, notice, select);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Navigation cancels loading the team picker.
            }
            catch (Exception)
            {
                details.Children.Remove(choices);
                notice.Text = "Could not load teams. Reopen this section to retry. The saved choice is unchanged.";
            }
        };
        return expander;
    }

    private const string TeamRevisionHint = "This step requires the selected revision. If the team changes, select its new revision before running.";

    private static void BindTeamOptions(JsonObject value, IReadOnlyList<WorkflowTeamSelection> options, ComboBox choices,
        TextBlock selected, TextBlock notice, Action<WorkflowTeamSelection?> select)
    {
        var savedId = value["teamId"]?.ToString() ?? "";
        if (options.Count == 0 && savedId.Length == 0)
        {
            choices.Visibility = Visibility.Collapsed;
            notice.Text = "Team assignment is unavailable on this deployment.";
            return;
        }

        // An unavailable revision stays pinned until the owner explicitly selects a replacement.
        if (options.Count == 0) options = new[] { WorkflowTeamSelection.None };
        var revision = int.TryParse(value["teamRevision"]?.ToString(), out var current) ? current : 0;
        var match = options.FirstOrDefault(item => item.Id == savedId && item.Revision == revision);
        choices.ItemsSource = options;
        choices.SelectedItem = match;
        selected.Text = match?.Label ?? selected.Text;
        notice.Text = match == null
            ? "This revision is unavailable. Choose a current team or Single agent before running."
            : TeamRevisionHint;
        choices.SelectionChanged += (_, _) =>
        {
            var team = choices.SelectedItem as WorkflowTeamSelection;
            select(team);
            if (team == null) return;
            selected.Text = team.Label;
            notice.Text = team == WorkflowTeamSelection.None ? "This step runs without a team." : TeamRevisionHint;
        };
    }

    private async Task<bool> EditFields(string title, JsonObject value, string verb, CancellationToken token,
        IReadOnlyList<WorkflowValueSource>? prior = null, JsonObject? inputSchema = null)
    {
        var panel = new StackPanel { Spacing = 8, MinWidth = 300 };
        var inputs = new Dictionary<string, TextBox>();
        var expressions = new Dictionary<string, WorkflowExpressionForm>();
        var kind = value["kind"]?.ToString();
        var children = new WorkflowChildCatalog(Services.GetRequiredService<WorkflowsClient>(), model.Current?.Id, model.Current?.ProjectId);
        var child = kind is "subworkflow" or "forEach" ? new WorkflowChildReferenceForm(value, children, token) : null;
        var branches = kind == "parallel" ? new WorkflowBranchesForm(value["branches"]?.AsArray() ?? [], children,
            prior ?? [], inputSchema, token) : null;
        var functions = kind == "agent" ? new WorkflowFunctionAllowlist(value[ToolsKey]?.AsArray(), model.Functions) : null;
        var identifiers = new StackPanel { Spacing = 8 };
        WorkflowTeamSelection? team = null;
        if (child is not null) panel.Children.Add(child);
        if (branches is not null) panel.Children.Add(branches);
        AddEditorFields(value, panel, identifiers, inputs, expressions, prior, inputSchema);
        AddDiscovery(panel, value, inputs, token);
        if (functions is not null)
        {
            panel.Children.Add(TeamPicker(value, choice => team = choice, token));
            panel.Children.Add(functions);
        }
        if (identifiers.Children.Count > 0)
            panel.Children.Add(new Expander { Header = "Advanced identifiers", Content = identifiers,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch });
        var content = new ScrollViewer { Content = panel, MaxHeight = 420 };
        var editor = new ContentDialog
        {
            Title = title,
            Content = content,
            PrimaryButtonText = verb,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary
        };
        if (await Show(editor, token) != ContentDialogResult.Primary) return false;
        child?.Apply(value);
        team?.Apply(value);
        if (branches is not null) value["branches"] = branches.Value();
        if (functions is not null)
        {
            var allowed = functions.Value();
            if (value.ContainsKey(ToolsKey) || allowed.Count > 0) value[ToolsKey] = allowed;
        }
        ApplyInputs(value, inputs);
        foreach (var (name, field) in expressions) value[name] = field.Value();
        return true;
    }

    private static bool HasDedicatedField(string? kind, string name) =>
        name == "kind" || (kind is "subworkflow" or "forEach" && name is "workflowId" or "version") ||
        (kind == "parallel" && name == "branches") || (kind == "agent" && name is ToolsKey or "teamId" or "teamRevision");

    private static void AddEditorFields(JsonObject value, StackPanel panel, StackPanel identifiers,
        Dictionary<string, TextBox> inputs, Dictionary<string, WorkflowExpressionForm> expressions,
        IReadOnlyList<WorkflowValueSource>? prior, JsonObject? inputSchema)
    {
        var kind = value["kind"]?.ToString();
        foreach (var (name, property) in value)
        {
            if (HasDedicatedField(kind, name)) continue;
            if (prior != null && WorkflowDraftEditor.ExpressionFieldType(kind, name) is { } type)
            {
                var expression = new WorkflowExpressionForm(name, new JsonObject { ["type"] = type },
                    property, prior, true, inputSchema);
                expressions.Add(name, expression);
                panel.Children.Add(expression);
                continue;
            }
            var input = EditorField(name, property, prior is not null);
            inputs[name] = input;
            var target = HasCatalogPicker(kind, name) || (prior is not null && name == "id") ? identifiers : panel;
            target.Children.Add(input);
        }
    }

    private static void ApplyInputs(JsonObject value, Dictionary<string, TextBox> inputs)
    {
        foreach (var (name, input) in inputs)
        {
            var original = value[name];
            if (name is "assistantId" or "model" && string.IsNullOrWhiteSpace(input.Text))
            {
                value.Remove(name);
                continue;
            }
            if (original is JsonValue scalar && scalar.TryGetValue<string>(out _))
                value[name] = input.Text;
            else
                value[name] = JsonNode.Parse(input.Text);
        }
    }

    private async void BindClick(object sender, RoutedEventArgs e)
    {
        if (BindingKind.SelectedItem is not ComboBoxItem { Tag: string kind }) return;
        await Act(async token =>
        {
            var source = kind switch
            {
                "watcher" => new JsonObject { ["kind"] = kind, ["id"] = "", ["mode"] = "per-match" },
                "device_event" => new JsonObject { ["kind"] = kind, ["id"] = "", ["event"] = "" },
                "github_webhook" => new JsonObject { ["kind"] = kind, ["installationId"] = "", ["repositoryId"] = "", ["repository"] = "", ["event"] = "pull_request" },
                "schedule" => new JsonObject { ["kind"] = kind, ["recurrenceRule"] = "0 0 9 * * *", ["timezone"] = "UTC", ["catchUpLimit"] = 1 },
                _ => new JsonObject { ["kind"] = kind, ["id"] = "" },
            };
            if (!await EditFields("Configure " + kind + " trigger", source, "Continue", token)) return;
            var mapping = new TextBox { Header = "Map input names to source paths", Text = "{}", AcceptsReturn = true };
            if (await Show("Trigger input mapping", mapping, "Add trigger", null, token) == ContentDialogResult.Primary)
                await model.BindAsync(source, WorkflowDraftEditor.Parse(mapping.Text), token);
        });
    }

    private async void ToggleBindingClick(object sender, RoutedEventArgs e)
    {
        if (BindingPicker.SelectedItem is WorkflowBinding binding) await Act(token => model.ToggleBindingAsync(binding, token));
    }

    private void OpenTemplatesClick(object sender, RoutedEventArgs e)
    {
        WorkflowSections.SelectedItem = VersionsTab;
        TemplatesPanel.IsExpanded = true;
        TemplatesPanel.StartBringIntoView();
    }

    private async void ExportClick(object sender, RoutedEventArgs e) => await Act(model.ExportAsync);
    private async void ExportDraftClick(object sender, RoutedEventArgs e) => await Act(model.ExportDraftAsync);

    private async void OpenTemplateFileClick(object sender, RoutedEventArgs e)
    {
        await Act(async token =>
        {
            var picker = new FileOpenPicker { FileTypeFilter = { ".json" } };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;
            if ((await file.GetBasicPropertiesAsync()).Size > WorkflowTemplatePreview.FileLimit) throw new FormatException("Choose a template under 2 MiB.");
            var json = await FileIO.ReadTextAsync(file);
            token.ThrowIfCancellationRequested();
            WorkflowTemplatePreview.Parse(json);
            model.Template = json;
        });
    }

    private async void SaveTemplateFileClick(object sender, RoutedEventArgs e)
    {
        await Act(async token =>
        {
            var json = model.Template;
            WorkflowTemplatePreview.Parse(json);

            var picker = new FileSavePicker { SuggestedFileName = "workflow-template" };
            picker.FileTypeChoices.Add("Workflow template", [".json"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            var file = await picker.PickSaveFileAsync();
            token.ThrowIfCancellationRequested();
            if (file is not null) await FileIO.WriteTextAsync(file, json);
        });
    }

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        await Act(async token =>
        {
            var preview = WorkflowTemplatePreview.Parse(model.Template);
            if (!await CanLeaveDraftAsync(token)) return;

            var capabilities = preview.RequiresTeams
                ? await Services.GetRequiredService<Gaia.Sdk.Subagents.IAgentTeamsClient>().GetCapabilitiesAsync(token) : null;
            if (preview.RequiresTeams && capabilities is not { Enabled: true, CoordinationVersion: >= 1 })
                throw new InvalidOperationException("This template requires Agent Teams support on the current server.");

            var projects = preview.RequiresTeams
                ? await Services.GetRequiredService<Gaia.Sdk.Projects.ProjectsClient>().ListAsync(token) : [];
            var review = new WorkflowTemplateReview(preview, new WorkflowTeamBindings(preview, capabilities), projects);
            if (await Show(review.Dialog, token) != ContentDialogResult.Primary) return;

            var previous = model.Current?.Id;
            await model.ImportAsync(preview.Template, review.Bindings, token, review.ProjectId);
            if (model.Current?.Id != previous) WorkflowSections.SelectedItem = DesignerTab;
        });
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await Act(model.SaveAsync);

    private async void ArchiveClick(object sender, RoutedEventArgs e)
    {
        if (model.Current is not { Status: "active" } workflow) return;
        await Act(async token =>
        {
            var details = new TextBlock
            {
                Text = $"Archive “{workflow.Name}” at revision {workflow.Revision}? This is permanent. " +
                       "Its saved definition and execution history will remain available. Unsaved edits will be discarded.",
                TextWrapping = TextWrapping.Wrap,
            };
            if (await Show("Archive workflow?", details, "Archive", null, token) == ContentDialogResult.Primary)
                await model.ArchiveAsync(workflow, token);
        });
    }

    private async void ConnectClick(object sender, RoutedEventArgs e)
    {
        if (Edge.SelectedItem is not WorkflowConnection edge || Destination.SelectedItem is not string target) return;
        await Act(_ =>
        {
            model.Connect(edge, target);
            return Task.CompletedTask;
        });
    }
    private async void PublishClick(object sender, RoutedEventArgs e) => await Act(async token =>
    {
        if (model.Current is { PublishedVersion: { } latest } current)
        {
            var service = App.Current.ServiceHost.Services.GetRequiredService<WorkflowsClient>();
            var version = await service.VersionAsync(current.Id, latest, token);
            var changes = model.VersionChanges(version);
            if (await Show($"Publish changes since version {latest}?", ReadText(changes), "Publish", null, token) != ContentDialogResult.Primary) return;
        }
        else
        {
            var explanation = "GAIA will save and validate the current draft. Published version 1 can be used for runs and triggers.";
            if (await Show("Publish the first version?", new TextBlock { Text = explanation, TextWrapping = TextWrapping.Wrap },
                "Publish", null, token) != ContentDialogResult.Primary) return;
        }
        await model.PublishAsync(token);
    });
    private async void RunClick(object sender, RoutedEventArgs e) => await Act(async token =>
    {
        await model.StartAsync(token);
        WorkflowSections.SelectedItem = HistoryTab;
    });

    private async void RefreshClick(object sender, RoutedEventArgs e) => await Act(model.OpenHistoryAsync);

    private async void CancelClick(object sender, RoutedEventArgs e)
    {
        if (model.Active is null) return;
        await Act(async token =>
        {
            if (await Show("Cancel this execution?", new TextBlock { Text = model.Active.Id }, "Cancel execution", null, token) == ContentDialogResult.Primary)
                await model.CancelAsync(token);
        });
    }

    private void WatcherSourceClick(object sender, RoutedEventArgs e)
    {
        if (model.WatcherSource is { } source)
            App.Current.ServiceHost.Services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.WatchersPage, source);
    }

    private async void ReviewClick(object sender, RoutedEventArgs e)
    {
        if (!model.CanReviewStep || model.SelectedStep is not { } step) return;
        await Act(token => ReviewStepAsync(step, token));
    }

    private async Task ReviewStepAsync(WorkflowStep step, CancellationToken token)
    {
        if (step.Kind == "agent" && (step.Reference ?? (step.Output as JsonObject)?["runId"]?.ToString()) is { } childId)
        {
            await OpenAgentConversationAsync(childId, token);
            return;
        }
        if (model.CanRepeatStep)
        {
            var proof = new TextBox { Header = "Evidence of the verified outcome", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            var resolution = await Show("Resolve step", proof, "Mark completed", "Mark failed", token);
            if (resolution != ContentDialogResult.None) await model.ResolveAsync(step, proof.Text, resolution == ContentDialogResult.Primary ? "completed" : "failed", token);
            return;
        }
        if (step.Status != "waiting" || (step.Kind != "decision" && step.Kind != "tool" && step.Kind != "device"))
        {
            await ShowReceiptAsync(step, token);
            return;
        }
        var preview = step.Kind == "decision" ? null : await model.ApprovalAsync(step, token);
        var text = preview is null ? await model.DecisionPromptAsync(step, token) : DescribeApproval(preview);
        var choice = await Show(model.SelectedStepRow?.Title ?? "Review step", new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, "Approve", "Reject", token);
        if (choice != ContentDialogResult.None) await model.DecideAsync(step, choice == ContentDialogResult.Primary, preview, token);
    }

    private static async Task OpenAgentConversationAsync(string childId, CancellationToken token)
    {
        var services = App.Current.ServiceHost.Services;
        var child = await services.GetRequiredService<IRunsClient>().GetRunAsync(childId, token);
        var conversation = await services.GetRequiredService<IConversationService>().GetConversationByIdAsync(child.ConversationId);
        token.ThrowIfCancellationRequested();
        if (conversation is null) throw new InvalidOperationException("The agent conversation is unavailable.");
        services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.ChatPage, ConversationDto.FromConversation(conversation));
    }

    private async Task ShowReceiptAsync(WorkflowStep step, CancellationToken token)
    {
        var details = $"Occurrence {step.Id}\nMapped input\n{WorkflowDraftEditor.Show(step.MappedInput)}\nOutput\n{WorkflowDraftEditor.Show(step.Output)}";
        if (step.SupersedesOccurrenceId is { } prior) details += "\nRepeats occurrence " + prior;
        if (step.SupersededByOccurrenceId is { } next) details += "\nRepeated by " + next;
        if (step.Kind is "tool" or "device" && step.Reference is not null)
        {
            var receipt = await model.ApprovalAsync(step, token);
            details += Environment.NewLine + DescribeApproval(receipt);
        }
        await Show(model.SelectedStepRow?.Title ?? step.NodeId, ReadText(details), null, null, token);
    }

    private static string DescribeApproval(WorkflowApproval approval)
    {
        var lines = new List<string> { approval.Name + " · " + approval.Status, "Operation " + approval.Id, "Request hash " + approval.RequestHash };
        if (approval.ExpiresAt is { } expires) lines.Add("Expires " + expires.ToLocalTime());
        if (approval.DecisionReceiptId is { } receiptId) lines.Add("Decision receipt " + receiptId);
        if (approval.Target is { } target) lines.Add("Reviewed target\n" + WorkflowDraftEditor.Show(target));
        lines.Add("Reviewed arguments\n" + WorkflowDraftEditor.Show(approval.ArgumentsPreview));
        return string.Join(Environment.NewLine, lines);
    }

    private Task<ContentDialogResult> Show(string title, UIElement body, string? accept, string? reject, CancellationToken token, string close = "Close") =>
        Show(new ContentDialog { Title = title, Content = body, PrimaryButtonText = accept ?? "",
            SecondaryButtonText = reject ?? "", CloseButtonText = close, DefaultButton = ContentDialogButton.Close }, token);

    private async Task<ContentDialogResult> Show(ContentDialog next, CancellationToken token)
    {
        while (dialogClosed is { } pending) await pending.Task.WaitAsync(token);
        token.ThrowIfCancellationRequested();
        next.XamlRoot = XamlRoot;
        next.RequestedTheme = ActualTheme;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dialogClosed = closed;
        dialog = next;
        try
        {
            var result = await next.ShowAsync();
            token.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            dialog = null;
            dialogClosed = null;
            closed.SetResult();
        }
    }
}
