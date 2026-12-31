using Gaia.Sdk.Media;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Services.Files;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    private CancellationTokenSource? _clipUpload;

    public bool UploadingClip => _clipUpload != null;

    public string UploadStatus { get; private set; } = "";

    public double UploadPercent { get; private set; }

    public bool UploadIndeterminate { get; private set; }

    private CancellationTokenSource? BeginClipUpload(DefaultChatRequest request, IReadOnlyList<string>? paths)
    {
        var limits = InputLimits;
        var fileCount = paths?.Count(path => ChatMediaAttachment.Kind(path) switch
        {
            "video" => limits?.MaxVideoUploadBytes is > 0,
            "audio" => ChatMediaAttachment.SupportsAudioUploads(limits),
            _ => false,
        }) ?? 0;
        if (fileCount == 0) return null;

        var currentFile = 0;
        var source = new CancellationTokenSource();
        _clipUpload = source;
        request.UploadCancellation = source.Token;
        request.UploadProgress = new Progress<MediaUploadProgress>(progress =>
        {
            if (!ReferenceEquals(_clipUpload, source) || _isDisposed) return;

            if (progress.Stage == MediaUploadStage.Hashing && progress.ProcessedBytes == 0) currentFile++;
            ReportUploadProgress(progress, fileCount, currentFile);
        });
        request.OnUploadsFinished = () => _dispatcherService.RunOnUIThreadAsync(() => EndClipUpload(source));

        UpdateUploadStatus(limits?.UploadPartBytes is > 0 ? "Preparing attachments…" : "Uploading video…");
        NotifyClipUploadChanged();
        return source;
    }

    private void ReportUploadProgress(MediaUploadProgress progress, int fileCount, int currentFile)
    {
        var position = fileCount > 1 ? $" {currentFile} of {fileCount}" : "";
        var action = progress.Stage switch
        {
            MediaUploadStage.Hashing => "Checking",
            MediaUploadStage.Uploading => "Uploading",
            _ => "Saving",
        };

        var percent = 100.0 * progress.ProcessedBytes / progress.Size;
        if (progress.Stage == MediaUploadStage.Finalizing)
            UpdateUploadStatus($"{action}{position} · {progress.FileName}");
        else
            UpdateUploadStatus($"{action}{position} · {percent:0}% · {progress.FileName}", percent);
    }

    private void EndClipUpload(CancellationTokenSource? source)
    {
        if (source == null || !ReferenceEquals(_clipUpload, source)) return;

        _clipUpload = null;
        NotifyClipUploadChanged();
    }

    private void NotifyClipUploadChanged()
    {
        OnPropertyChanged(nameof(UploadingClip));
        OnPropertyChanged(nameof(SendActionLabel));
    }

    private void UpdateUploadStatus(string label, double? percent = null)
    {
        UploadStatus = label;
        UploadIndeterminate = percent == null;
        UploadPercent = percent ?? 0;
        OnPropertyChanged(nameof(UploadIndeterminate));
        OnPropertyChanged(nameof(UploadStatus));
        OnPropertyChanged(nameof(UploadPercent));
    }
}
