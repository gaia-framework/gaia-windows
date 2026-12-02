using CommunityToolkit.Mvvm.ComponentModel;

namespace GaiaDesktop.Shared.ViewModels.Settings
{
    public sealed class ToolFunctionSelectionViewModel : ObservableObject
    {
        private readonly Action _selectionChanged;
        private bool _isSelected;

        public ToolFunctionSelectionViewModel(
            string functionName,
            string description,
            string toolId,
            string provider,
            bool isSelected,
            Action selectionChanged)
        {
            FunctionName = functionName;
            Description = description;
            ToolId = toolId;
            Provider = provider;
            _isSelected = isSelected;
            _selectionChanged = selectionChanged ?? throw new ArgumentNullException(nameof(selectionChanged));
        }

        public string FunctionName { get; }

        public string Description { get; }

        public string ToolId { get; }

        public string Provider { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (SetProperty(ref _isSelected, value))
                {
                    _selectionChanged();
                }
            }
        }
    }
}
