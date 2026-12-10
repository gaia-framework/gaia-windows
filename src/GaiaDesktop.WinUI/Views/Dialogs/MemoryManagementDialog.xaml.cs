using System.Collections.Generic;
using System.Linq;
using Gaia.Sdk.Projects;

using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Models.Memories;
using GaiaDesktop.Shared.Services.Memories;
using GaiaDesktop.Shared.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class MemoryManagementDialog : ContentDialog
{
    private MemoryItem? _selectedMemory;
    private LearnedMemory? _editingLearned;
    private string? _forgetLearnedId;
    private bool _mutationInProgress;

    public MemorySettingsViewModel ViewModel { get; }

    private readonly ProjectsClient _projects;
    public MemoryManagementDialog(MemorySettingsViewModel viewModel, ProjectsClient projects)
    {
        ViewModel = viewModel;
        _projects = projects;
        InitializeComponent();
    }

    private void OnSectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (PreferencesPane is null || SavedPane is null || LearnedPane is null) return;
        PreferencesPane.Visibility = sender.SelectedItem == PreferencesTab ? Visibility.Visible : Visibility.Collapsed;
        LearnedPane.Visibility = sender.SelectedItem == LearnedTab ? Visibility.Visible : Visibility.Collapsed;
        SavedPane.Visibility = sender.SelectedItem == SavedTab ? Visibility.Visible : Visibility.Collapsed;
        if (!_mutationInProgress) HideInlineActions();
    }

    private async void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        HideInlineActions();
        await ViewModel.PrepareForManagerAsync();
        await RefreshLearningAsync();
    }

    public sealed record ScopeChoice(string? Id, string Name);
    private async Task LoadScopesAsync()
    {
        var choices = new List<ScopeChoice> { new(null, "Personal") };
        var loadFailed = false;
        try
        {
            var projects = await _projects.ListAsync(default);
            choices.AddRange(projects.Select(project => new ScopeChoice(project.Id, project.Name)));
        }
        catch
        {
            loadFailed = true;
        }

        OrganizeScope.ItemsSource = choices;
        OrganizeScope.SelectedIndex = 0;
        if (loadFailed)
            OrganizeStatus.Text = "Could not load projects. Reopen Memory to try again.";
    }

    private void OnScopeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (OrganizeStatus is not null) OrganizeStatus.Text = string.Empty;
    }

    private async void OnOrganize(object sender, RoutedEventArgs args)
    {
        if (OrganizeScope.SelectedItem is not ScopeChoice scope) return;
        OrganizeButton.IsEnabled = OrganizeScope.IsEnabled = false;
        OrganizeStatus.Text = string.Empty;
        try {
            var receipt = await ViewModel.OrganizeAsync(scope.Id);
            var result = receipt.Queued switch
            {
                0 => "No pending memories.",
                1 => "1 pending memory prioritized.",
                _ => $"{receipt.Queued} pending memories prioritized."
            };
            OrganizeStatus.Text = $"{scope.Name} · {result}";
        } catch { OrganizeStatus.Text = "Could not organize memories."; }
        finally { OrganizeButton.IsEnabled = OrganizeScope.IsEnabled = true; }
    }
    private string? _learnedCursor;
    private async void OnOlderLearned(object sender, RoutedEventArgs args)
    {
        var cursor = _learnedCursor;
        if (cursor is null) return;
        OlderLearned.IsEnabled = false;
        try {
            var page = await ViewModel.ListLearnedAsync(cursor);
            if (_learnedCursor != cursor) return;
            LearnedItems.ItemsSource = ((IEnumerable<LearnedMemory>?)LearnedItems.ItemsSource ?? []).Concat(page.Memories).DistinctBy(row => row.Id).ToList();
            _learnedCursor = page.NextCursor;
            OlderLearned.Visibility = _learnedCursor is null ? Visibility.Collapsed : Visibility.Visible;
        } catch { LearningError.Text = "Could not load older memories."; }
        finally { OlderLearned.IsEnabled = true; }
    }

    private bool _updatingLearning;
    private async Task RefreshLearningAsync()
    {
        _updatingLearning = true;
        try
        {
            FreshDefaultToggle.IsOn = (await ViewModel.GetChatDefaultAsync()).Fresh;
            FreshDefaultToggle.IsEnabled = true;
            var preference = await ViewModel.GetLearningAsync();
            OrganizeControls.Visibility = preference.Enabled && preference.Available ? Visibility.Visible : Visibility.Collapsed;
            if (OrganizeControls.Visibility == Visibility.Visible && OrganizeScope.ItemsSource == null) await LoadScopesAsync();
            LearningToggle.IsOn = preference.Enabled;
            LearningToggle.IsEnabled = preference.Enabled || preference.Available;
            var page = await ViewModel.ListLearnedAsync();
            LearnedItems.ItemsSource = page.Memories;
            NoLearned.Visibility = page.Memories.Count != 0 ? Visibility.Collapsed : Visibility.Visible;
            _learnedCursor = page.NextCursor;
            OlderLearned.Visibility = _learnedCursor is null ? Visibility.Collapsed : Visibility.Visible;
            LearningError.Text = "";
        }
        catch { LearningError.Text = "Could not load learned memories."; }
        finally { _updatingLearning = false; }
    }

    private async void OnFreshDefaultToggled(object sender, RoutedEventArgs args)
    {
        if (_updatingLearning || !FreshDefaultToggle.IsEnabled) return;
        FreshDefaultToggle.IsEnabled = false;
        try { await ViewModel.SetChatDefaultAsync(FreshDefaultToggle.IsOn); await RefreshLearningAsync(); }
        catch { await RefreshLearningAsync(); LearningError.Text = "Could not confirm the default for new chats."; }
    }

    private async void OnLearningToggled(object sender, RoutedEventArgs args)
    {
        if (_updatingLearning || !LearningToggle.IsEnabled) return;
        LearningToggle.IsEnabled = false;
        try { await ViewModel.SetLearningAsync(LearningToggle.IsOn); await RefreshLearningAsync(); }
        catch { await RefreshLearningAsync(); LearningError.Text = "Could not update background learning."; }
    }

    private async void OnPinLearned(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: LearnedMemory item } button) return;
        button.IsEnabled = false;
        try { await ViewModel.ChangeLearnedAsync(item.Id, new(Pinned: !item.Pinned)); await RefreshLearningAsync(); }
        catch { button.IsEnabled = true; LearningError.Text = "Could not change pin."; }
    }

    private async void OnCompleteLearned(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: LearnedMemory item } button || !item.CanComplete) return;
        button.IsEnabled = false;
        try { await ViewModel.ChangeLearnedAsync(item.Id, new(State: "completed")); await RefreshLearningAsync(); }
        catch { button.IsEnabled = true; LearningError.Text = "Could not complete this commitment."; }
    }

    private void OnEditLearned(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: LearnedMemory item } || _mutationInProgress) return;
        _selectedMemory = null;
        _editingLearned = item;
        EditTextBox.Text = item.Quote;
        SetEditError(null);
        ShowInlineAction(EditPanel);
    }

    private void OnForgetLearned(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string id } || _mutationInProgress) return;
        _selectedMemory = null;
        _forgetLearnedId = id;
        DeleteTitle.Text = "Forget this learned memory?";
        DeleteDescription.Text = "GAIA will stop using this learned memory. The original conversation stays in your history.";
        ConfirmRemoval.Content = "Forget";
        ShowInlineAction(DeletePanel);
    }

    private void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (_mutationInProgress) args.Cancel = true;
    }

    private void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        ViewModel.CancelPendingRequests();
        HideInlineActions();
    }

    private void OnEditClicked(object sender, RoutedEventArgs e)
    {
        if (_mutationInProgress) return;
        if ((sender as FrameworkElement)?.Tag is not MemoryItem memory) return;
        _editingLearned = null;
        _selectedMemory = memory;
        EditTextBox.Text = memory.Content;
        SetEditError(null);
        ShowInlineAction(EditPanel);
        EditTextBox.Focus(FocusState.Programmatic);
    }

    private async void OnSaveEditClicked(object sender, RoutedEventArgs e)
    {
        if ((_selectedMemory is null && _editingLearned is null) || _mutationInProgress) return;
        var content = EditTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(content))
        {
            SetEditError("Memory content cannot be blank.");
            return;
        }

        try
        {
            _mutationInProgress = true;
            SetEditError(null);
            if (_editingLearned is not null)
            {
                await ViewModel.ChangeLearnedAsync(_editingLearned.Id, new(Content: content));
                _editingLearned = null;
                HideInlineActions();
                await RefreshLearningAsync();
                return;
            }
            if (await ViewModel.UpdateAsync(_selectedMemory!, content) is not null) HideInlineActions();
            else SetEditError("This memory could not be updated. Try again.");
        }
        catch (DuplicateMemoryException)
        {
            SetEditError("An identical memory already exists. Change the text or cancel.");
        }
        catch { SetEditError("Could not save this correction."); }
        finally
        {
            _mutationInProgress = false;
        }
    }

    private void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_mutationInProgress) return;
        if ((sender as FrameworkElement)?.Tag is not MemoryItem memory) return;
        _forgetLearnedId = null;
        _selectedMemory = memory;
        DeleteTitle.Text = "Delete this memory?";
        DeleteDescription.Text = "This permanently removes the memory and its search index.";
        ConfirmRemoval.Content = "Delete";
        ShowInlineAction(DeletePanel);
    }

    private async void OnConfirmDeleteClicked(object sender, RoutedEventArgs e)
    {
        if ((_selectedMemory is null && _forgetLearnedId is null) || _mutationInProgress) return;
        try
        {
            _mutationInProgress = true;
            if (_forgetLearnedId is string learnedId)
            {
                await ViewModel.ForgetLearnedAsync(learnedId);
                HideInlineActions();
                await RefreshLearningAsync();
            }
            else if (await ViewModel.DeleteAsync(_selectedMemory!)) HideInlineActions();
        }
        catch { LearningError.Text = "Could not remove this memory."; }
        finally
        {
            _mutationInProgress = false;
        }
    }

    private void OnClearClicked(object sender, RoutedEventArgs e)
    {
        if (_mutationInProgress) return;
        ClearConfirmationText.Text = $"This permanently deletes all {ViewModel.AllTotal} memories stored for your account.";
        ShowInlineAction(ClearPanel);
    }

    private async void OnConfirmClearClicked(object sender, RoutedEventArgs e)
    {
        if (_mutationInProgress) return;
        try
        {
            _mutationInProgress = true;
            if (await ViewModel.ClearAsync()) HideInlineActions();
        }
        finally
        {
            _mutationInProgress = false;
        }
    }

    private void OnCancelInlineAction(object sender, RoutedEventArgs e)
    {
        if (!_mutationInProgress) HideInlineActions();
    }

    private void ShowInlineAction(FrameworkElement panel)
    {
        EditPanel.Visibility = Visibility.Collapsed;
        DeletePanel.Visibility = Visibility.Collapsed;
        ClearPanel.Visibility = Visibility.Collapsed;
        panel.Visibility = Visibility.Visible;
    }

    private void HideInlineActions()
    {
        _forgetLearnedId = null;
        _editingLearned = null;
        _selectedMemory = null;
        EditPanel.Visibility = Visibility.Collapsed;
        DeletePanel.Visibility = Visibility.Collapsed;
        ClearPanel.Visibility = Visibility.Collapsed;
        SetEditError(null);
    }

    private void SetEditError(string? message)
    {
        EditErrorText.Text = message ?? string.Empty;
        EditErrorText.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }
}
