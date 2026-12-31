using System;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Workflows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class WorkflowsPage
{
    private CancellationTokenSource? searchLookup;
    private string submittedSearch = "";
    private bool clearSearchPending;
    private long searchGeneration;

    private async Task<bool> CancelSearchLookupAsync()
    {
        var generation = ++searchGeneration;
        if (searchLookup is { } request) await request.CancelAsync();

        return generation == searchGeneration;
    }

    private async Task ClearSubmittedSearchAsync(CancellationToken token)
    {
        await model.SearchAsync("", token);
        submittedSearch = "";
    }

    private async Task<bool> CanLeaveDraftAsync(CancellationToken token)
    {
        if (!model.HasUnsavedChanges()) return true;
        var body = new TextBlock { Text = "The current draft has unsaved changes.", TextWrapping = TextWrapping.Wrap };
        return await Show("Leave this draft?", body, "Discard changes", null, token, "Keep editing") == ContentDialogResult.Primary;
    }

    private void SearchStatus(string text)
    {
        SearchMessage.Text = text;
        SearchMessage.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void WorkflowSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput || lifetime is not { } session) return;
        if (!await CancelSearchLookupAsync() || session != lifetime) return;

        var text = sender.Text.Trim();
        SearchStatus("");
        sender.ItemsSource = null;
        if (text.Length == 0)
        {
            if (model.Busy) clearSearchPending = true;
            else if (submittedSearch.Length > 0) await Act(ClearSubmittedSearchAsync);
            return;
        }
        if (text.Length > 160)
        {
            SearchStatus("Use 160 characters or fewer.");
            return;
        }

        using var request = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        searchLookup = request;
        try
        {
            await Task.Delay(220, request.Token);
            var page = await model.FindWorkflowsAsync(text, request.Token);
            request.Token.ThrowIfCancellationRequested();
            sender.ItemsSource = page.Workflows;
            sender.IsSuggestionListOpen = page.Workflows.Count > 0 && HasSearchFocus(sender);
            if (page.Workflows.Count == 0) SearchStatus("No workflows match this search.");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The next query owns the search results.
        }
        catch (Exception error) { SearchStatus("Could not search workflows. " + error.Message); }
        finally { if (ReferenceEquals(searchLookup, request)) searchLookup = null; }
    }

    private static bool HasSearchFocus(AutoSuggestBox search)
    {
        var focused = FocusManager.GetFocusedElement(search.XamlRoot) as DependencyObject;
        for (var part = focused; part is not null; part = VisualTreeHelper.GetParent(part))
            if (ReferenceEquals(part, search)) return true;
        return false;
    }

    private async void SearchWorkflows(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (!await CancelSearchLookupAsync()) return;

        sender.IsSuggestionListOpen = false;
        var query = args.QueryText.Trim();
        await Act(async token =>
        {
            if (args.ChosenSuggestion is Workflow choice && choice.Id != model.Current?.Id)
            {
                if (!await CanLeaveDraftAsync(token)) return;
                await OpenSelectedWorkflowAsync(choice.Id, token);
            }
            await model.SearchAsync(query, token);
            submittedSearch = query;
            SearchStatus(model.Items.Count == 0 ? "No workflows match this search." : "");
        });
    }
}
