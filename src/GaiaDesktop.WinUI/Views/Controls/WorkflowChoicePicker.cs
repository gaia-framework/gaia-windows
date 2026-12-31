using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed record WorkflowChoice(string Id, string Label);

public sealed class WorkflowChoicePicker : StackPanel
{
    private readonly TextBlock feedback = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };

    private int generation;
    private MenuFlyout? openMenu;

    public void InvalidateChoices()
    {
        generation++;
        openMenu?.Hide();
        feedback.Text = "";
    }

    public static void AddSlots(StackPanel panel, JsonObject bindings, string kind, Action<string> picked)
    {
        var names = bindings.Where(pair => pair.Value?["kind"]?.ToString() == kind)
            .Select(pair => pair.Key).Order().ToArray();
        if (names.Length == 0) return;
        var picker = new ComboBox { Header = "Use a " + kind + " slot", ItemsSource = names };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is string name) picked("slot:" + name);
        };
        panel.Children.Add(picker);
    }

    public WorkflowChoicePicker(string title, Func<Task<IReadOnlyList<WorkflowChoice>>> load, Action<string> picked)
    {
        var fetch = new Button { Content = title };
        Children.Add(fetch);
        Children.Add(feedback);
        fetch.Click += async (_, _) => await ShowChoicesAsync(fetch, load, picked);
    }

    private async Task ShowChoicesAsync(Button fetch, Func<Task<IReadOnlyList<WorkflowChoice>>> load, Action<string> picked)
    {
        var request = generation;
        fetch.IsEnabled = false;
        try
        {
            var choices = await load();
            if (request != generation) return;
            feedback.Text = choices.Count == 0 ? "No matching resources are available in this workspace." : "";
            if (choices.Count == 0) return;
            OpenChoices(fetch, choices, picked, request);
        }
        catch (OperationCanceledException)
        {
            // A new selection supersedes this list of choices.
        }
        catch (Exception error) { if (request == generation) feedback.Text = error.Message; }
        finally { fetch.IsEnabled = true; }
    }

    private void OpenChoices(Button fetch, IReadOnlyList<WorkflowChoice> choices, Action<string> picked, int request)
    {
        var menu = new MenuFlyout();
        openMenu = menu;
        menu.Closed += (_, _) => { if (openMenu == menu) openMenu = null; };
        foreach (var choice in choices.OrderBy(item => item.Label))
        {
            var entry = new MenuFlyoutItem { Text = choice.Label };
            entry.Click += (_, _) =>
            {
                if (request != generation) return;
                picked(choice.Id);
                feedback.Text = choice.Label;
            };
            menu.Items.Add(entry);
        }
        menu.ShowAt(fetch);
    }
}
