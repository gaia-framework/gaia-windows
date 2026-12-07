using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Gaia.Sdk.Workflows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed class WorkflowFunctionAllowlist : StackPanel
{
    private readonly List<string> selected;
    private readonly StackPanel entries = new() { Spacing = 4 };

    public WorkflowFunctionAllowlist(JsonArray? original, IReadOnlyList<WorkflowFunction> catalog)
    {
        selected = (original ?? []).Select(item => item!.GetValue<string>()).ToList();
        Spacing = 6;
        var picker = new ComboBox
        {
            Header = "Allowed functions", PlaceholderText = "Choose a registered function",
            ItemsSource = catalog.Select(item => item.Name).Distinct().Order().ToArray(),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var add = new Button { Content = "Allow function" };
        add.Click += (_, _) =>
        {
            if (picker.SelectedItem is not string name || selected.Contains(name)) return;
            selected.Add(name);
            ShowSelection();
        };
        Children.Add(picker);
        Children.Add(add);
        Children.Add(entries);
        ShowSelection();
    }

    private void ShowSelection()
    {
        entries.Children.Clear();
        foreach (var name in selected)
        {
            var remove = new Button { Content = "Remove " + name };
            remove.Click += (_, _) =>
            {
                selected.Remove(name);
                ShowSelection();
            };
            entries.Children.Add(remove);
        }
    }

    public JsonArray Value() => new(selected.Select(name => (JsonNode?)JsonValue.Create(name)).ToArray());
}
