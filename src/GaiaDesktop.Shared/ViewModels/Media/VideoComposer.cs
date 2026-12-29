using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Media;

namespace GaiaDesktop.Shared.ViewModels.Media;

public sealed record ReferenceChoice(MediaDto Media, string Role);

public sealed class VideoComposer
{
    private const string ExtendMode = "extend";
    private const string FramesMode = "frames";
    private const string ReferenceMode = "reference";

    private static readonly string[] FixedFrameModels = ["minimax/", "vidu/", "ideogram/"];

    public VideoModel? Model { get; set; }
    public string Mode { get; set; } = ReferenceMode;
    public List<ReferenceChoice> References { get; } = [];
    public VideoCapabilities? Caps => Model?.Capabilities;
    public bool SingleFrame => Caps is { } caps && (caps.StartFrameOnly || (caps.ImageToVideo && !caps.ReferenceImages && !caps.FirstLastFrames));
    public bool PreserveDuration => Mode == "edit" && Caps?.EditPreservesDuration == true;
    public bool Adaptive => Mode == FramesMode && Caps?.ReferenceLimits != null && !Caps.StartFrameOnly
        || PreserveDuration || Mode == ExtendMode && Caps?.ExtensionVideoOnly == true;
    public bool OmitRatio => Mode == FramesMode && Model != null && ((SingleFrame && Caps?.StartFrameOnly != true)
        || FixedFrameModels.Any(prefix => Model.Id.StartsWith(prefix, StringComparison.Ordinal)));
    private int FrameLimit => SingleFrame ? 1 : 2;

    public int Remaining => Math.Max(0, Math.Min(Caps?.MaxReferences ?? 0, Mode == FramesMode ? FrameLimit : int.MaxValue) - References.Count);
    public VideoDuration? DurationRange => Caps?.DurationSeconds?.GetValueOrDefault(
        Mode == FramesMode || References.Count > 0 ? "imageToVideo" : "textToVideo");

    public IEnumerable<int> Durations()
    {
        var range = DurationRange;
        if (Caps?.AutomaticDuration == true || range == null || PreserveDuration) yield return -1;
        if (PreserveDuration) yield break;
        var min = Math.Max(1, range?.Min ?? 2);
        var max = Math.Min(3600, range?.Max ?? Caps?.MaxDuration ?? min);
        foreach (var value in range?.AllowedValues ?? Enumerable.Range(min, Math.Max(0, max - min + 1)).ToArray())
            yield return value;
    }

    public bool Accepts(MediaDto media)
    {
        if (Remaining == 0 || Caps == null) return false;
        if (Mode == FramesMode) return media.IsImage;
        if (References.Any(choice => choice.Media.Id == media.Id)) return false;
        if (Mode == ExtendMode && Caps.ExtensionVideoOnly && !media.IsVideo) return false;
        if (!Caps.ReferenceImages && Mode == ReferenceMode) return false;
        var limit = media.Type switch
        {
            "image" => Caps.ReferenceLimits?.MaxImages ?? Caps.MaxReferences,
            "video" => Caps.ReferenceLimits?.MaxVideos ?? 0,
            "audio" => Caps.ReferenceLimits?.MaxAudio ?? 0,
            _ => 0,
        };
        return References.Count(choice => choice.Media.Type == media.Type) < limit;
    }

    public string? SelectionError()
    {
        var caps = Caps;
        if (Mode == ReferenceMode && References.Count == 0 && caps?.TextToVideo == false)
            return "Choose a reference for this model.";
        if (References.Count > 0 && (caps == null || Mode == ReferenceMode && !caps.ReferenceImages))
            return "Remove the saved media or choose a mode that accepts it.";
        if (caps != null && References.Count > caps.MaxReferences) return "Too many references for this model.";
        return Mode == FramesMode ? FrameSelectionError(caps?.ReferenceLimits) : ReferenceSelectionError(caps);
    }

    private string? FrameSelectionError(VideoReferenceLimits? limits)
    {
        if (References.Count == 0 || References.Any(choice => !choice.Media.IsImage || choice.Role is not ("firstFrame" or "lastFrame"))
            || References.DistinctBy(choice => choice.Role).Count() != References.Count)
            return "Choose one image per frame role.";
        if (SingleFrame && (References.Count != 1 || References[0].Role != "firstFrame")) return "Choose a single start frame.";
        if (limits?.StandaloneLastFrame != true && References.All(choice => choice.Role != "firstFrame"))
            return "Choose a start frame.";
        return null;
    }

    private string? ReferenceSelectionError(VideoCapabilities? caps)
    {
        if (References.Any(choice => choice.Role != ReferenceMode)) return "Change each frame to a reference, or remove it.";
        if (References.DistinctBy(choice => choice.Media.Id).Count() != References.Count) return "Remove the duplicate reference.";
        if (Mode is "edit" or ExtendMode && References.All(choice => !choice.Media.IsVideo)) return "Choose a saved video.";
        if (Mode == ExtendMode && caps?.ExtensionVideoOnly == true && References.Any(choice => !choice.Media.IsVideo))
            return "This model accepts only video references for extension.";
        if (caps?.ReferenceLimits is not { } limits)
            return References.Any(choice => !choice.Media.IsImage) ? "This model accepts image references only." : null;
        if (References.Count(choice => choice.Media.IsImage) > limits.MaxImages ||
            References.Count(choice => choice.Media.IsVideo) > limits.MaxVideos ||
            References.Count(choice => choice.Media.IsAudio) > limits.MaxAudio) return "The selected references exceed this model's limit.";

        return ClipLimitError(limits);
    }

    private string? ClipLimitError(VideoReferenceLimits limits)
    {
        var clips = References.Select(choice => choice.Media).Where(media => (media.IsVideo || media.IsAudio) && media.Duration > 0);
        if (limits.MaxClipSeconds > 0 && clips.GroupBy(media => media.Type).Any(group =>
            (limits.ClipLimitPerReference ? group.Max(media => media.Duration) : group.Sum(media => media.Duration)) > limits.MaxClipSeconds))
        {
            return limits.ClipLimitPerReference
                ? $"Choose clips of {limits.MaxClipSeconds} seconds or less."
                : $"Video and audio references each have a combined limit of {limits.MaxClipSeconds} seconds.";
        }
        return null;
    }

    public VideoGenerationRequest Build(string prompt, string? ratio, string? resolution, string? renderMode, int? duration, bool audio)
    {
        if (Model == null || string.IsNullOrWhiteSpace(prompt)) throw new InvalidOperationException("Choose a model and enter a prompt.");
        if (SelectionError() is { } issue) throw new InvalidOperationException(issue);
        if (Caps?.DurationControl == true && (!duration.HasValue || !Durations().Contains(duration.Value)))
            throw new InvalidOperationException("Choose an available duration.");
        var aspectRatio = ResolveAspectRatio(ratio);

        return new(Model.Id, prompt.Trim())
        {
            Operation = Mode is "edit" or ExtendMode ? Mode : null,
            Duration = Caps?.DurationControl == true ? duration : null,
            Audio = Caps?.OutputAudio == true ? audio : null,
            RenderMode = renderMode != null && Caps?.RenderModes?.Contains(renderMode) == true ? renderMode : null,
            Resolution = resolution != null && Caps?.Resolutions.Contains(resolution) == true ? resolution : null,
            AspectRatio = aspectRatio,
            References = References.Count == 0 ? null : References.Select(choice => new VideoReference(choice.Media.Id, choice.Role)).ToList(),
        };
    }

    private string? ResolveAspectRatio(string? ratio)
    {
        if (OmitRatio) return null;
        if (Adaptive) return "adaptive";
        return ratio != null && Caps?.AspectRatios.Contains(ratio) == true ? ratio : null;
    }
}
