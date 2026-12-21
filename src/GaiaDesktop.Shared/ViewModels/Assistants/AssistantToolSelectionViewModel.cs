using CommunityToolkit.Mvvm.ComponentModel;
using GaiaDesktop.Shared.Models.Chat.Interactive;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Models.Assistants;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Tools;
using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.Assistants
{
    public sealed class AssistantToolSelectionViewModel : ObservableObject
    {
        public const string AllProvidersLabel = "All providers";

        private readonly IToolService _toolService;
        private readonly ILoggerService _loggerService;
        private readonly List<AssistantToolGroupViewModel> _allGroups = [];
        private readonly List<string> _selectedNames = [];
        private readonly HashSet<string> _availableFunctionNames = new(StringComparer.Ordinal);
        private ObservableCollection<AssistantToolGroupViewModel> _visibleGroups = [];
        private ObservableCollection<string> _providerOptions = [AllProvidersLabel];
        private string _searchText = string.Empty;
        private string _selectedProvider = AllProvidersLabel;
        private string _errorMessage = string.Empty;
        private bool _isLoading;
        private bool _hasLoadedCatalog;

        public AssistantToolSelectionViewModel(IToolService toolService, ILoggerService loggerService)
        {
            _toolService = toolService ?? throw new ArgumentNullException(nameof(toolService));
            _loggerService = loggerService ?? throw new ArgumentNullException(nameof(loggerService));
            RetryCommand = new AsyncRelayCommand(() => LoadAsync());
        }

        public IAsyncRelayCommand RetryCommand { get; }

        public ObservableCollection<AssistantToolGroupViewModel> VisibleGroups
        {
            get => _visibleGroups;
            private set
            {
                if (SetProperty(ref _visibleGroups, value))
                {
                    OnPropertyChanged(nameof(IsEmpty));
                }
            }
        }

        public ObservableCollection<string> ProviderOptions
        {
            get => _providerOptions;
            private set => SetProperty(ref _providerOptions, value);
        }

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value ?? string.Empty))
                {
                    ApplyFilter();
                }
            }
        }

        public string SelectedProvider
        {
            get => _selectedProvider;
            set
            {
                if (SetProperty(ref _selectedProvider, string.IsNullOrWhiteSpace(value) ? AllProvidersLabel : value))
                {
                    ApplyFilter();
                }
            }
        }

        public string ErrorMessage
        {
            get => _errorMessage;
            private set
            {
                if (SetProperty(ref _errorMessage, value))
                {
                    OnPropertyChanged(nameof(HasError));
                    OnPropertyChanged(nameof(IsEmpty));
                }
            }
        }

        public bool IsLoading
        {
            get => _isLoading;
            private set
            {
                if (SetProperty(ref _isLoading, value))
                {
                    OnPropertyChanged(nameof(IsEmpty));
                    OnPropertyChanged(nameof(SummaryText));
                }
            }
        }

        public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

        public bool IsEmpty => !IsLoading && !HasError && VisibleGroups.Count == 0;

        public int SelectedCount => _selectedNames.Count;

        public string SelectedCountText => SelectedCount switch
        {
            0 => "No tools selected",
            1 => "1 tool selected",
            _ => $"{SelectedCount} tools selected",
        };

        public string SummaryText => IsLoading ? "Loading tools…" : SelectedCountText;

        public int UnavailableSelectionCount => _hasLoadedCatalog
            ? _selectedNames.Count(name => !_availableFunctionNames.Contains(name))
            : 0;

        public bool HasUnavailableSelections => UnavailableSelectionCount > 0;

        public string UnavailableSelectionText => UnavailableSelectionCount switch
        {
            1 => "One assigned tool is no longer in the current catalog. It will remain assigned unless you remove it later.",
            _ => $"{UnavailableSelectionCount} assigned tools are no longer in the current catalog. They will remain assigned.",
        };

        public async Task LoadAsync(IEnumerable<string>? selectedNames = null)
        {
            if (selectedNames != null)
            {
                _selectedNames.Clear();
                foreach (var name in selectedNames.Where(name => !string.IsNullOrWhiteSpace(name) && InteractiveTools.Regular(name)).Distinct(StringComparer.Ordinal))
                {
                    _selectedNames.Add(name);
                }
                NotifySelectionSummaryChanged();
            }

            IsLoading = true;
            ErrorMessage = string.Empty;

            // Give the WinUI dispatcher a render opportunity before the authenticated catalog call begins.
            await Task.Yield();

            try
            {
                var response = await _toolService.ListToolsAsync();
                if (response == null)
                {
                    ErrorMessage = "Tools are unavailable. Check your connection and try again.";
                    return;
                }

                _allGroups.Clear();
                _availableFunctionNames.Clear();
                foreach (var tool in response.Tools.Where(t => InteractiveTools.Regular(t.Id)).OrderBy(tool => tool.Id, StringComparer.CurrentCultureIgnoreCase))
                {
                    var functions = tool.Functions.Where(f => InteractiveTools.Regular(f.Name))
                        .OrderBy(function => function.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(function =>
                        {
                            _availableFunctionNames.Add(function.Name);
                            return new AssistantToolFunctionViewModel(
                                function.Name,
                                function.Description,
                                _selectedNames.Contains(function.Name, StringComparer.Ordinal),
                                OnFunctionSelectionChanged);
                        });

                    _allGroups.Add(new AssistantToolGroupViewModel(
                        tool.Id,
                        tool.Description,
                        tool.Provider,
                        functions));
                }

                _hasLoadedCatalog = true;
                ProviderOptions = new ObservableCollection<string>(
                    new[] { AllProvidersLabel }.Concat(
                        _allGroups
                            .Select(group => group.Provider)
                            .Where(provider => !string.IsNullOrWhiteSpace(provider))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .OrderBy(provider => provider, StringComparer.CurrentCultureIgnoreCase)));

                if (!ProviderOptions.Contains(SelectedProvider, StringComparer.OrdinalIgnoreCase))
                {
                    SelectedProvider = AllProvidersLabel;
                }

                ApplyFilter();
                NotifySelectionSummaryChanged();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to load assistant tools.");
                ErrorMessage = "Tools are unavailable. Check your connection and try again.";
            }
            finally
            {
                IsLoading = false;
            }
        }

        public List<AssistantToolReference> GetSelectedTools()
        {
            return _selectedNames.Where(InteractiveTools.Regular).Select(name => new AssistantToolReference { Name = name }).ToList();
        }

        private void OnFunctionSelectionChanged(string functionName, bool isSelected)
        {
            if (isSelected)
            {
                if (!_selectedNames.Contains(functionName, StringComparer.Ordinal))
                {
                    _selectedNames.Add(functionName);
                }
            }
            else
            {
                _selectedNames.RemoveAll(name => string.Equals(name, functionName, StringComparison.Ordinal));
            }

            NotifySelectionSummaryChanged();
        }

        private void NotifySelectionSummaryChanged()
        {
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(SelectedCountText));
            OnPropertyChanged(nameof(SummaryText));
            OnPropertyChanged(nameof(UnavailableSelectionCount));
            OnPropertyChanged(nameof(HasUnavailableSelections));
            OnPropertyChanged(nameof(UnavailableSelectionText));
        }

        private void ApplyFilter()
        {
            var search = SearchText.Trim();
            var filterProvider = !string.Equals(SelectedProvider, AllProvidersLabel, StringComparison.OrdinalIgnoreCase);
            var visible = new List<AssistantToolGroupViewModel>();

            foreach (var group in _allGroups)
            {
                if (filterProvider && !string.Equals(group.Provider, SelectedProvider, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var groupMatches = Matches(group.Name, search)
                    || Matches(group.Description, search)
                    || Matches(group.Provider, search);
                var functions = group.Functions
                    .Where(function => groupMatches
                        || Matches(function.FunctionName, search)
                        || Matches(function.Description, search))
                    .ToList();

                if (functions.Count > 0)
                {
                    visible.Add(new AssistantToolGroupViewModel(
                        group.Name,
                        group.Description,
                        group.Provider,
                        functions));
                }
            }

            VisibleGroups = new ObservableCollection<AssistantToolGroupViewModel>(visible);
        }

        private static bool Matches(string value, string search)
        {
            return string.IsNullOrEmpty(search)
                || value.Contains(search, StringComparison.CurrentCultureIgnoreCase);
        }
    }

    public sealed class AssistantToolGroupViewModel
    {
        public AssistantToolGroupViewModel(
            string name,
            string description,
            string provider,
            IEnumerable<AssistantToolFunctionViewModel> functions)
        {
            Name = name;
            Description = description;
            Provider = provider;
            Functions = new ObservableCollection<AssistantToolFunctionViewModel>(functions);
        }

        public string Name { get; }

        public string Description { get; }

        public string Provider { get; }

        public ObservableCollection<AssistantToolFunctionViewModel> Functions { get; }
    }

    public sealed class AssistantToolFunctionViewModel : ObservableObject
    {
        private readonly Action<string, bool> _selectionChanged;
        private bool _isSelected;

        public AssistantToolFunctionViewModel(
            string functionName,
            string description,
            bool isSelected,
            Action<string, bool> selectionChanged)
        {
            FunctionName = functionName;
            Description = description;
            _isSelected = isSelected;
            _selectionChanged = selectionChanged ?? throw new ArgumentNullException(nameof(selectionChanged));
        }

        public string FunctionName { get; }

        public string Description { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (SetProperty(ref _isSelected, value))
                {
                    _selectionChanged(FunctionName, value);
                }
            }
        }
    }
}
