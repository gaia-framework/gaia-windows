using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Models.Realtime;

namespace GaiaDesktop.Shared.ViewModels.Voice;

public sealed record LiveToolOption(string Label, string? Mode);

public sealed class LiveToolHandlingViewModel : ObservableObject
{
    private readonly string? _fixedMode;
    private LiveToolOption? _selected;

    public LiveToolHandlingViewModel(VoiceModelDto? model = null)
    {
        _fixedMode = RealtimeProviderSelection.DelegationMode(model);
        var modes = model?.Capabilities.DelegationModes;

        // Older Live catalogs advertise a default without enumerating both modes.
        CanChoose = _fixedMode != null && (modes == null || (modes.Contains("client") && modes.Contains("responses")));
        _selected = Options[0];
    }

    public bool CanChoose { get; }

    public IReadOnlyList<LiveToolOption> Options { get; } =
    [
        new("Use default", null),
        new("GAIA (client)", "client"),
        new("Provider (Responses)", "responses")
    ];

    public LiveToolOption? Selected
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    // Omitting the override lets the backend apply the assistant or deployment default.
    public string? Mode => CanChoose ? Selected?.Mode : _fixedMode;
}
