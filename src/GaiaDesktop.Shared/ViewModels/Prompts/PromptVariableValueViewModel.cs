using CommunityToolkit.Mvvm.ComponentModel;

namespace GaiaDesktop.Shared.ViewModels.Prompts
{
    public sealed class PromptVariableValueViewModel : ObservableObject
    {
        private string _value = string.Empty;

        public PromptVariableValueViewModel(string name, string? value = null)
        {
            Name = name;
            _value = value ?? string.Empty;
        }

        public string Name { get; }

        public string AutomationName => $"Value for {Name}";

        public string PlaceholderText => $"Enter {Name}";

        public string Value
        {
            get => _value;
            set
            {
                if (SetProperty(ref _value, value ?? string.Empty))
                {
                    OnPropertyChanged(nameof(IsMissing));
                    OnPropertyChanged(nameof(ValidationMessage));
                }
            }
        }

        public bool IsMissing => string.IsNullOrWhiteSpace(Value);

        public string ValidationMessage => IsMissing ? "A value is required." : string.Empty;
    }
}
