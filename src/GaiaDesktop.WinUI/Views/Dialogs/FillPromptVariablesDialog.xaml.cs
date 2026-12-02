using Gaia.Sdk.Contracts.Models.Prompts.Api;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class FillPromptVariablesDialog : ContentDialog
{
    public FillPromptVariablesDialog()
    {
        InitializeComponent();
        VariableEditor.ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    public IReadOnlyDictionary<string, string> ResultValues => VariableEditor.ViewModel.GetValues();

    public void Load(string promptName, IReadOnlyList<PromptContentPiece> content)
    {
        ArgumentNullException.ThrowIfNull(content);

        SubtitleText.Text = $"Enter the values used to start a new chat with “{promptName}”.";
        VariableEditor.Load(promptName, content);
        UpdatePrimaryButton();
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VariableEditor.ViewModel.IsComplete))
            UpdatePrimaryButton();
    }

    private void UpdatePrimaryButton()
    {
        IsPrimaryButtonEnabled = VariableEditor.ViewModel.HasVariables
            && VariableEditor.ViewModel.IsComplete;
    }
}
