using System.Text.Json.Serialization;

namespace GaiaDesktop.Shared.ViewModels.Companion;

public sealed record CompanionLine(string Speaker, string Text);
public sealed record CompanionPose(string Gesture, string Face);
public sealed record CompanionStep(string Gesture, string Face, string Mood, string Style, string Delivery, string? Phase = null)
{
    [JsonIgnore]
    public bool Valid => Label(Gesture) && Label(Face) && Label(Mood)
        && Style is "balanced" or "calm" or "lively"
        && Delivery is "natural" or "light" or "still" or "emphatic";

    private static bool Label(string? value) => value is { Length: > 0 and <= 36 } && value.All(char.IsAsciiLetter);
}

public sealed record CompanionDirection(string Gesture, string Face, string Mood, string Style, string Delivery, CompanionStep[]? Sequence = null)
{
    [JsonIgnore]
    public CompanionStep Main => new(Gesture, Face, Mood, Style, Delivery);

    [JsonIgnore]
    public bool Valid => Main.Valid && (Sequence == null || Sequence.Length <= 3
        && Sequence.All(step => step is { Valid: true, Phase: "lead" or "bridge" or "settle" }));
}

public interface ICompanionDirectionService
{
    Task<CompanionDirection> DecideAsync(bool voice, string id, object request, CancellationToken cancellationToken);
}

public sealed record CompanionFrame(string Phase, string Style, bool Still, bool Preview, int Interrupt, int MoodReset,
    int CueId, CompanionDirection? Direction, bool Completed, double Level);
