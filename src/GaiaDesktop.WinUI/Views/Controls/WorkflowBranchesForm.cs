using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed class WorkflowBranchesForm : StackPanel
{
    private const string InputKey = "input";

    private sealed record Branch(JsonObject Original, TextBox Id, WorkflowChildReferenceForm Child, WorkflowExpressionForm Input);

    private readonly List<Branch> rows = [];
    private readonly StackPanel list = new() { Spacing = 8 };
    private readonly WorkflowChildCatalog catalog;
    private readonly IReadOnlyList<WorkflowValueSource> prior;
    private readonly JsonObject? inputSchema;
    private readonly CancellationToken token;

    public WorkflowBranchesForm(JsonArray branches, WorkflowChildCatalog catalog, IReadOnlyList<WorkflowValueSource> prior,
        JsonObject? inputSchema, CancellationToken token)
    {
        this.catalog = catalog;
        this.prior = prior;
        this.inputSchema = inputSchema;
        this.token = token;
        Spacing = 8;
        Children.Add(list);
        foreach (var branch in branches) Add(branch?.AsObject() ?? throw new FormatException("Invalid parallel branch."));
        var add = new Button { Content = "Add branch" };
        add.Click += (_, _) =>
        {
            var index = 1;
            while (rows.Any(row => row.Id.Text == "branch-" + index)) index++;
            Add(new JsonObject { ["id"] = "branch-" + index, [InputKey] = new JsonObject { ["from"] = InputKey } });
        };
        Children.Add(add);
    }

    private void Add(JsonObject original)
    {
        var id = new TextBox { Header = "Branch ID", Text = original["id"]?.ToString() ?? "" };
        var child = new WorkflowChildReferenceForm(original, catalog, token);
        var input = new WorkflowExpressionForm("Branch input", null, original[InputKey], prior, true, inputSchema);
        var row = new Branch(original, id, child, input);
        rows.Add(row);
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(id);
        panel.Children.Add(child);
        panel.Children.Add(input);
        var remove = new Button { Content = "Remove branch" };
        panel.Children.Add(remove);
        var group = new Expander { Header = id.Text, Content = panel, HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
            HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch, IsExpanded = original["workflowId"] is null };
        id.TextChanged += (_, _) => group.Header = id.Text;
        remove.Click += (_, _) =>
        {
            rows.Remove(row);
            list.Children.Remove(group);
        };
        list.Children.Add(group);
    }

    public JsonArray Value()
    {
        if (rows.Count == 0) throw new FormatException("Add a branch.");
        var ids = new HashSet<string>();
        var result = new JsonArray();
        foreach (var row in rows)
        {
            var id = row.Id.Text.Trim();
            if (id.Length == 0 || !ids.Add(id)) throw new FormatException("Enter a unique ID for every branch.");
            var branch = row.Original.DeepClone().AsObject();
            branch["id"] = id;
            branch[InputKey] = row.Input.Value();
            row.Child.Apply(branch);
            result.Add(branch);
        }
        return result;
    }
}
