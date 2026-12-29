using GaiaDesktop.Shared.Services.Files;
using System.Collections.ObjectModel;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Image;
using Gaia.Sdk.Contracts.Models.Model;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Models.Image;
using Gaia.Sdk.Images;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    private const string AudioType = "audio";
    private const string VideoType = "video";

    private static bool IsClip(string path) => ChatMediaAttachment.Kind(path) is AudioType or VideoType;
    public IReadOnlyList<MediaUpload> MediaUploads => AttachedImages.Where(IsClip)
        .Select(path => new MediaUpload(path, _draftFiles.GetValueOrDefault(path))).ToList();

    public IReadOnlyList<MediaUpload> VideoUploads => MediaUploads.Where(upload => upload.Kind == VideoType).ToList();

    public IReadOnlyList<string> PhotoUploads => AttachedImages.Where(path => !IsClip(path)).ToList();

    public bool SupportsVideo => !IsRealtimeCallActive && _modelManagerService.SupportsInput(CurrentConversation?.Model ?? SelectedModel, VideoType);

    public bool SupportsAudio => !IsRealtimeCallActive && _modelManagerService.SupportsInput(CurrentConversation?.Model ?? SelectedModel, AudioType);

    private IReadOnlyDictionary<string, ChatFileDetails> _draftFiles = new Dictionary<string, ChatFileDetails>();

    public ModelInputLimits? InputLimits => IsRealtimeCallActive
        ? null
        : _modelManagerService?.FindModel(CurrentConversation?.Model ?? SelectedModel)?.InputLimits;

    public string? MediaIssue
    {
        get
        {
            if (HostedVideoIssue() is { } hostedIssue) return hostedIssue;
            if (AttachedImages.Count == 0 && SavedImageReferences.Count == 0) return null;

            var hasClips = AttachedImages.Any(IsClip);
            if (hasClips)
            {
                if (IsRealtimeCallActive || HasPaintedArea)
                    return "End the voice call or clear the painted selection to send audio or video.";
                if (!SupportsAudio && AttachedImages.Any(path => ChatMediaAttachment.Kind(path) == AudioType))
                    return "Choose an audio-capable model or remove the audio to send.";
                if (!SupportsVideo && AttachedImages.Any(path => ChatMediaAttachment.Kind(path) == VideoType))
                    return "Choose a video-capable model or remove the video to send.";
            }

            var limits = InputLimits;
            var issue = ChatMediaAttachment.CountIssue(limits, AttachedImages.Select(ChatMediaAttachment.Kind), SavedImageReferences.Count);
            if (issue != null) return issue;

            if (VideoRangeIssue is { } rangeIssue) return rangeIssue;
            if (AudioRangeIssue is { } audioIssue) return audioIssue;

            return ChatMediaAttachment.InlineBudget(limits, hasClips) is int budget
                ? ChatMediaAttachment.FileIssue(limits, budget, AttachedImages.Select(path => _draftFiles.GetValueOrDefault(path)))
                : null;
        }
    }

    public bool HasMediaIssue => MediaIssue != null;

    public bool ShowMediaSettingsAction => !IsRealtimeCallActive && !HasPaintedArea
        && MediaUploads.Any(file => file.Kind == AudioType ? !SupportsAudio : !SupportsVideo);

    public string AttachmentSummary
    {
        get
        {
            var count = AttachedImages.Count + SavedImageReferences.Count;
            if (count == 0) return "";

            if (InputLimits?.MaxAttachments is > 0 and int total)
                return $"{count} of {total} attachments";

            if (count == 1)
                return "1 attachment";

            return $"{count} attachments";
        }
    }

    public bool TryGetRecordingLimits(out ModelInputLimits? recordingLimits)
    {
        var limits = InputLimits;
        recordingLimits = null;
        var kinds = AttachedImages.Select(ChatMediaAttachment.Kind).Append(AudioType);
        var issue = MediaIssue ?? ChatMediaAttachment.CountIssue(limits, kinds, SavedImageReferences.Count);
        if (issue != null)
        {
            _inAppNotificationService.Display(issue);
            return false;
        }

        if (ChatMediaAttachment.SupportsAudioUploads(limits))
        {
            recordingLimits = limits;
            return true;
        }

        var budget = ChatMediaAttachment.InlineBudget(limits, true) ?? ChatMediaAttachment.MaximumEncodedBytes;
        var remaining = budget - AttachedImages.Sum(path => _draftFiles.GetValueOrDefault(path).InlineBytes(limits));
        if (remaining <= 0)
        {
            _inAppNotificationService.Display(ChatMediaAttachment.SizeMessage(budget));
            return false;
        }

        recordingLimits = (limits ?? new ModelInputLimits()) with { MaxInlineBytes = remaining };
        return true;
    }

    public void RemoveDraftUpload(string source)
    {
        if (AttachedImages.Remove(source))
            NotifyPaintedAreaChanged();
    }

    private void NotifyModelInputChanged()
    {
        OnPropertyChanged(nameof(CurrentModelSupportsVision));
        OnPropertyChanged(nameof(ShowInteractiveRequest));
        NotifyMediaChanged();
    }

    public sealed record MediaUpload(string Source, ChatFileDetails Details)
    {
        public string Kind => ChatMediaAttachment.Kind(Source);

        public string FileName => Uri.UnescapeDataString(System.IO.Path.GetFileName(Source));

        public string PreviewLabel => $"Preview {FileName}";

        public string RemoveLabel => $"Remove {FileName}";

        public string Description
        {
            get
            {
                var type = Kind == AudioType ? "Audio" : "Video";
                var parts = new List<string> { type };
                var duration = Details.AudioDuration ?? Details.VideoDuration;
                if (duration?.TotalSeconds > 0) parts.Add(ChatMediaAttachment.Clock(duration.Value));
                if ((Details.AudioBytes ?? Details.VideoBytes) is > 0 and long bytes)
                    parts.Add(bytes switch
                    {
                        >= 1024 * 1024 => $"{bytes / 1048576d:0.#} MiB",
                        >= 1024 => $"{bytes / 1024d:0.#} KiB",
                        _ => $"{bytes} B",
                    });

                return string.Join(" · ", parts);
            }
        }
    }

    private void NotifyMediaChanged()
    {
        NotifyVideoSettingsChanged();
        NotifyAudioSettingsChanged();
        OnPropertyChanged(nameof(SupportsVideo));
        OnPropertyChanged(nameof(SupportsAudio));
        OnPropertyChanged(nameof(MediaUploads));
        OnPropertyChanged(nameof(CanDelegateInActivity));
        OnPropertyChanged(nameof(ShowMediaSettingsAction));
        OnPropertyChanged(nameof(MediaIssue));
        OnPropertyChanged(nameof(HasMediaIssue));
        OnPropertyChanged(nameof(AttachmentSummary));
        OnPropertyChanged(nameof(VideoUploads));
        OnPropertyChanged(nameof(PhotoUploads));
        (SendMessageCommand as CommunityToolkit.Mvvm.Input.IRelayCommand)?.NotifyCanExecuteChanged();
    }

    public ObservableCollection<MessageContentItem> SavedImageReferences { get; } = [];
    private ImageEditingCapabilities? _editingCapabilities;
    private bool _imageDiscoveryFailed;
    private string? _composerDraftKey;
    private bool _discardComposerDraft;
    private readonly IImagesClient? _paintedImages;
    private readonly CancellationTokenSource _paintedLifetime = new();
    public PaintedSelection? PaintedArea { get; private set; }
    public bool HasPaintedArea => PaintedArea is not null;
    public long MaxPaintedPixels => _editingCapabilities?.Limits?.MaxInputPixels ?? 0;

    public IReadOnlyList<ImageEditingModel> MaskEditors
    {
        get
        {
            var count = SavedImageReferences.Count + AttachedImages.Count;
            if (AttachedImages.Any(IsClip) || SavedImageReferences.Count == 0 || count > SavedImageLimit || IsRealtimeCallActive
                || _editingCapabilities?.Enabled != true || _imageDiscoveryFailed) return [];
            var chatModel = _modelManagerService.FindModel(CurrentConversation?.Model ?? SelectedModel);
            if (chatModel?.SupportsTools != true || chatModel.SupportsConversationalImageEditing == true) return [];
            var tools = _userSettingsService.Get<string>(UserSettings.SelectedTools) ?? "";
            if (!IsAssistantChat && (!_userSettingsService.Get<bool>(UserSettings.ToolsEnabled)
                || !tools.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains("edit_image"))) return [];
            return _editingCapabilities.Models.Where(editor => editor.SupportsMask && editor.MaxInputImages >= count).ToArray();
        }
    }

    public bool CanPaintArea => MaskEditors.Count != 0;
    public ImageEditingModel? PaintEditor
    {
        get
        {
            var editors = MaskEditors;
            if (editors.Count == 0) return null;
            return PaintedArea is { } area ? editors.FirstOrDefault(editor => editor.Id == area.Model)
                : editors.FirstOrDefault(editor => editor.Id == _editingCapabilities?.DefaultModel) ?? editors[0];
        }
    }
    public string PaintActionLabel => HasPaintedArea ? "Edit selection" : "Select area";
    public string SelectionHint => PaintEditor?.Provider == "openai" ? "GPT Image may change unpainted areas." : "";

    public void SetPaintedArea(PaintedSelection? area)
    {
        if (area != null && (area.SourceId != SavedImageReferences.FirstOrDefault()?.MediaId
            || !MaskEditors.Any(editor => editor.Id == area.Model))) return;
        PaintedArea = area;
        if (SavedImageReferences.FirstOrDefault() is { } first)
            first.EditSelection = area == null ? null : new ImageEditPreview("", "data:image/png;base64," + Convert.ToBase64String(area.Png));
        NotifyPaintedAreaChanged();
    }

    public void ChangePaintEditor(string model)
    {
        if (PaintedArea is not { } area || model == area.Model || !MaskEditors.Any(editor => editor.Id == model)) return;
        PaintedArea = area with { Model = model };
        OnPropertyChanged(nameof(PaintEditor));
        OnPropertyChanged(nameof(SelectionHint));
    }

    private void NotifyPaintedAreaChanged()
    {
        NotifyMediaChanged();
        OnPropertyChanged(nameof(MaskEditors));
        OnPropertyChanged(nameof(CanPaintArea));
        OnPropertyChanged(nameof(PaintEditor));
        OnPropertyChanged(nameof(HasPaintedArea));
        OnPropertyChanged(nameof(PaintActionLabel));
        OnPropertyChanged(nameof(SelectionHint));
    }

    private async Task<ImageEditSelection> PreparePaintedAreaAsync(PaintedSelection painted, List<MessageContentItem> images,
        IReadOnlyList<string> uploads)
    {
        if (_paintedImages == null || images.Count == 0 || images[0].MediaId != painted.SourceId)
            throw new InvalidOperationException("Select the original saved image again or clear its painted selection.");
        if (uploads.Any(path => !IsStaticReference(path))
            || images.Any(image => !string.IsNullOrEmpty(image.MimeType) && image.MimeType is not ("image/png" or "image/jpeg" or "image/webp")))
            throw new InvalidOperationException("Painted edits support PNG, JPEG, and WebP references. Remove the incompatible image or clear the selection.");
        var token = _paintedLifetime.Token;
        var capabilities = await _paintedImages.GetEditingCapabilitiesAsync(token);
        token.ThrowIfCancellationRequested();
        ApplyImageCapabilities(capabilities);
        if (!MaskEditors.Any(editor => editor.Id == painted.Model))
            throw new InvalidOperationException("Choose a compatible image editor and enable image editing, or clear the painted selection.");
        var maskId = await _paintedImages.UploadEditMaskAsync(painted.SourceId, painted.Png, token);
        token.ThrowIfCancellationRequested();
        return new ImageEditSelection(painted.Model, maskId, painted.SourceId);
    }

    private static bool IsStaticReference(string path)
    {
        if (path.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return path.StartsWith("data:image/png;", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("data:image/jpeg;", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("data:image/webp;", StringComparison.OrdinalIgnoreCase);
        return Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp";
    }
    private readonly GaiaDesktop.Shared.Models.Chat.ChatComposerDraftSession? _composerDrafts;

    private void RestoreComposerDraft(string? key)
    {
        _composerDraftKey = key;
        if (key == null || _composerDrafts?.Take(key) is not { } draft) return;
        UserInput = draft.Text;
        _draftFiles = draft.Details ?? new Dictionary<string, ChatFileDetails>();
        _videoReview = draft.Review;
        _audioReview = draft.Audio;
        AttachedImages = new ObservableCollection<string>(draft.Uploads);
        foreach (var image in draft.Images) SavedImageReferences.Add(image);
        if (draft.Selection is { } area && SavedImageReferences.FirstOrDefault() is { } first && first.MediaId == area.SourceId)
        {
            PaintedArea = area;
            first.EditSelection = new ImageEditPreview("", "data:image/png;base64," + Convert.ToBase64String(area.Png));
        }
        NotifySavedImagesChanged();
    }

    private void PreserveComposerDraft()
    {
        if (!_discardComposerDraft && _composerDraftKey != null)
            _composerDrafts?.Save(CurrentConversation?.Id ?? _composerDraftKey, UserInput, AttachedImages, SavedImageReferences,
                PaintedArea, _draftFiles, _videoReview, _audioReview);
    }

    public int SavedImageLimit => Math.Clamp(_editingCapabilities?.Limits?.MaxInputImages ?? 4, 0, 4);
    public bool HasSavedImageReferences => SavedImageReferences.Count > 0;
    public string SavedImageSelectionSummary => $"{SavedImageReferences.Count} {(SavedImageReferences.Count == 1 ? "image" : "images")} selected · up to {SavedImageLimit}";
    public bool ShowToolInvocations => _userSettingsService.Get<bool>(UserSettings.ShowToolInvocations);
    public string ImageEditingGuidance
    {
        get
        {
            var model = _modelManagerService.FindModel(CurrentConversation?.Model ?? SelectedModel);
            if (model?.SupportsConversationalImageEditing == true)
                return "Describe your changes. This model edits images directly in the conversation.";
            if (_imageDiscoveryFailed) return "Image editing availability could not be checked. Retry discovery before editing.";
            if (_editingCapabilities?.Enabled != true) return "Image editing is unavailable on this server.";
            if (model?.SupportsTools != true) return "This chat model does not advertise image-editing tools. Choose a compatible chat model.";
            if (IsAssistantChat) return "This assistant controls which image tools are available. Approval may be required.";

            return SelectedImageToolGuidance();
        }
    }

    private string SelectedImageToolGuidance()
    {
        var selected = _userSettingsService.Get<bool>(UserSettings.ToolsEnabled)
            ? _userSettingsService.Get<string>(UserSettings.SelectedTools)
            : null;
        var tools = (selected ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return (tools.Contains("edit_image"), tools.Contains("layerize_image")) switch
        {
            (true, true) => "Describe your edits or ask to separate this image into layers. Approval may be required.",
            (false, true) => "Ask to separate this image into layers. Approval may be required.",
            (true, false) => "Describe your image edits. Approval may be required.",
            _ => "Enable image tools in Media tools to request an edit.",
        };
    }

    public void ApplyImageCapabilities(ImageEditingCapabilities? capabilities, bool failed = false)
    {
        _editingCapabilities = capabilities;
        _imageDiscoveryFailed = failed;
        OnPropertyChanged(nameof(SavedImageLimit));
        OnPropertyChanged(nameof(SavedImageSelectionSummary));
        OnPropertyChanged(nameof(ImageEditingGuidance));
        NotifyPaintedAreaChanged();
    }

    public bool UseImageForEdit(MessageContentItem image)
    {
        if (!image.HasSavedImage) return false;
        if (SavedImageReferences.Any(existing => existing.MediaId == image.MediaId)) return true;
        var issue = ChatMediaAttachment.CountIssue(InputLimits, AttachedImages.Select(ChatMediaAttachment.Kind), SavedImageReferences.Count + 1);
        if (issue != null)
        {
            _inAppNotificationService.Display(issue);
            return false;
        }
        if (SavedImageReferences.Count >= SavedImageLimit)
        {
            _inAppNotificationService.Display($"You can select up to {SavedImageLimit} saved images.");
            return false;
        }
        SavedImageReferences.Add(new MessageContentItem
        {
            Type = "image", MediaId = image.MediaId,
            FileName = image.FileName, MimeType = image.MimeType, FileSize = image.FileSize,
        });
        NotifySavedImagesChanged();
        return true;
    }

    public void RemoveSavedImage(MessageContentItem image)
    {
        if (PaintedArea?.SourceId == image.MediaId) SetPaintedArea(null);
        SavedImageReferences.Remove(image);
        NotifySavedImagesChanged();
    }

    private void NotifySavedImagesChanged()
    {
        OnPropertyChanged(nameof(HasSavedImageReferences));
        OnPropertyChanged(nameof(SavedImageSelectionSummary));
        OnPropertyChanged(nameof(ImageEditingGuidance));
        NotifyPaintedAreaChanged();
    }
}
