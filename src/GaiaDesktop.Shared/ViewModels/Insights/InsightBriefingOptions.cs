using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightBriefingOptions : ObservableObject
{
    private readonly int original;

    public InsightBriefingOptions(InsightContinuity data, bool voice)
    {
        CanEnable = voice;
        original = data.SpokenBriefings != true ? 0 : data.BriefingLength == "detailed" ? 2 : 1;
        Choice = original;
    }

    public bool CanEnable { get; }

    public bool CanEdit => CanEnable || original != 0;

    public string Help => CanEnable
        ? "In an eligible personal call, GAIA asks before reading updates aloud. You can decline or interrupt. Fresh calls are excluded."
        : "Spoken updates are inactive. Turn on Voice offers in Delivery settings first.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    public partial int Choice { get; set; }

    public bool CanSave => Choice != original && (Choice == 0 || CanEnable && Choice is 1 or 2);

    public InsightLearningUpdate Update => new()
    {
        SpokenBriefings = Choice != 0,
        BriefingLength = Choice switch { 1 => "brief", 2 => "detailed", _ => null }
    };
}
