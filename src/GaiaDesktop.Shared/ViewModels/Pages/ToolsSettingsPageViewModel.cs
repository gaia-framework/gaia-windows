using CommunityToolkit.Mvvm.ComponentModel;
using GaiaDesktop.Shared.Models.Chat.Interactive;
using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Shared.Models.Settings;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Tools;
using GaiaDesktop.Shared.ViewModels.Settings;
using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.Pages
{
    public sealed class ToolsSettingsPageViewModel : ObservableObject
    {
        public const string AllProvidersLabel = "All providers";

        private readonly IToolService _toolService;
        private readonly IUserSettingsService _userSettingsService;
        private readonly ILoggerService _loggerService;
        private readonly List<ToolGroupSelectionViewModel> _allGroups = [];
        private ObservableCollection<ToolGroupSelectionViewModel> _visibleGroups = [];
        private ObservableCollection<string> _providerOptions = [AllProvidersLabel];
        private string _searchText = string.Empty;
        private string _selectedProvider = AllProvidersLabel;
        private string _errorMessage = string.Empty;
        private bool _isLoading;
        private int _selectedCount;

        public ToolsSettingsPageViewModel(
            IToolService toolService,
            IUserSettingsService userSettingsService,
            ILoggerService loggerService,
            InteractiveSession? interactive = null)
        {
            _interactive = interactive;
            _toolService = toolService ?? throw new ArgumentNullException(nameof(toolService));
            _userSettingsService = userSettingsService ?? throw new ArgumentNullException(nameof(userSettingsService));
            _loggerService = loggerService ?? throw new ArgumentNullException(nameof(loggerService));

            LoadCommand = new AsyncRelayCommand(LoadAsync);
            RetryCommand = LoadCommand;
        }

        private readonly InteractiveSession? _interactive;
        private bool _interactiveAvailable;

        public bool InteractiveAvailable
        {
            get => _interactiveAvailable;
            private set => SetProperty(ref _interactiveAvailable, value);
        }

        public int InteractiveMode
        {
            get => _interactive?.Mode ?? 0;
            set
            {
                if (!InteractiveAvailable || _interactive == null) return;
                _interactive.Mode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(InteractiveDescription));
            }
        }

        public string InteractiveDescription
        {
            get
            {
                if (IsLoading)
                    return "Checking availability…";

                if (!InteractiveAvailable)
                    return "This preview is unavailable for this account or server. Refresh to check again.";

                return InteractiveMode switch
                {
                    1 => "Select Interactive in the composer for one reply. Charts and controls can take an extra model turn.",
                    2 => "Supported models can add charts and controls to personal chats. This can take an extra model turn.",
                    _ => "Choose On request or Automatic to allow charts and controls in personal chats. Past answers stay available."
                };
            }
        }

        public IAsyncRelayCommand LoadCommand { get; }

        public bool ShowToolInvocations
        {
            get => _userSettingsService.Get<bool>(UserSettings.ShowToolInvocations);
            set { _userSettingsService.Set(UserSettings.ShowToolInvocations, value); OnPropertyChanged(); }
        }

        public IAsyncRelayCommand RetryCommand { get; }

        public ObservableCollection<ToolGroupSelectionViewModel> VisibleGroups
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
                    OnPropertyChanged(nameof(InteractiveDescription));
                }
            }
        }

        public int SelectedCount
        {
            get => _selectedCount;
            private set
            {
                if (SetProperty(ref _selectedCount, value))
                {
                    OnPropertyChanged(nameof(SelectedCountText));
                }
            }
        }

        public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

        public bool IsEmpty => !IsLoading && !HasError && VisibleGroups.Count == 0;

        public string SelectedCountText => SelectedCount switch
        {
            0 => "No functions selected",
            1 => "1 function selected",
            _ => $"{SelectedCount} functions selected",
        };

        public async Task LoadAsync()
        {
            IsLoading = true;
            InteractiveAvailable = false;
            ErrorMessage = string.Empty;

            try
            {
                var response = await _toolService.ListToolsAsync();
                if (response == null)
                {
                    _allGroups.Clear();
                    ApplyFilter();
                    ErrorMessage = "Tools are unavailable. Check your connection and try again.";
                    return;
                }

                InteractiveAvailable = _interactive != null && await _interactive.DiscoverAsync(true, response);
                OnPropertyChanged(nameof(InteractiveMode));

                var selectedNames = ParseSelectedFunctionNames(
                    _userSettingsService.Get<string>(UserSettings.SelectedTools));

                _allGroups.Clear();
                foreach (var tool in response.Tools.Where(t => InteractiveTools.Regular(t.Id)).OrderBy(tool => tool.Id, StringComparer.CurrentCultureIgnoreCase))
                {
                    var functions = tool.Functions.Where(f => InteractiveTools.Regular(f.Name))
                        .OrderBy(function => function.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(function => new ToolFunctionSelectionViewModel(
                            function.Name,
                            function.Description,
                            tool.Id,
                            tool.Provider,
                            selectedNames.Contains(function.Name),
                            PersistSelection));

                    _allGroups.Add(new ToolGroupSelectionViewModel(
                        tool.Id,
                        tool.Description,
                        tool.Provider,
                        functions));
                }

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

                SelectedCount = _allGroups.SelectMany(group => group.Functions).Count(function => function.IsSelected);
                ApplyFilter();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to load tool settings.");
                _allGroups.Clear();
                ApplyFilter();
                ErrorMessage = "Tools are unavailable. Check your connection and try again.";
            }
            finally
            {
                IsLoading = false;
                OnPropertyChanged(nameof(IsEmpty));
            }
        }

        private void ApplyFilter()
        {
            var search = SearchText.Trim();
            var filterProvider = !string.Equals(SelectedProvider, AllProvidersLabel, StringComparison.OrdinalIgnoreCase);
            var visible = new List<ToolGroupSelectionViewModel>();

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
                    visible.Add(new ToolGroupSelectionViewModel(
                        group.Name,
                        group.Description,
                        group.Provider,
                        functions));
                }
            }

            VisibleGroups = new ObservableCollection<ToolGroupSelectionViewModel>(visible);
        }

        private void PersistSelection()
        {
            var selectedNames = _allGroups
                .SelectMany(group => group.Functions)
                .Where(function => function.IsSelected)
                .Select(function => function.FunctionName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            SelectedCount = selectedNames.Count;
            _userSettingsService.Set(UserSettings.SelectedTools, string.Join(',', selectedNames));
        }

        private static HashSet<string> ParseSelectedFunctionNames(string? csv)
        {
            return (csv ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.Ordinal);
        }

        private static bool Matches(string value, string search)
        {
            return string.IsNullOrEmpty(search)
                || value.Contains(search, StringComparison.CurrentCultureIgnoreCase);
        }
    }
}
