using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed class WorkflowChildReferenceForm : StackPanel
{
    private readonly WorkflowChildCatalog catalog;
    private readonly CancellationToken token;
    private readonly AutoSuggestBox search = new() { Header = "Search child workflows", QueryIcon = new SymbolIcon(Symbol.Find) };
    private readonly ComboBox workflows = new() { Header = "Child workflow", DisplayMemberPath = "Label", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox versions = new() { Header = "Child version", PlaceholderText = "Choose a published version" };
    private readonly Button more = new() { Content = "More child workflows", Visibility = Visibility.Collapsed };
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly List<WorkflowChoice> choices = [];
    private string selectedId;
    private int? selectedVersion;
    private string? cursor;
    private string query = "";
    private int catalogRequest;
    private int versionRequest;
    private bool selecting;
    private bool initialized;

    public WorkflowChildReferenceForm(JsonObject value, WorkflowChildCatalog catalog, CancellationToken token)
    {
        this.catalog = catalog;
        this.token = token;
        selectedId = value["workflowId"]?.ToString() ?? "";
        selectedVersion = int.TryParse(value["version"]?.ToString(), out var pin) ? pin : null;
        Spacing = 6;
        Children.Add(search);
        Children.Add(workflows);
        Children.Add(more);
        Children.Add(versions);
        Children.Add(message);
        search.QuerySubmitted += async (_, args) => await SearchAsync(args.QueryText, false);
        more.Click += async (_, _) => await SearchAsync(query, true);
        workflows.SelectionChanged += async (_, _) =>
        {
            if (selecting || workflows.SelectedItem is not WorkflowChoice row || row.Id == selectedId) return;
            selectedId = row.Id;
            selectedVersion = null;
            await LoadVersionsAsync();
        };
        versions.SelectionChanged += (_, _) =>
        {
            if (!selecting && versions.SelectedItem is int number) selectedVersion = number;
        };
        Loaded += async (_, _) =>
        {
            if (initialized) return;
            initialized = true;
            await SearchAsync("", false);
            if (selectedId.Length > 0) await LoadVersionsAsync();
        };
    }

    private async Task SearchAsync(string text, bool append)
    {
        var request = ++catalogRequest;
        try
        {
            var page = await catalog.FindAsync(text, append ? cursor : null, token);
            if (request != catalogRequest || token.IsCancellationRequested) return;
            var rows = append ? choices.ToList() : [];
            rows.AddRange(page.Workflows.Select(item => new WorkflowChoice(item.Id, item.Name)));
            if (selectedId.Length > 0 && rows.All(row => row.Id != selectedId))
            {
                var selected = choices.Find(row => row.Id == selectedId) ?? await CurrentChoiceAsync(selectedId);
                if (request != catalogRequest || token.IsCancellationRequested) return;
                rows.Insert(0, selected);
            }
            DisplayChoices(text, page.NextCursor, rows, page.Workflows.Count == 0);
        }
        catch (OperationCanceledException)
        {
            // A newer query owns the workflow suggestions.
        }
        catch (Exception error)
        {
            if (request == catalogRequest) message.Text = error.Message;
        }
    }

    private void DisplayChoices(string text, string? nextCursor, List<WorkflowChoice> rows, bool emptyPage)
    {
        query = text;
        cursor = nextCursor;
        choices.Clear();
        choices.AddRange(rows.DistinctBy(row => row.Id));
        selecting = true;
        workflows.ItemsSource = choices.ToArray();
        workflows.SelectedItem = choices.Find(row => row.Id == selectedId);
        selecting = false;
        more.Visibility = cursor is null ? Visibility.Collapsed : Visibility.Visible;
        if (emptyPage && cursor is not null)
            message.Text = "No matches on these pages. Load more workflows or refine your search.";
        else if (choices.Count == 0)
            message.Text = "No published workflows match in this project.";
        else
            message.Text = "";
    }

    private async Task<WorkflowChoice> CurrentChoiceAsync(string id)
    {
        try
        {
            var saved = await catalog.GetAsync(id, token);
            return new(id, saved.Name);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return new(id, "Saved workflow · " + id);
        }
    }

    private async Task LoadVersionsAsync()
    {
        var request = ++versionRequest;
        var id = selectedId;
        versions.IsEnabled = false;
        versions.ItemsSource = null;
        try
        {
            var numbers = await catalog.VersionsAsync(id, token);
            if (request != versionRequest || token.IsCancellationRequested) return;
            selecting = true;
            versions.ItemsSource = numbers;
            if (selectedVersion is null && numbers.Length > 0) selectedVersion = numbers[0];
            versions.SelectedItem = selectedVersion;
            selecting = false;
            versions.IsEnabled = numbers.Length > 0;
            message.Text = selectedVersion is { } pin && !numbers.Contains(pin) ? $"Saved version {pin} is unavailable." : "";
        }
        catch (OperationCanceledException)
        {
            // A different workflow may already own the version picker.
        }
        catch (Exception error)
        {
            if (request == versionRequest) message.Text = error.Message;
        }
    }

    public void Apply(JsonObject row)
    {
        if (selectedId.Length == 0 || selectedVersion is null) throw new FormatException("Choose a child workflow and a published version.");
        row["workflowId"] = selectedId;
        row["version"] = selectedVersion.Value;
    }
}
