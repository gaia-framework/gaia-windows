using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Contracts.Models.Memories;
using Gaia.Sdk.Projects;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Memories;
using GaiaDesktop.Shared.ViewModels.Settings;
using GaiaDesktop.WinUI.Common.Converters;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public enum MemorySection { Preferences, Learned, Saved }

public sealed partial class MemoryManagementDialog : ContentDialog
{
    private MemoryItem? _selectedMemory;
    private LearnedMemory? _editingLearned;
    private string? _forgetLearnedId;
    private bool _mutationInProgress;
    private bool _updatingLearning;
    private string? _learnedCursor;
    private Control? _returnFocus;

    public MemorySettingsViewModel ViewModel { get; }

    private readonly ProjectsClient _projects;
    private readonly SelectorBarItem _initialSection;

    public MemoryManagementDialog(MemorySettingsViewModel viewModel, ProjectsClient projects, MemorySection section = MemorySection.Preferences)
    {
        ViewModel = viewModel;
        _projects = projects;
        InitializeComponent();
        _initialSection = section switch
        {
            MemorySection.Learned => LearnedTab,
            MemorySection.Saved => SavedTab,
            _ => PreferencesTab
        };
    }

    private void OnSectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (PreferencesPane is null || SavedPane is null || LearnedPane is null || SavedPaging is null) return;
        PreferencesPane.Visibility = sender.SelectedItem == PreferencesTab ? Visibility.Visible : Visibility.Collapsed;
        LearnedPane.Visibility = sender.SelectedItem == LearnedTab ? Visibility.Visible : Visibility.Collapsed;
        SavedPane.Visibility = sender.SelectedItem == SavedTab ? Visibility.Visible : Visibility.Collapsed;
        SavedPaging.Visibility = SavedPane.Visibility;
        if (!_mutationInProgress) HideInlineActions();
    }

    private async void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        MemorySections.SelectedItem = _initialSection;
        SavedPaging.Visibility = SavedPane.Visibility;
        HideInlineActions();
        MemoryFooter.Visibility = Visibility.Collapsed;
        LearningProgress.Visibility = Visibility.Visible;
        await Task.WhenAll(LoadScopesAsync(), ViewModel.PrepareForManagerAsync(), ViewModel.LoadRecallPreferenceAsync());
        if (!IsLoaded) return;

        SavedItems.ItemsSource = ViewModel.Memories;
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
            var labels = (MemoryMetadataConverter)Resources["MemoryMetadata"];
            foreach (var project in projects)
            {
                labels.ProjectNames[project.Id] = project.Name;
                choices.Add(new ScopeChoice(project.Id, project.Name));
            }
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
        }
        catch
        {
            if (_learnedCursor == cursor) LearningError.Text = "Could not load older memories.";
        }
        finally { OlderLearned.IsEnabled = true; }
    }

    private void ResetLearnedRows()
    {
        _learnedCursor = null;
        LearnedItems.ItemsSource = null;
        OlderLearned.Visibility = Visibility.Collapsed;
        NoLearned.Visibility = Visibility.Collapsed;
        LearningError.Text = string.Empty;
    }

    private async Task RefreshLearningAsync()
    {
        _updatingLearning = true;
        ResetLearnedRows();
        MemoryFooter.Visibility = Visibility.Collapsed;
        LearningProgress.Visibility = Visibility.Visible;
        FreshDefaultToggle.IsEnabled = false;
        LearningToggle.IsEnabled = false;
        var freshLoaded = false;
        var learningLoaded = false;
        try
        {
            FreshDefaultToggle.IsOn = (await ViewModel.GetChatDefaultAsync()).Fresh;
            freshLoaded = true;
            var preference = await ViewModel.GetLearningAsync();
            bool historyOff = ViewModel.RecallAvailable && !ViewModel.RecallEnabled;
            NoLearned.Text = historyOff
                ? "Learned memories are hidden. Turn on Reference conversation history in Memory settings to use them."
                : "No learned memories yet.";
            HistoryNotice.Visibility = historyOff ? Visibility.Visible : Visibility.Collapsed;
            OrganizeControls.Visibility = preference.Enabled && preference.Available && !historyOff ? Visibility.Visible : Visibility.Collapsed;
            LearningToggle.IsOn = preference.Enabled;
            learningLoaded = preference.Enabled || preference.Available;
            if (historyOff)
            {
                NoLearned.Visibility = Visibility.Visible;
                return;
            }

            var page = await ViewModel.ListLearnedAsync();
            LearnedItems.ItemsSource = page.Memories;
            NoLearned.Visibility = page.Memories.Count != 0 ? Visibility.Collapsed : Visibility.Visible;
            _learnedCursor = page.NextCursor;
            OlderLearned.Visibility = _learnedCursor is null ? Visibility.Collapsed : Visibility.Visible;
        }
        catch { LearningError.Text = "Could not load learned memories."; }
        finally
        {
            FreshDefaultToggle.IsEnabled = freshLoaded;
            LearningToggle.IsEnabled = learningLoaded;
            _updatingLearning = false;
            LearningProgress.Visibility = Visibility.Collapsed;
            UpdateFooter();
        }
    }

    private async void OnFreshDefaultToggled(object sender, RoutedEventArgs args)
    {
        if (_updatingLearning || !FreshDefaultToggle.IsEnabled) return;
        await UpdateLearningAsync(
            () => ViewModel.SetChatDefaultAsync(FreshDefaultToggle.IsOn),
            "Could not confirm the default for new chats.");
    }

    private async void OnLearningToggled(object sender, RoutedEventArgs args)
    {
        if (_updatingLearning || !LearningToggle.IsEnabled) return;
        await UpdateLearningAsync(
            () => ViewModel.SetLearningAsync(LearningToggle.IsOn),
            "Could not update background learning.");
    }

    private async Task UpdateLearningAsync(Func<Task> update, string error)
    {
        if (_mutationInProgress || _updatingLearning) return;
        _mutationInProgress = true;
        MemorySections.IsEnabled = false;
        PreferencesPane.IsEnabled = false;
        LearnedPane.IsEnabled = false;
        MemoryFooter.Visibility = Visibility.Collapsed;
        LearningProgress.Visibility = Visibility.Visible;
        try
        {
            await update();
            await RefreshLearningAsync();
        }
        catch
        {
            await RefreshLearningAsync();
            LearningError.Text = error;
        }
        finally
        {
            _mutationInProgress = false;
            MemorySections.IsEnabled = true;
            PreferencesPane.IsEnabled = true;
            LearnedPane.IsEnabled = true;
        }
    }

    private async void OnOpenSource(object sender, RoutedEventArgs args)
    {
        if (sender is not Button button || _mutationInProgress || InlineHost.Visibility == Visibility.Visible) return;
        var source = button.Tag;
        var (conversationId, messageId) = source switch
        {
            LearnedMemory memory => (memory.ConversationId, memory.MessageId),
            MemorySupport support => (support.ConversationId, support.MessageId),
            _ => (null, null)
        };
        if (string.IsNullOrWhiteSpace(conversationId) || string.IsNullOrWhiteSpace(messageId)) return;

        button.IsEnabled = false;
        try
        {
            var services = App.Current.ServiceHost.Services;
            var conversation = await services.GetRequiredService<IConversationService>()
                .GetConversationByIdAsync(conversationId);
            if (!button.IsLoaded || !ReferenceEquals(button.Tag, source) || MemorySections.SelectedItem != LearnedTab
                || _mutationInProgress || InlineHost.Visibility == Visibility.Visible) return;
            if (conversation is null)
            {
                LearningError.Text = "The source conversation is unavailable.";
                return;
            }

            services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.ChatPage,
                new IdentitySourceTarget(ConversationDto.FromConversation(conversation), messageId));
            Hide();
        }
        catch (Exception)
        {
            LearningError.Text = "Could not open the source conversation.";
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private async void OnPinLearned(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: LearnedMemory item }) return;
        await UpdateLearningAsync(
            () => ViewModel.ChangeLearnedAsync(item.Id, new(Pinned: !item.Pinned)),
            "Could not change pin.");
    }

    private async void OnCompleteLearned(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: LearnedMemory item } || !item.CanComplete) return;
        await UpdateLearningAsync(
            () => ViewModel.ChangeLearnedAsync(item.Id, new(State: "completed")),
            "Could not complete this commitment.");
    }

    private void OnEditLearned(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: LearnedMemory item } || _mutationInProgress) return;
        _selectedMemory = null;
        _editingLearned = item;
        EditTitle.Text = "Correct learned memory";
        EditTextBox.Text = item.Quote;
        UpdateEditState();
        ShowInlineAction(EditPanel, sender);
        EditTextBox.Focus(FocusState.Programmatic);
    }

    private void OnForgetLearned(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: LearnedMemory item } || _mutationInProgress) return;
        _selectedMemory = null;
        _forgetLearnedId = item.Id;
        RemovalPreview.Text = item.Quote;
        DeleteTitle.Text = "Forget this learned memory?";
        DeleteDescription.Text = MemoryDisplay.ForgetWarning;
        ConfirmRemoval.Content = "Forget";
        ShowInlineAction(DeletePanel, sender);
        CancelRemoval.Focus(FocusState.Programmatic);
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
        EditTitle.Text = "Edit memory";
        EditTextBox.Text = memory.Content;
        UpdateEditState();
        ShowInlineAction(EditPanel, sender);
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
        if (_editingLearned is not null && !MemoryDisplay.CanCorrect(_editingLearned, content)) return;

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
        RemovalPreview.Text = memory.Content;
        DeleteTitle.Text = "Delete this saved memory?";
        DeleteDescription.Text = "This permanently removes the saved memory. Learned memories and conversations will stay.";
        ConfirmRemoval.Content = "Delete";
        ShowInlineAction(DeletePanel, sender);
        CancelRemoval.Focus(FocusState.Programmatic);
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
        if (_mutationInProgress || _updatingLearning) return;
        ClearConfirmationText.Text = MemoryDisplay.ClearWarning(!string.IsNullOrWhiteSpace(ViewModel.SearchText));
        ShowInlineAction(ClearPanel, sender);
        CancelClear.Focus(FocusState.Programmatic);
    }

    private async void OnConfirmClearClicked(object sender, RoutedEventArgs e)
    {
        if (_mutationInProgress) return;
        try
        {
            _mutationInProgress = true;
            if (await ViewModel.ClearAsync())
            {
                ResetLearnedRows();
                NoLearned.Visibility = Visibility.Visible;
                OrganizeStatus.Text = string.Empty;
                HideInlineActions();
            }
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

    private void OnContentSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (InlineHost is null) return;
        InlineHost.MaxHeight = Math.Max(80, args.NewSize.Height - MemorySections.ActualHeight - 48);
    }

    private void OnEditTextChanged(object sender, TextChangedEventArgs args)
    {
        if (SaveEdit is not null) UpdateEditState();
    }

    private void UpdateEditState()
    {
        var count = EditTextBox.Text.Trim().Length;
        var limit = _editingLearned is null ? EditTextBox.MaxLength : MemoryDisplay.LearnedCorrectionLimit;
        VerificationNotice.Visibility = _editingLearned is not null && MemoryDisplay.CorrectionRequiresVerification(_editingLearned)
            ? Visibility.Visible
            : Visibility.Collapsed;
        SaveEdit.IsEnabled = _editingLearned is null ? count > 0 : MemoryDisplay.CanCorrect(_editingLearned, EditTextBox.Text);
        EditLength.Text = $"{count} / {limit}";
        SetEditError(count > limit ? $"Shorten the correction to {limit} characters or fewer." : null);
    }

    private void OnActionPreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Escape || InlineHost.Visibility != Visibility.Visible) return;
        args.Handled = true;
        if (!_mutationInProgress) HideInlineActions();
    }

    private void ShowInlineAction(FrameworkElement panel, object sender)
    {
        _returnFocus = sender as Control;
        InlineHost.Visibility = Visibility.Visible;
        InlineHost.ChangeView(null, 0, null, true);
        MemoryFooter.Visibility = Visibility.Collapsed;
        MemorySections.IsEnabled = false;
        LearnedPane.IsEnabled = false;
        SavedPane.IsEnabled = false;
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
        InlineHost.Visibility = Visibility.Collapsed;
        UpdateFooter();
        MemorySections.IsEnabled = true;
        LearnedPane.IsEnabled = true;
        SavedPane.IsEnabled = true;
        SetEditError(null);

        if (_returnFocus is not null && IsLoaded)
        {
            if (!_returnFocus.IsLoaded || !_returnFocus.Focus(FocusState.Programmatic))
                MemorySections.Focus(FocusState.Programmatic);
        }

        _returnFocus = null;
    }

    private void UpdateFooter()
    {
        MemoryFooter.Visibility = MemorySections.SelectedItem != PreferencesTab
            && LearningProgress.Visibility == Visibility.Collapsed
            && InlineHost.Visibility == Visibility.Collapsed
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    private void SetEditError(string? message)
    {
        EditErrorText.Text = message ?? string.Empty;
        EditErrorText.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }
}
