using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.Settings
{
    public sealed class ToolGroupSelectionViewModel
    {
        public ToolGroupSelectionViewModel(
            string name,
            string description,
            string provider,
            IEnumerable<ToolFunctionSelectionViewModel> functions)
        {
            Name = name;
            Description = description;
            Provider = provider;
            Functions = new ObservableCollection<ToolFunctionSelectionViewModel>(functions);
        }

        public string Name { get; }

        public string Description { get; }

        public string Provider { get; }

        public ObservableCollection<ToolFunctionSelectionViewModel> Functions { get; }
    }
}
