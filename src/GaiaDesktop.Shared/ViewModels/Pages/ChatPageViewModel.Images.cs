using System.Collections.ObjectModel;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Image;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Models.Image;
using Gaia.Sdk.Images;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    private static bool IsMp4(string uri) => uri.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
    public IReadOnlyList<VideoUpload> VideoUploads => AttachedImages.Where(IsMp4).Select(uri => new VideoUpload(uri)).ToList();
    public IReadOnlyList<string> PhotoUploads => AttachedImages.Where(uri => !IsMp4(uri)).ToList();
    public bool SupportsVideo => _modelManagerService.SupportsInput(CurrentConversation?.Model ?? SelectedModel, "video");
    public string? VideoIssue => VideoUploads.Count == 0 ? null
        : !SupportsVideo ? "Choose a video-capable model or remove the video to send."
        : IsRealtimeCallActive || HasPaintedArea ? "Remove the video to use voice or a painted selection."
        : AttachedImages.Count + SavedImageReferences.Count > 5 ? "Select up to five attachments." : null;
    public bool HasVideoIssue => VideoIssue != null;
    public void RemoveDraftUpload(string source)
    {
        if (AttachedImages.Remove(source))
            NotifyPaintedAreaChanged();
    }

    private void NotifyModelInputChanged()
    {
        OnPropertyChanged(nameof(CurrentModelSupportsVision));
        NotifyVideoChanged();
    }

    public sealed record VideoUpload(string Source)
    {
        public string FileName => Uri.UnescapeDataString(System.IO.Path.GetFileName(Source));
    }

    private void NotifyVideoChanged()
    {
        OnPropertyChanged(nameof(SupportsVideo));
        OnPropertyChanged(nameof(VideoIssue));
        OnPropertyChanged(nameof(HasVideoIssue));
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
            if (VideoUploads.Count != 0 || SavedImageReferences.Count == 0 || count > SavedImageLimit || IsRealtimeCallActive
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
        NotifyVideoChanged();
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
            _composerDrafts?.Save(CurrentConversation?.Id ?? _composerDraftKey, UserInput, AttachedImages, SavedImageReferences, PaintedArea);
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
            if (IsAssistantChat) return "This assistant controls its own tools. Image Editing must be enabled in its assistant configuration; approval may be required.";
            var selected = (_userSettingsService.Get<string>(UserSettings.SelectedTools) ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return _userSettingsService.Get<bool>(UserSettings.ToolsEnabled) && selected.Contains("edit_image", StringComparer.Ordinal)
                ? "Image Editing is on. Describe your changes; approval may be required."
                : "Image Editing is off. Enable edit_image in Settings → Tools to request an edit.";
        }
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
