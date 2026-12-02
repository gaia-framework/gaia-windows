using Gaia.Sdk.Contracts.Models.Assistants;
using Gaia.Sdk.Contracts;
using System;
using System.Collections.Generic;

namespace GaiaDesktop.Shared.ViewModels
{
    public class AssistantViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private string _id;
        private string _name;
        private string _description;
        private string _model;
        private string _instructions;
        private string? _instructionsId;
        private string _type;
        private DateTime _createdAt;
        private string? _externalId;
        private string? _createdBy;
        private List<AssistantToolReference>? _tools;
        private DelegationSettings? _delegation;

        public AssistantViewModel(Assistant assistant)
        {
            _delegation = assistant.Delegation;
            _id = assistant.Id;
            _name = assistant.Name;
            _description = assistant.Description;
            _model = assistant.Model;
            _instructions = assistant.Instructions;
            _instructionsId = assistant.InstructionsId;
            _type = assistant.Type;
            _createdAt = assistant.CreatedAt;
            _externalId = assistant.ExternalId;
            _createdBy = assistant.CreatedBy;
            _tools = assistant.Tools ?? new List<AssistantToolReference>();
        }

        public DelegationSettings? Delegation
        {
            get => _delegation;
            set => SetProperty(ref _delegation, value);
        }

        public string Id
        {
            get => _id;
            set => SetProperty(ref _id, value);
        }

        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }

        public string Description
        {
            get => _description;
            set
            {
                if (SetProperty(ref _description, value))
                {
                    OnPropertyChanged(nameof(HasDescription));
                }
            }
        }

        public string Model
        {
            get => _model;
            set => SetProperty(ref _model, value);
        }

        public string Instructions
        {
            get => _instructions;
            set => SetProperty(ref _instructions, value);
        }

        public string? InstructionsId
        {
            get => _instructionsId;
            set => SetProperty(ref _instructionsId, value);
        }

        public string Type
        {
            get => _type;
            set => SetProperty(ref _type, value);
        }

        public DateTime CreatedAt
        {
            get => _createdAt;
            set => SetProperty(ref _createdAt, value);
        }

        public string? ExternalId
        {
            get => _externalId;
            set => SetProperty(ref _externalId, value);
        }

        public string? CreatedBy
        {
            get => _createdBy;
            set => SetProperty(ref _createdBy, value);
        }

        public List<AssistantToolReference>? Tools
        {
            get => _tools;
            set
            {
                if (SetProperty(ref _tools, value))
                {
                    OnPropertyChanged(nameof(ToolCount));
                    OnPropertyChanged(nameof(ToolSummary));
                }
            }
        }

        public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

        public int ToolCount => Tools?.Count ?? 0;

        public string ToolSummary => ToolCount switch
        {
            0 => "No tools",
            1 => "1 tool",
            _ => $"{ToolCount} tools",
        };

        public void UpdateFromAssistant(Assistant assistant)
        {
            Delegation = assistant.Delegation;
            Id = assistant.Id;
            Name = assistant.Name;
            Description = assistant.Description;
            Model = assistant.Model;
            Instructions = assistant.Instructions;
            InstructionsId = assistant.InstructionsId;
            Type = assistant.Type;
            CreatedAt = assistant.CreatedAt;
            ExternalId = assistant.ExternalId;
            CreatedBy = assistant.CreatedBy;
            Tools = assistant.Tools ?? new List<AssistantToolReference>();

            // Notify the UI that all properties have been updated
            OnPropertyChanged(string.Empty);
        }

        public Assistant ToAssistant()
        {
            return new Assistant
            {
                Delegation = this.Delegation,
                Id = this.Id,
                Name = this.Name,
                Description = this.Description,
                Model = this.Model,
                Instructions = this.Instructions,
                InstructionsId = this.InstructionsId,
                Type = this.Type,
                CreatedAt = this.CreatedAt,
                ExternalId = this.ExternalId,
                CreatedBy = this.CreatedBy,
                Tools = this.Tools ?? new List<AssistantToolReference>()
            };
        }
    }
}
