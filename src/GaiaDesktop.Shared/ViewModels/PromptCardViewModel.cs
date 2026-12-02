using Gaia.Sdk.Contracts.Models.Prompts.Api;
using GaiaDesktop.Shared.Models.Prompts.Api;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Globalization;

namespace GaiaDesktop.Shared.ViewModels
{
    public sealed class PromptCardViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private string _id = "";
        private string _name = "";
        private string? _description;
        private DateTimeOffset _createdAt;
        private DateTimeOffset _updatedAt;
        private IReadOnlyList<PromptContentPiece> _content = Array.Empty<PromptContentPiece>();

        private string _template = "";

        private readonly ObservableCollection<string> _topVariables = new();
        private List<string> _allVariables = new();

        public PromptCardViewModel(ApiPrompt prompt)
        {
            Update(prompt);
        }

        public string Id
        {
            get => _id;
            private set => SetProperty(ref _id, value);
        }

        public string Name
        {
            get => _name;
            private set => SetProperty(ref _name, value);
        }

        public string? Description
        {
            get => _description;
            private set => SetProperty(ref _description, value);
        }

        public DateTimeOffset CreatedAt
        {
            get => _createdAt;
            private set => SetProperty(ref _createdAt, value);
        }

        public DateTimeOffset UpdatedAt
        {
            get => _updatedAt;
            private set => SetProperty(ref _updatedAt, value);
        }

        public IReadOnlyList<PromptContentPiece> ContentPieces
        {
            get => _content;
            private set => SetProperty(ref _content, value);
        }

        public string CreatedAtLabel =>
            CreatedAt == default ? "—" : CreatedAt.ToLocalTime().ToString("d", CultureInfo.CurrentCulture);

        public string TemplatePreview => _template;

        // Full list (used for tooltip / logic)
        public IReadOnlyList<string> Variables => _allVariables;

        // Show only top N chips on the card (keeps cards compact)
        public ObservableCollection<string> TopVariables => _topVariables;

        public int VariablesCount => _allVariables.Count;

        public bool HasVariables => _allVariables.Count > 0;

        public bool HasMoreVariables => _allVariables.Count > _topVariables.Count;

        public string MoreVariablesLabel => $"+{Math.Max(0, _allVariables.Count - _topVariables.Count)} more";

        public string VariablesTooltipString => string.Join(", ", _allVariables);

        public void Update(ApiPrompt prompt)
        {
            if (prompt == null) return;

            Id = prompt.Id;
            Name = prompt.Name;
            Description = prompt.Description;
            CreatedAt = prompt.CreatedAt;
            UpdatedAt = prompt.UpdatedAt;

            var content = prompt.Content ?? new List<PromptContentPiece>();
            ContentPieces = content.ToList();

            _template = PromptTemplate.Reconstruct(ContentPieces);

            _allVariables = PromptTemplate.ExtractVariables(ContentPieces).ToList();

            _topVariables.Clear();
            foreach (var v in _allVariables.Take(4))
                _topVariables.Add(v);

            OnPropertyChanged(nameof(TemplatePreview));
            OnPropertyChanged(nameof(Variables));
            OnPropertyChanged(nameof(TopVariables));
            OnPropertyChanged(nameof(VariablesCount));
            OnPropertyChanged(nameof(HasVariables));
            OnPropertyChanged(nameof(HasMoreVariables));
            OnPropertyChanged(nameof(MoreVariablesLabel));
            OnPropertyChanged(nameof(VariablesTooltipString));
            OnPropertyChanged(nameof(CreatedAtLabel));
        }
    }
}
