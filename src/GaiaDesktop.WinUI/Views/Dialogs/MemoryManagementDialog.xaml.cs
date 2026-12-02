using Gaia.Sdk.Contracts.Models.Memories;
using GaiaDesktop.Shared.Services.Memories;
using GaiaDesktop.Shared.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class MemoryManagementDialog : ContentDialog
{
    private MemoryItem? _selectedMemory;
    private bool _mutationInProgress;

    public MemorySettingsViewModel ViewModel { get; }

    public MemoryManagementDialog(MemorySettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    private async void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        HideInlineActions();
        await ViewModel.PrepareForManagerAsync();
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
        _selectedMemory = memory;
        EditTextBox.Text = memory.Content;
        SetEditError(null);
        ShowInlineAction(EditPanel);
        EditTextBox.Focus(FocusState.Programmatic);
    }

    private async void OnSaveEditClicked(object sender, RoutedEventArgs e)
    {
        if (_selectedMemory is null || _mutationInProgress) return;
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
            if (await ViewModel.UpdateAsync(_selectedMemory, content) is not null) HideInlineActions();
            else SetEditError("This memory could not be updated. Try again.");
        }
        catch (DuplicateMemoryException)
        {
            SetEditError("An identical memory already exists. Change the text or cancel.");
        }
        finally
        {
            _mutationInProgress = false;
        }
    }

    private void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_mutationInProgress) return;
        if ((sender as FrameworkElement)?.Tag is not MemoryItem memory) return;
        _selectedMemory = memory;
        ShowInlineAction(DeletePanel);
    }

    private async void OnConfirmDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_selectedMemory is null || _mutationInProgress) return;
        try
        {
            _mutationInProgress = true;
            if (await ViewModel.DeleteAsync(_selectedMemory)) HideInlineActions();
        }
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
