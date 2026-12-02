using System.Collections.ObjectModel;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Image;
using GaiaDesktop.Shared.Models.Settings;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    public ObservableCollection<MessageContentItem> SavedImageReferences { get; } = [];
    private ImageEditingCapabilities? _editingCapabilities;
    private bool _imageDiscoveryFailed;
    private string? _composerDraftKey;
    private bool _discardComposerDraft;
    private readonly GaiaDesktop.Shared.Models.Chat.ChatComposerDraftSession? _composerDrafts;

    private void RestoreComposerDraft(string? key)
    {
        _composerDraftKey = key;
        if (key == null || _composerDrafts?.Take(key) is not { } draft) return;
        UserInput = draft.Text;
        AttachedImages = new ObservableCollection<string>(draft.Uploads);
        foreach (var image in draft.Images) SavedImageReferences.Add(image);
        NotifySavedImagesChanged();
    }

    private void PreserveComposerDraft()
    {
        if (!_discardComposerDraft && _composerDraftKey != null)
            _composerDrafts?.Save(CurrentConversation?.Id ?? _composerDraftKey, UserInput, AttachedImages, SavedImageReferences);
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
        SavedImageReferences.Remove(image);
        NotifySavedImagesChanged();
    }

    private void NotifySavedImagesChanged()
    {
        OnPropertyChanged(nameof(HasSavedImageReferences));
        OnPropertyChanged(nameof(SavedImageSelectionSummary));
        OnPropertyChanged(nameof(ImageEditingGuidance));
    }
}
