using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.Services.Voice;

namespace GaiaDesktop.Shared.ViewModels.Voice;

public sealed partial class LiveCallViewModel
{
    private readonly ILiveCamera? camera;
    private CancellationTokenSource? discovering;
    private CancellationTokenSource? sharing;
    private IReadOnlyList<LiveCameraSource> cameras = [];
    private LiveCameraSource? selectedCamera;
    private bool cameraAccessDenied;
    private bool videoAllowed;
    private bool textAllowed = true;
    private string cameraStatus = "";
    private byte[]? cameraPreview;

    public bool AcceptsText => textAllowed;

    public bool ShowCallEditor => ShowCallControls && Ready && AcceptsText;

    public bool ShowCamera => Ready && videoAllowed && camera != null;

    public bool SharingCamera => sharing != null;

    public string CameraLabel => SharingCamera ? "Stop sharing" :
        discovering != null || ShowCameraPicker ? "Cancel" : "Share camera";

    public IReadOnlyList<LiveCameraSource> Cameras
    {
        get => cameras;
        private set
        {
            SetProperty(ref cameras, value);
            OnPropertyChanged(nameof(ShowCameraPicker));
        }
    }

    public LiveCameraSource? SelectedCamera
    {
        get => selectedCamera;
        set
        {
            if (SetProperty(ref selectedCamera, value))
                StartCameraCommand.NotifyCanExecuteChanged();
        }
    }

    public bool ShowCameraPicker => Cameras.Count > 0;

    public bool CameraAccessDenied
    {
        get => cameraAccessDenied;
        private set => SetProperty(ref cameraAccessDenied, value);
    }

    public string CameraStatus
    {
        get => cameraStatus;
        private set => SetProperty(ref cameraStatus, value);
    }

    public byte[]? CameraPreview
    {
        get => cameraPreview;
        private set => SetProperty(ref cameraPreview, value);
    }

    private void ApplyInputCapabilities(JsonElement payload)
    {
        videoAllowed = false;
        textAllowed = true;

        if (payload.TryGetProperty("model", out var model) && model.TryGetProperty("capabilities", out var capabilities)
            && capabilities.ValueKind == JsonValueKind.Object)
        {
            videoAllowed = capabilities.TryGetProperty("continuousVideo", out var video) && video.ValueKind == JsonValueKind.True;
            textAllowed = !capabilities.TryGetProperty("textContext", out var text) || text.ValueKind != JsonValueKind.False;
        }

        OnPropertyChanged(nameof(AcceptsText));
    }

    [RelayCommand]
    private void ToggleCamera()
    {
        if (SharingCamera || discovering != null || ShowCameraPicker)
        {
            StopCamera();
            return;
        }

        if (!ShowCamera || session == null || camera == null || lifetime == null)
            return;

        discovering = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        CameraAccessDenied = false;
        CameraStatus = "Looking for cameras…";
        NotifyCamera();
        _ = ListCamerasAsync(camera, discovering);
    }

    private async Task ListCamerasAsync(ILiveCamera capture, CancellationTokenSource owner)
    {
        try
        {
            var sources = await capture.ListAsync(owner.Token);
            if (owner.IsCancellationRequested)
                return;

            Cameras = sources;
            SelectedCamera = sources.Count == 0 ? null : sources[0];
            CameraStatus = sources.Count == 0 ? "No camera found. Connect a camera and try again, or continue with audio." : "";
        }
        catch (Exception error)
        {
            if (!owner.IsCancellationRequested)
            {
                CameraAccessDenied = error is UnauthorizedAccessException;
                CameraStatus = CameraAccessDenied ? CameraPermissionMessage : "Couldn’t find cameras. Your audio call can continue.";
            }
        }
        finally
        {
            if (ReferenceEquals(discovering, owner))
            {
                discovering = null;
                NotifyCamera();
            }

            owner.Dispose();
        }
    }

    private const string CameraPermissionMessage = "Camera access is off. Allow camera access for desktop apps, then try again.";

    private bool CanStartCamera => SelectedCamera != null && Cameras.Contains(SelectedCamera);

    [RelayCommand(CanExecute = nameof(CanStartCamera))]
    private void StartCamera()
    {
        if (!ShowCamera || session == null || camera == null || lifetime == null || !CanStartCamera)
            return;

        var source = SelectedCamera!;
        Cameras = [];
        SelectedCamera = null;
        sharing = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        CameraStatus = "Starting camera…";
        NotifyCamera();
        _ = StreamCameraAsync(camera, source, session, sharing);
    }

    public void StopCamera()
    {
        var discovery = discovering;
        discovering = null;
        discovery?.Cancel();
        Cameras = [];
        SelectedCamera = null;
        CameraAccessDenied = false;
        var previous = sharing;
        sharing = null;
        previous?.Cancel();
        CameraPreview = null;
        CameraStatus = "";
        NotifyCamera();
    }

    private void NotifyCamera()
    {
        OnPropertyChanged(nameof(SharingCamera));
        OnPropertyChanged(nameof(CameraLabel));
    }

    private async Task StreamCameraAsync(ILiveCamera capture, LiveCameraSource source, ILiveVoiceSession current, CancellationTokenSource owner)
    {
        var token = owner.Token;
        var failure = "Camera unavailable. Check the camera connection or close other camera apps. Your call can continue.";
        var denied = false;

        try
        {
            await capture.StreamAsync(source, async jpeg =>
            {
                token.ThrowIfCancellationRequested();
                await current.SendVideoFrameAsync(jpeg, token);
                token.ThrowIfCancellationRequested();

                await dispatcher.RunOnUIThreadAsync(() =>
                {
                    if (!ReferenceEquals(sharing, owner) || token.IsCancellationRequested)
                        return;

                    CameraPreview = jpeg;
                    CameraStatus = $"Sharing {source.Name}";
                });
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (UnauthorizedAccessException)
        {
            denied = true;
            failure = CameraPermissionMessage;
        }
        catch (FileNotFoundException)
        {
            failure = "No camera found. Connect a camera to share video or continue with audio.";
        }
        catch (Exception)
        {
            // A camera failure must not disconnect an active audio call.
        }
        finally
        {
            if (ReferenceEquals(sharing, owner))
            {
                StopCamera();
                CameraAccessDenied = denied;
                CameraStatus = failure;
            }

            owner.Dispose();
        }
    }
}
