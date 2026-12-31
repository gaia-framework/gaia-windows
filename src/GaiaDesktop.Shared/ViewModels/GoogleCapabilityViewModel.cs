using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Models.Integrations;

namespace GaiaDesktop.Shared.ViewModels;

public partial class GoogleCapabilityViewModel : ObservableObject
{
    private readonly bool _savedEnabled;

    public GoogleCapabilityViewModel(IntegrationCapability capability, bool enabled = false, bool? granted = null, string providerName = "Google")
    {
        Id = capability.Id;
        Name = capability.Name;
        Description = capability.Description;
        _savedEnabled = enabled;
        // The status describes the canonical saved state, independently of checkbox edits.
        if (granted.HasValue)
            StatusText = $"Saved access: {(enabled ? "Enabled" : "Off")} · {providerName} permission: {(granted.Value ? "Granted" : "Not granted")}";
        else
            StatusText = string.Empty;
        IsSelected = enabled;
    }

    public string Id { get; }

    public string Name { get; }

    public string Description { get; }

    public string StatusText { get; }

    public bool HasStatus => StatusText.Length > 0;

    internal bool SavedEnabled => _savedEnabled;

    public bool HasUnsavedChanges => HasStatus && IsSelected != _savedEnabled;

    [ObservableProperty]
    private bool isSelected;

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(HasUnsavedChanges));
    }
}
