using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Services.Voice;

namespace GaiaDesktop.Shared.ViewModels.Voice;
/// <summary>Structured execution content remains separate from spoken captions.</summary>
public sealed class VoiceTaskContentViewModel : ObservableObject
{
    public MessageContentItem Item { get; }

    public bool IsImage => Item.Type == "image";

    public bool IsTool => Item.Type == "tool_invocation";
    public bool IsReasoning => Item.Type == "reasoning_text";
    public bool ShowText => !IsReasoning
        && (!Item.ContentSpacing.LiveFollowsProgress || !string.IsNullOrWhiteSpace(Item.Text));
    public bool ShowError => !Item.ContentSpacing.LivePrecedesProgress || !string.IsNullOrWhiteSpace(Error);
    public bool ShowToolImages => !Item.ContentSpacing.LivePrecedesProgress || Item.HasToolImages;

    internal void RefreshSpacing()
    {
        OnPropertyChanged(nameof(ShowText));
        OnPropertyChanged(nameof(ShowError));
        OnPropertyChanged(nameof(ShowToolImages));
    }

    private string toolStatusLabel = "";

    public string ToolStatusLabel
    {
        get => toolStatusLabel;
        private set => SetProperty(ref toolStatusLabel, value);
    }

    internal void RefreshTaskStatus(string taskStatus)
    {
        ToolStatusLabel = Item.GetToolStatusLabel(taskStatus);
    }

    public bool IsDownloadable => (Item.Type is "file" or "document" or "audio" or "video") && !string.IsNullOrWhiteSpace(Item.MediaId);

    private string error = "";

    public string Error
    {
        get => error;
        private set
        {
            if (SetProperty(ref error, value))
            {
                OnPropertyChanged(nameof(ShowError));
            }
        }
    }

    public IAsyncRelayCommand DownloadCommand { get; }

    public VoiceTaskContentViewModel(MessageContentItem item, IVoiceSessionDataService data)
    {
        Item = item;
        ToolStatusLabel = item.ToolStatusLabel;
        DownloadCommand = new AsyncRelayCommand(async () =>
        {
            try
            {
                Error = "";
                await data.DownloadArtifactAsync(Item.MediaId!);
            }
            catch (OperationCanceledException)
            {
                // Dismissing the save picker cancels the download.
            }
            catch
            {
                Error = "The file could not be downloaded. Try again to refresh its access.";
            }
        }, () => IsDownloadable);
    }
}
