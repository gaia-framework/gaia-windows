using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Services.Files;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    private ChatComposerDraftSession.AudioReview? _audioReview;

    private string? AudioReviewSource => MediaUploads.Where(upload => upload.Kind == "audio").ToList()
        is [var clip] ? clip.Source : null;

    public bool ShowAudioSettings => InputLimits?.AudioSegmentSeconds is > 0 && SupportsAudio
        && MediaUploads.Any(upload => upload.Kind == "audio");

    public bool CanReviewAudioRange => ShowAudioSettings && AudioReviewSource != null;

    public string AudioPickerLabel => ChatMediaAttachment.SupportsAudioUploads(InputLimits)
        ? $"Attach audio (up to {ChatMediaAttachment.DisplayBytes(InputLimits!.MaxAudioUploadBytes!.Value)} each)"
        : "Attach audio";

    public string AudioSettingsLabel => ReviewAudioRange ? $"Audio · {RangeLabel(AudioStart, AudioEnd)}" : "Audio · Full review";

    public string AudioSegmentWarning
    {
        get
        {
            if (!ShowAudioSettings || InputLimits?.AudioSegmentSeconds is not int seconds) return "";

            var willSplit = ReviewAudioRange
                ? ReadSeconds(AudioEnd) - ReadSeconds(AudioStart) > seconds
                : AttachedImages.Any(path => _draftFiles.GetValueOrDefault(path).AudioDuration?.TotalSeconds > seconds);

            return willSplit ? "This audio will be processed in segments, which can cost more." : "";
        }
    }

    public string AudioReviewHint
    {
        get
        {
            if (InputLimits?.AudioSegmentSeconds is not int seconds || seconds <= 0) return "";

            var length = seconds % 60 == 0 ? $"{seconds / 60} minutes" : $"{seconds} seconds";
            var range = CanReviewAudioRange ? "" : " Attach just one audio file to select a time range.";
            var storage = ChatMediaAttachment.SupportsAudioUploads(InputLimits)
                ? " GAIA saves the original file in your private library." : "";

            return $"Audio longer than {length} is split into segments automatically. Processing more segments can cost more.{range}{storage}";
        }
    }

    public bool ReviewAudioRange
    {
        get => CanReviewAudioRange && _audioReview is { UseRange: true } && _audioReview.Source == AudioReviewSource;
        set
        {
            if (!CanReviewAudioRange || AudioReviewSource is not { } source || value == ReviewAudioRange) return;

            _audioReview = new(source, value, AudioStart, AudioEnd);
            NotifyMediaChanged();
        }
    }

    public string AudioStart
    {
        get => _audioReview?.Start ?? "0";
        set
        {
            if (_audioReview == null || value == AudioStart) return;
            _audioReview = _audioReview with { Start = value };
            NotifyAudioRangeChanged();
        }
    }

    public string AudioEnd
    {
        get => _audioReview?.End ?? "";
        set
        {
            if (_audioReview == null || value == AudioEnd) return;
            _audioReview = _audioReview with { End = value };
            NotifyAudioRangeChanged();
        }
    }

    public string? AudioRangeIssue
    {
        get
        {
            if (!ReviewAudioRange) return null;

            var start = ReadSeconds(AudioStart);
            var end = ReadSeconds(AudioEnd);
            if (!(end > start)) return "Enter an audio end after the start, up to 24 hours.";

            var duration = _draftFiles.GetValueOrDefault(AudioReviewSource!).AudioDuration?.TotalSeconds;
            if (duration is > 0 && end > duration)
                return $"Choose an end within the recording ({duration:0.###} seconds).";
            if (InputLimits?.MaxAudioDurationSeconds is > 0 and int max && end > max)
                return $"The end must be within {max:N0} seconds.";

            return null;
        }
    }

    public AudioUnderstandingOptions? AudioOptions =>
        ReviewAudioRange && AudioRangeIssue == null && ReadSeconds(AudioStart) is double start && ReadSeconds(AudioEnd) is double end
            ? new(start, end) : null;

    private void NotifyAudioSettingsChanged()
    {
        if (_audioReview != null && !AttachedImages.Contains(_audioReview.Source))
            _audioReview = null;

        OnPropertyChanged(nameof(AudioPickerLabel));
        OnPropertyChanged(nameof(ShowAudioSettings));
        OnPropertyChanged(nameof(CanReviewAudioRange));
        OnPropertyChanged(nameof(ReviewAudioRange));
        OnPropertyChanged(nameof(AudioSettingsLabel));
        OnPropertyChanged(nameof(AudioReviewHint));
        OnPropertyChanged(nameof(AudioSegmentWarning));
        OnPropertyChanged(nameof(AudioStart));
        OnPropertyChanged(nameof(AudioEnd));
        OnPropertyChanged(nameof(AudioRangeIssue));
    }

    private void NotifyAudioRangeChanged()
    {
        OnPropertyChanged(nameof(AudioSettingsLabel));
        OnPropertyChanged(nameof(AudioRangeIssue));
        OnPropertyChanged(nameof(AudioSegmentWarning));
        NotifySendAvailabilityChanged();
    }
}
