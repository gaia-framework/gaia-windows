using Gaia.Sdk.Contracts.Models.Prompts.Api;
using GaiaDesktop.Shared.ViewModels.Prompts;
using Microsoft.UI.Xaml.Controls;
using System.Collections.Generic;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed partial class PromptVariableEditor : UserControl
{
    public PromptVariableEditor()
    {
        InitializeComponent();
    }

    public PromptVariableEditorViewModel ViewModel { get; } = new();

    public void Load(
        string promptName,
        IReadOnlyList<PromptContentPiece> content,
        IReadOnlyDictionary<string, string>? initialValues = null) =>
        ViewModel.Load(promptName, content, initialValues);
}
