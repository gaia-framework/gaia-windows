using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Model;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Services.Files;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    private const string ClientMode = "client";
    private const string RangeMode = "range";
    private const string ServerMode = "server";

    private ChatComposerDraftSession.VideoReview? _videoReview;

    private string VideoModel => CurrentConversation?.Model ?? SelectedModel;

    private VideoUnderstandingCapabilities? VideoCapabilities =>
        !IsRealtimeCallActive && _modelManagerService?.SupportsInput(VideoModel, "video") == true
            ? _modelManagerService.FindModel(VideoModel)?.VideoUnderstanding
            : null;

    private string? ReviewSource => VideoUploads is [var clip] ? clip.Source : null;

    public string VideoPickerLabel => InputLimits?.MaxVideoUploadBytes is > 0 and long bytes
        ? $"Attach MP4 (up to {ChatMediaAttachment.DisplayBytes(bytes)} each)" : "Attach MP4";

    public bool ShowVideoSettings => VideoCapabilities != null
        && (VideoUploads.Count > 0 || Messages.Any(message => message.Role == "user"
            && message.Content.Any(item => item.Type == "video")));

    public bool CanChooseVideoExecution => VideoCapabilities?.AllowedExecutionModes is { } modes
        && modes.Contains(ClientMode) && modes.Contains(ServerMode);

    private string? VideoExecution
    {
        get
        {
            var capability = VideoCapabilities;
            if (capability?.AllowedExecutionModes is not { } modes) return null;

            var preference = _composerDrafts?.GetVideoExecution(VideoModel);
            if (preference is ClientMode or ServerMode && modes.Contains(preference)) return preference;

            var fallback = capability.DefaultExecutionMode;
            return fallback is ClientMode or ServerMode && modes.Contains(fallback) ? fallback : null;
        }
    }

    public bool HostedVideo
    {
        get => VideoExecution == ServerMode;
        set
        {
            if (!CanChooseVideoExecution || value == HostedVideo) return;

            _composerDrafts?.SetVideoExecution(VideoModel, value ? ServerMode : ClientMode);
        }
    }

    public bool FastModeEnabled => !IsRealtimeCallActive && _composerDrafts?.UsesFastMode(VideoModel) == true
        && _modelManagerService?.FindModel(VideoModel)?.SupportsFastMode == true;

    private void OnModelOptionsChanged(object? sender, string model)
    {
        if (!_isDisposed && VideoModel == model) NotifyMediaChanged();
    }

    private void NotifyHistoryVideoChanged()
    {
        OnPropertyChanged(nameof(ShowVideoSettings));
        if (VideoCapabilities != null) NotifyVideoRangeChanged();
    }

    private string? HostedVideoIssue()
    {
        if (ShowVideoSettings && VideoExecution == null)
            return "This model’s video processing mode is unavailable. Choose another model or refresh the catalog.";

        if (!HostedVideo || VideoCapabilities?.MaxHostedVideoBytes is not long maximum || maximum <= 0) return null;

        // GAIA projects oversized historical clips as notes. Only a new upload can block this turn.
        return AttachedImages.Any(path => _draftFiles.GetValueOrDefault(path).VideoBytes > maximum)
            ? ChatMediaAttachment.HostedSizeMessage(maximum) : null;
    }

    public string VideoProcessingHint
    {
        get
        {
            if (VideoCapabilities is not { } modes) return "";
            if (VideoExecution == null) return "GAIA could not verify how this model processes video.";

            var defaultName = modes.DefaultExecutionMode == ServerMode ? "Provider hosted" : "GAIA";
            var expiry = modes.HostedFileExpirySeconds is > 0 and int seconds
                ? $" Hosted copies expire after {ExpiryText(seconds)}." : "";
            var detail = HostedVideo
                ? $"The provider receives a copy of each video used, including earlier clips in this chat.{expiry}"
                : "GAIA reads the video and sends selected frames and audio to the provider.";
            var maximum = HostedVideo && modes.MaxHostedVideoBytes is > 0 and long bytes
                ? $" Hosted limit per clip is {ChatMediaAttachment.DisplayBytes(bytes)}. Larger clips from earlier messages are skipped." : "";
            var upload = InputLimits?.MaxVideoUploadBytes is > 0 && VideoUploads.Count > 0
                ? " New videos are saved in your private GAIA library." : "";
            return $"This model defaults to {defaultName}. {detail}{maximum}{upload}";
        }
    }

    private static string ExpiryText(int seconds)
    {
        if (seconds == 3600) return "1 hour";
        if (seconds % 3600 == 0) return $"{seconds / 3600} hours";
        if (seconds == 60) return "1 minute";
        return seconds % 60 == 0 ? $"{seconds / 60} minutes" : $"{seconds} seconds";
    }

    public bool CanReviewFullVideo => ReviewSource != null && VideoCapabilities?.ReviewModes?.Contains("full") == true;

    public bool CanReviewVideoRange => ReviewSource != null && VideoCapabilities?.ReviewModes?.Contains(RangeMode) == true;

    public bool CanChooseVideoReview => CanReviewFullVideo || CanReviewVideoRange;

    public bool ReviewFullVideo => CanReviewFullVideo && _videoReview?.Mode == "full";

    public bool ReviewVideoRange => CanReviewVideoRange && _videoReview?.Mode == RangeMode;

    public bool ReviewVideoAutomatically => !ReviewFullVideo && !ReviewVideoRange;

    public string VideoSettingsLabel
    {
        get
        {
            if (VideoExecution == null) return "Video processing unavailable";
            var execution = HostedVideo ? "Provider hosted" : "GAIA";
            string? review;
            if (ReviewFullVideo)
                review = "Full timeline";
            else if (ReviewVideoRange)
                review = RangeLabel(VideoStart, VideoEnd);
            else
                review = "Automatic";
            return CanChooseVideoReview ? $"Video · {execution} · {review}" : $"Video · {execution}";
        }
    }

    public string VideoReviewHint
    {
        get
        {
            if (ReviewFullVideo) return "Sample the timeline from start to finish. Brief events can still be missed.";
            if (ReviewVideoRange) return "Enter seconds or a time such as 13:57 or 1:02:30.";
            if (CanChooseVideoReview) return "The model decides which moments to examine.";

            return VideoCapabilities?.ReviewModes?.Any(mode => mode is "full" or RangeMode) == true
                ? "Attach one new MP4 to review the full timeline or a specific time range." : "";
        }
    }

    [RelayCommand]
    private void ChooseVideoReview(string? mode)
    {
        if (ReviewSource is not { } source || mode is not ("auto" or "full" or RangeMode)
            || VideoCapabilities?.ReviewModes?.Contains(mode) != true) return;

        _videoReview = new(source, mode, VideoStart, VideoEnd);
        NotifyMediaChanged();
    }

    public string VideoStart
    {
        get => _videoReview?.Start ?? "0";
        set
        {
            if (_videoReview == null || value == VideoStart) return;
            _videoReview = _videoReview with { Start = value };
            NotifyVideoRangeChanged();
        }
    }

    public string VideoEnd
    {
        get => _videoReview?.End ?? "";
        set
        {
            if (_videoReview == null || value == VideoEnd) return;
            _videoReview = _videoReview with { End = value };
            NotifyVideoRangeChanged();
        }
    }

    private static double? ReadSeconds(string text)
    {
        var parts = text.Trim().Split(':');
        if (parts.Length > 3) return null;

        double total = 0;
        for (int index = 0; index < parts.Length; index++)
        {
            var style = index == parts.Length - 1 ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
            if (!double.TryParse(parts[index], style, CultureInfo.CurrentCulture, out var value)
                && !double.TryParse(parts[index], style, CultureInfo.InvariantCulture, out value))
                return null;

            if (!double.IsFinite(value) || value < 0 || (index > 0 && value >= 60)) return null;
            total = total * 60 + value;
        }

        return total <= 86400 ? total : null;
    }

    private static string RangeLabel(string start, string end)
    {
        if (ReadSeconds(start) is not double from || ReadSeconds(end) is not double to || to <= from)
            return "Time range";

        return $"{from:0.###}–{to:0.###} s";
    }

    public string? VideoRangeIssue
    {
        get
        {
            if (!ReviewVideoRange) return null;

            var end = ReadSeconds(VideoEnd);
            if (!(end > ReadSeconds(VideoStart))) return "Enter a video end after the start, up to 24 hours.";

            var duration = _draftFiles.GetValueOrDefault(ReviewSource!).VideoDuration?.TotalSeconds;
            return duration is > 0 && end > duration
                ? $"Choose an end within the video ({duration:0.###} seconds)." : null;
        }
    }

    public VideoUnderstandingOptions? VideoOptions
    {
        get
        {
            if (VideoExecution is not { } execution || VideoRangeIssue != null) return null;

            if (!ShowVideoSettings)
            {
                // The server may include videos from older pages of history. Honor an explicit
                // session choice even if no clip is currently loaded in this window.
                if (_composerDrafts?.GetVideoExecution(VideoModel) != execution) return null;

                return new VideoUnderstandingOptions
                {
                    Execution = execution,
                    Review = VideoCapabilities?.ReviewModes?.Contains("auto") == true ? "auto" : null,
                };
            }

            string? reviewMode = null;
            if (ReviewFullVideo)
                reviewMode = "full";
            else if (ReviewVideoRange)
                reviewMode = RangeMode;
            // Keep the displayed choice even if the deployment default changes during upload.
            return new VideoUnderstandingOptions
            {
                Execution = execution,
                Review = reviewMode,
                StartSeconds = ReviewVideoRange ? ReadSeconds(VideoStart) : null,
                EndSeconds = ReviewVideoRange ? ReadSeconds(VideoEnd) : null,
            };
        }
    }

    private void NotifyVideoRangeChanged()
    {
        OnPropertyChanged(nameof(VideoSettingsLabel));
        OnPropertyChanged(nameof(VideoRangeIssue));
        NotifySendAvailabilityChanged();
    }

    private void NotifySendAvailabilityChanged()
    {
        OnPropertyChanged(nameof(MediaIssue));
        OnPropertyChanged(nameof(HasMediaIssue));
        (SendMessageCommand as IRelayCommand)?.NotifyCanExecuteChanged();
    }

    private void NotifyVideoSettingsChanged()
    {
        if (_videoReview != null && !AttachedImages.Contains(_videoReview.Source))
            _videoReview = null;

        OnPropertyChanged(nameof(VideoPickerLabel));
        OnPropertyChanged(nameof(FastModeEnabled));
        OnPropertyChanged(nameof(ShowVideoSettings));
        OnPropertyChanged(nameof(CanChooseVideoExecution));
        OnPropertyChanged(nameof(HostedVideo));
        OnPropertyChanged(nameof(VideoProcessingHint));
        OnPropertyChanged(nameof(VideoSettingsLabel));
        OnPropertyChanged(nameof(CanChooseVideoReview));
        OnPropertyChanged(nameof(CanReviewFullVideo));
        OnPropertyChanged(nameof(CanReviewVideoRange));
        OnPropertyChanged(nameof(ReviewVideoAutomatically));
        OnPropertyChanged(nameof(ReviewFullVideo));
        OnPropertyChanged(nameof(ReviewVideoRange));
        OnPropertyChanged(nameof(VideoReviewHint));
        OnPropertyChanged(nameof(VideoStart));
        OnPropertyChanged(nameof(VideoEnd));
        OnPropertyChanged(nameof(VideoRangeIssue));
    }
}
