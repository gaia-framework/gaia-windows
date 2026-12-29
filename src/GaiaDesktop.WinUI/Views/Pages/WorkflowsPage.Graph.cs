using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using Gaia.Sdk.Workflows;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Views.Controls;
using GaiaDesktop.WinUI.Views.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class WorkflowsPage
{
    private const string LabelKey = "label";

    private async void EditGroup(
        object? sender,
        WorkflowDiagramRequestEventArgs<(string? Id, IReadOnlyList<WorkflowGraphNode> Nodes)> selection) =>
        await Act(token => EditGroupAsync(selection, token));

    private async Task EditGroupAsync(
        WorkflowDiagramRequestEventArgs<(string? Id, IReadOnlyList<WorkflowGraphNode> Nodes)> selection,
        CancellationToken token)
    {
        if (!model.CanEdit) return;

        var (id, nodes) = selection.Value;
        var workflowId = model.Current?.Id;
        var snapshot = model.Draft;
        var definition = WorkflowDraftEditor.Parse(snapshot);
        var group = WorkflowStepGroups.Read(definition).FirstOrDefault(item => item["id"]?.ToString() == id);
        if (id is not null && group is null) return;

        var occupied = WorkflowStepGroups.Occupied(definition, id);
        var choices = nodes.Where(node => !occupied.Contains(node.Id))
            .Select(node => new WorkflowMemberChoice(node.Id, node.Name)).ToArray();
        var members = group is null ? [] : WorkflowStepGroups.Members(group);
        members.IntersectWith(choices.Select(choice => choice.Id));

        var editor = new WorkflowStepGroupDialog(id is null, group?[LabelKey]?.ToString() ?? "", members, choices)
        {
            RequestedTheme = ActualTheme,
            SecondaryButtonText = id is null ? "" : "Ungroup steps"
        };
        var result = await Show(editor, token);
        if (result == ContentDialogResult.None || !model.CanEdit || model.Current?.Id != workflowId) return;
        if (model.Draft != snapshot) throw new InvalidOperationException("The draft changed. Reopen the group to edit its current steps.");

        var changed = result == ContentDialogResult.Primary
            ? WorkflowStepGroups.Save(definition, id, editor.Label, editor.MemberIds)
            : id is not null && WorkflowStepGroups.Remove(definition, id);
        if (changed) model.Draft = WorkflowDraftEditor.Show(definition);
    }

    private void ExpandDesigner(object sender, RoutedEventArgs e)
    {
        InlineDiagramHost.Children.Remove(Diagram);
        WorkflowScroll.Visibility = Visibility.Collapsed;
        FocusDesigner.Visibility = Visibility.Visible;
        FocusedDiagramHost.Children.Add(Diagram);
        Diagram.Focus(FocusState.Programmatic);
        Diagram.QueueFit();
    }

    private void CloseDesigner(object sender, RoutedEventArgs e)
    {
        FocusedDiagramHost.Children.Remove(Diagram);
        FocusDesigner.Visibility = Visibility.Collapsed;
        WorkflowScroll.Visibility = Visibility.Visible;
        InlineDiagramHost.Children.Add(Diagram);
        Diagram.Focus(FocusState.Programmatic);
        Diagram.QueueFit();
    }

    private void DesignerKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape || FocusDesigner.Visibility != Visibility.Visible) return;
        CloseDesigner(sender, e);
        e.Handled = true;
    }

    private async void InspectNode(object? sender, WorkflowDiagramRequestEventArgs<string> selection) => await Act(async token =>
    {
        var id = selection.Value;
        var node = model.Node(id);
        if (!model.CanEdit)
        {
            await Show(node[LabelKey]?.ToString() ?? id, ReadText(WorkflowDraftEditor.Show(node)), null, null, token);
            return;
        }
        if (await EditNodeFields(node, "Save step", token)) model.UpdateNode(id, node);
    });

    private async void InsertNode(object? sender, WorkflowDiagramRequestEventArgs<(string Kind, string? Selected)> request) => await Act(async token =>
    {
        var node = WorkflowDraftEditor.NewStep(request.Value.Kind);
        var target = request.Value.Selected ?? (model.Targets.Count > 0 ? model.Targets[0] : null);
        if (target is null) throw new InvalidOperationException("Choose a target step in the outline.");
        if (await EditNodeFields(node, "Insert step", token, target)) model.Insert(node.ToJsonString(), target);
    });

    private async void RemoveNode(object? sender, WorkflowDiagramRequestEventArgs<string> selection) => await Act(async token =>
    {
        var id = selection.Value;
        if (await Show("Remove step?", ReadText("Remove " + id + " and its connections from this draft?"), "Remove step", null, token) == ContentDialogResult.Primary)
            model.RemoveStep(id);
    });

    private static TextBox ReadText(string value) => new()
    {
        Text = value, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
        MaxHeight = 430, MinWidth = 300
    };

    private async void ValidateClick(object sender, RoutedEventArgs e) => await Act(model.ValidateDraftAsync);

    private async void CompareClick(object sender, RoutedEventArgs e) => await Act(async token =>
    {
        var version = await model.PinnedVersionAsync(token);
        var diff = model.VersionChanges(version);
        await Show("Version " + version.Version + " compared with draft", ReadText(diff), null, null, token);
    });

    private async void RestoreClick(object sender, RoutedEventArgs e) => await Act(async token =>
    {
        var version = await model.PinnedVersionAsync(token);
        var diff = model.VersionChanges(version, restoring: true);
        if (await Show("Use version " + version.Version + " as draft?", ReadText(diff), "Use version", null, token) == ContentDialogResult.Primary)
        {
            model.RestoreVersion(version);
            WorkflowSections.SelectedItem = DesignerTab;
        }
    });

    private void OpenDraftClick(object sender, RoutedEventArgs e) => WorkflowSections.SelectedItem = DesignerTab;

    private void OpenVersionsClick(object sender, RoutedEventArgs e) => WorkflowSections.SelectedItem = VersionsTab;

    private async void ReloadVersionsClick(object sender, RoutedEventArgs e) => await Act(model.ReloadVersionsAsync);

    private async void ViewVersionClick(object sender, RoutedEventArgs e) => await Act(async token =>
    {
        var version = await model.PinnedVersionAsync(token);
        var projection = WorkflowGraphProjection.Read(version.Definition);
        var outline = string.Join(Environment.NewLine, projection.Nodes.Select(step => step.Name + " · " + step.Kind));
        var data = new StackPanel { Spacing = 8 };
        data.Children.Add(new TextBlock { Text = outline, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        data.Children.Add(new Expander { Header = "Workflow definition", Content = ReadText(WorkflowDraftEditor.Show(version.Definition)) });
        await Show("Published version " + version.Version, new ScrollViewer { Content = data, MaxHeight = 460 }, null, null, token);
    });

    private async void ConflictClick(object sender, RoutedEventArgs e) => await Act(async token =>
    {
        if (model.Conflict is not { } latest) return;
        var diff = model.ConflictChanges(latest);
        var choice = await Show("Review saved revision " + latest.Revision, ReadText(diff), "Use saved revision", "Keep my draft", token);
        if (choice == ContentDialogResult.None) return;
        model.UseRevision(choice == ContentDialogResult.Secondary);
        await model.ReloadVersionsAsync(token);
    });

    private async void RetireBindingClick(object sender, RoutedEventArgs e) => await Act(async token =>
    {
        if (BindingPicker.SelectedItem is not WorkflowBinding binding || binding.Status == "retired") return;
        if (await Show("Retire trigger?", ReadText("Stop new admissions from " + binding.Id + "? Its history stays available."), "Retire", null, token) == ContentDialogResult.Primary)
            await model.RetireAsync(binding, token);
    });

    private async void RerunClick(object sender, RoutedEventArgs e) => await Act(async token =>
    {
        if (model.Active is not { } run) return;
        if (await Show("Start another execution?", ReadText("Run version " + run.Version + " again using its original input and profile?"), "Run again", null, token) == ContentDialogResult.Primary)
            await model.RerunAsync(token);
    });

    private async Task<bool> EditNodeFields(JsonObject node, string verb, CancellationToken token, string? before = null)
    {
        if (node["kind"]?.ToString() == "agent")
        {
            node["assistantId"] ??= "";
            node["model"] ??= "";
        }
        var graph = WorkflowDraftEditor.Parse(model.Draft);
        var prior = WorkflowMappings.PriorOutputs(graph, before ?? node["id"]!.ToString(), model.Functions);
        if (node["kind"]?.ToString() != "tool")
        {
            if (!node.ContainsKey(LabelKey)) node.Insert(0, LabelKey, "");
            var confirmed = await EditFields("Configure " + node["kind"], node, verb, token, prior, graph["inputSchema"] as JsonObject);
            if (string.IsNullOrWhiteSpace(node[LabelKey]?.ToString())) node.Remove(LabelKey);
            return confirmed;
        }
        var editor = new Controls.WorkflowToolForm(node, model.Functions, prior, graph["inputSchema"] as JsonObject,
            WorkflowDraftEditor.Parse(model.ResourceBindings),
            source => DiscoverAccounts(source, token));
        if (await Show("Configure tool", new ScrollViewer { Content = editor, MaxHeight = 510 }, verb, null, token) != ContentDialogResult.Primary) return false;
        editor.Commit();
        return true;
    }

    private async void RepeatClick(object sender, RoutedEventArgs e) => await Act(async token =>
    {
        if (!model.CanRepeatStep || model.SelectedStep is not { } step)
            throw new InvalidOperationException("Select an operation that needs attention.");

        var evidence = new TextBox { Header = "Evidence for repeating the operation", AcceptsReturn = true };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = "The earlier operation may have completed. Repeating it can duplicate its effects.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(evidence);
        if (await Show("Repeat uncertain operation?", panel, "Accept duplicate risk and repeat", null, token) == ContentDialogResult.Primary)
            await model.RepeatAsync(step, evidence.Text, token);
    });

    private async void MoreExecutionsClick(object sender, RoutedEventArgs e) => await Act(token => model.LoadExecutionPageAsync(true, token));

    private async void MoreChildrenClick(object sender, RoutedEventArgs e) => await Act(token => model.LoadChildPageAsync(true, token));

    private async void ParentClick(object sender, RoutedEventArgs e)
    {
        if (model.Active?.ParentExecutionId is { } id) await Act(token => model.InspectAsync(id, token, CanLeaveDraftAsync));
    }

    private async void OriginalClick(object sender, RoutedEventArgs e)
    {
        if (model.Active?.RerunOfExecutionId is { } id) await Act(token => model.InspectAsync(id, token, CanLeaveDraftAsync));
    }

    private async void ChildClick(object sender, RoutedEventArgs e)
    {
        if (ChildExecution.SelectedItem is WorkflowExecution child) await Act(token => model.InspectAsync(child.Id, token, CanLeaveDraftAsync));
    }
}
