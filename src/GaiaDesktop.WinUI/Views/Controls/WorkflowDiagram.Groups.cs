using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Views.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed partial class WorkflowDiagram
{
    private void AddGroupCommands(MenuFlyout menu, IReadOnlyList<JsonObject> existing)
    {
        var create = new MenuFlyoutItem { Text = "Create group", IsEnabled = existing.Count < WorkflowStepGroups.MaxGroups };
        create.Click += async (_, _) => await EditGroupAsync(null);
        menu.Items.Add(create);
        if (existing.Count == 0) return;

        var edit = new MenuFlyoutSubItem { Text = "Edit group" };
        foreach (var group in existing)
        {
            if (group["id"]?.ToString() is not { } id) continue;
            var choice = new MenuFlyoutItem { Text = group["label"]?.ToString() ?? id };
            choice.Click += async (_, _) => await EditGroupAsync(id);
            edit.Items.Add(choice);
        }
        menu.Items.Add(edit);
        menu.Items.Add(new MenuFlyoutSeparator());
    }

    private async Task EditGroupAsync(string? id)
    {
        var owner = model;
        if (owner?.CanEdit != true || !IsLoaded) return;
        var workflowId = owner.Current?.Id;
        var snapshot = owner.Draft;
        var definition = WorkflowDraftEditor.Parse(snapshot);
        var group = WorkflowStepGroups.Read(definition).FirstOrDefault(item => item["id"]?.ToString() == id);
        if (id is not null && group is null) return;

        var occupied = WorkflowStepGroups.Occupied(definition, id);
        var choices = searchableNodes.Where(node => !occupied.Contains(node.Id))
            .Select(node => new WorkflowMemberChoice(node.Id, node.Name)).ToArray();
        var dialog = new WorkflowStepGroupDialog(id is null, group?["label"]?.ToString() ?? "",
            group is null ? [] : WorkflowStepGroups.Members(group), choices)
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            SecondaryButtonText = id is null ? "" : "Ungroup steps"
        };

        void CloseDialog(object sender, RoutedEventArgs args) => dialog.Hide();
        Unloaded += CloseDialog;
        ContentDialogResult result;
        try
        {
            result = await dialog.ShowAsync();
        }
        finally
        {
            Unloaded -= CloseDialog;
        }
        if (result == ContentDialogResult.None || model != owner || !owner.CanEdit || owner.Current?.Id != workflowId) return;
        if (owner.Draft != snapshot)
        {
            status.Text = "The draft changed. Reopen the group to edit its current steps.";
            return;
        }

        var changed = result == ContentDialogResult.Primary
            ? WorkflowStepGroups.Save(definition, id, dialog.Label, dialog.MemberIds)
            : id is not null && WorkflowStepGroups.Remove(definition, id);
        if (changed) owner.Draft = WorkflowDraftEditor.Show(definition);
    }
}
