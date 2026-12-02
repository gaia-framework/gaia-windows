using Gaia.Sdk.Contracts.Models.Prompts.Api;
using GaiaDesktop.Shared.ViewModels.Prompts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class DefaultPromptDialog : ContentDialog
{
    private readonly string? _currentPromptId;
    private readonly IReadOnlyDictionary<string, string> _currentValues;

    public DefaultPromptDialog(
        IReadOnlyList<ApiPrompt> prompts,
        string? currentPromptId,
        IReadOnlyDictionary<string, string> currentValues)
    {
        ArgumentNullException.ThrowIfNull(prompts);
        ArgumentNullException.ThrowIfNull(currentValues);

        _currentPromptId = currentPromptId;
        _currentValues = currentValues;

        InitializeComponent();
        VariableEditor.ViewModel.PropertyChanged += VariableEditor_PropertyChanged;
        PromptPicker.ItemsSource = prompts;
        PromptPicker.IsEnabled = prompts.Count > 0;
        EmptyPromptsPanel.Visibility = prompts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        IsSecondaryButtonEnabled = !string.IsNullOrWhiteSpace(currentPromptId);
        PromptPicker.SelectedItem = prompts.FirstOrDefault(prompt =>
            string.Equals(prompt.Id, currentPromptId, StringComparison.Ordinal));
        UpdateEditor();
    }

    public ApiPrompt? SelectedPrompt => PromptPicker.SelectedItem as ApiPrompt;

    public IReadOnlyDictionary<string, string> ResultValues => VariableEditor.ViewModel.GetValues();

    private void PromptPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateEditor();
    }

    private void VariableEditor_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PromptVariableEditorViewModel.IsComplete))
            UpdatePrimaryButton();
    }

    private void UpdateEditor()
    {
        var prompt = SelectedPrompt;
        PromptEditorPanel.Visibility = prompt == null ? Visibility.Collapsed : Visibility.Visible;
        NoSelectionText.Visibility = prompt == null ? Visibility.Visible : Visibility.Collapsed;

        if (prompt == null)
        {
            PromptPreviewTitle.Text = string.Empty;
            UpdatePrimaryButton();
            return;
        }

        var initialValues = string.Equals(prompt.Id, _currentPromptId, StringComparison.Ordinal)
            ? _currentValues
            : null;

        PromptPreviewTitle.Text = prompt.Name;
        VariableEditor.Load(prompt.Name, prompt.Content, initialValues);
        DefaultValuesGuidance.Visibility = VariableEditor.ViewModel.HasVariables
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdatePrimaryButton();
    }

    private void UpdatePrimaryButton()
    {
        IsPrimaryButtonEnabled = SelectedPrompt != null && VariableEditor.ViewModel.IsComplete;
    }
}
