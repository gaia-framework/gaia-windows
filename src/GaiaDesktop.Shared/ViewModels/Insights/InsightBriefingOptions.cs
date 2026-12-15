using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightBriefingOptions : ObservableObject
{
    private readonly int original;

    public InsightBriefingOptions(InsightContinuity data, InsightPreferences preferences, bool serviceAvailable)
    {
        CanEnable = serviceAvailable && preferences.Voice;
        original = data.SpokenBriefings switch
        {
            true when data.BriefingLength == "detailed" => 2,
            true => 1,
            _ => 0
        };
        Choice = original;
        Help = preferences switch
        {
            _ when !serviceAvailable => "Voice offers are disabled on this server.",
            { Voice: false } => "Spoken updates are inactive. Turn on Voice offers in Delivery settings first.",
            { DailyLimit: 0 } => "Voice offers are paused while your daily interruption limit is zero.",
            { Level: "minimal" } => "Voice offers are paused while your activity level is Minimal.",
            _ => "In an eligible personal call, GAIA asks before reading updates aloud. You can decline or interrupt. Fresh calls are excluded."
        };
    }

    public bool CanEnable { get; }

    public bool CanEdit => CanEnable || original != 0;

    public string Help { get; }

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
