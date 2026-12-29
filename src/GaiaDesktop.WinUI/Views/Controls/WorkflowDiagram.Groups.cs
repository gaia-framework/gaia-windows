using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed partial class WorkflowDiagram
{
    internal event EventHandler<WorkflowDiagramRequestEventArgs<(string? Id, IReadOnlyList<WorkflowGraphNode> Nodes)>>? EditGroupRequested;

    private void AddGroupCommands(MenuFlyout menu, IReadOnlyList<JsonObject> existing)
    {
        var create = new MenuFlyoutItem { Text = "Create group", IsEnabled = existing.Count < WorkflowStepGroups.MaxGroups };
        create.Click += (_, _) => EditGroupRequested?.Invoke(this, new((null, searchableNodes)));
        menu.Items.Add(create);
        if (existing.Count == 0) return;

        var edit = new MenuFlyoutSubItem { Text = "Edit group" };
        foreach (var group in existing)
        {
            if (group["id"]?.ToString() is not { } id) continue;
            var choice = new MenuFlyoutItem { Text = group["label"]?.ToString() ?? id };
            choice.Click += (_, _) => EditGroupRequested?.Invoke(this, new((id, searchableNodes)));
            edit.Items.Add(choice);
        }
        menu.Items.Add(edit);
        menu.Items.Add(new MenuFlyoutSeparator());
    }
}
