using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Models.Prompts.Api;
using GaiaDesktop.Shared.Models.Prompts.Api;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace GaiaDesktop.Shared.ViewModels.Prompts
{
    public sealed class PromptVariableEditorViewModel : ObservableObject
    {
        private IReadOnlyList<PromptContentPiece> _content = Array.Empty<PromptContentPiece>();
        private string _promptName = string.Empty;

        public ObservableCollection<PromptVariableValueViewModel> Variables { get; } = new();

        public string PromptName
        {
            get => _promptName;
            private set => SetProperty(ref _promptName, value);
        }

        public bool HasVariables => Variables.Count > 0;

        public int VariableCount => Variables.Count;

        public bool IsComplete => Variables.All(variable => !variable.IsMissing);

        public string Preview => PromptTemplate.Render(_content, GetValues()).Text;

        public IReadOnlyDictionary<string, string> GetValues() =>
            Variables.ToDictionary(variable => variable.Name, variable => variable.Value, StringComparer.Ordinal);

        public void Load(
            string promptName,
            IReadOnlyList<PromptContentPiece> content,
            IReadOnlyDictionary<string, string>? initialValues = null)
        {
            PromptName = promptName ?? string.Empty;
            _content = content ?? Array.Empty<PromptContentPiece>();

            foreach (var variable in Variables)
                variable.PropertyChanged -= Variable_PropertyChanged;

            Variables.Clear();
            foreach (var name in PromptTemplate.ExtractVariables(_content))
            {
                string? initialValue = null;
                initialValues?.TryGetValue(name, out initialValue);
                var variable = new PromptVariableValueViewModel(name, initialValue);
                variable.PropertyChanged += Variable_PropertyChanged;
                Variables.Add(variable);
            }

            NotifyEditorStateChanged();
        }

        private void Variable_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(PromptVariableValueViewModel.Value)
                or nameof(PromptVariableValueViewModel.IsMissing))
            {
                NotifyEditorStateChanged();
            }
        }

        private void NotifyEditorStateChanged()
        {
            OnPropertyChanged(nameof(HasVariables));
            OnPropertyChanged(nameof(VariableCount));
            OnPropertyChanged(nameof(IsComplete));
            OnPropertyChanged(nameof(Preview));
        }
    }
}
