using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Voice;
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
    private string? cameraModelId;
    private int catalogStreamFps;
    private int streamFps;
    private bool videoAllowed;
    private bool textAllowed = true;
    private string cameraStatus = "";
    private LiveCameraPreview? cameraPreview;
    private Task cameraStream = Task.CompletedTask;
    private int cameraIndex;

    public bool AcceptsText => textAllowed;

    public bool ShowCallEditor => ShowCallControls && Ready && AcceptsText;

    public bool ShowCamera => Ready && videoAllowed && camera != null;

    public bool ShowVideoDelegationNotice { get; private set; }

    public string CameraGuidance => streamFps > 0
        ? $"Share live video at up to {streamFps} fps. Muting the microphone keeps the camera on."
        : "GAIA sends up to one frame per second to your voice model. Muting the microphone keeps the camera on.";

    public bool SharingCamera => sharing != null;

    public string CameraLabel
    {
        get
        {
            if (SharingCamera)
                return "Stop sharing";

            if (discovering != null || ShowCameraPicker)
                return "Cancel";

            return "Share camera";
        }
    }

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

    public bool ShowCameraPicker => !SharingCamera && Cameras.Count > 0;

    public bool CanSwitchCamera => SharingCamera && Cameras.Count > 1;

    public string SwitchCameraLabel => CanSwitchCamera ? $"Switch to {Cameras[(cameraIndex + 1) % Cameras.Count].Name}" : "";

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

    public LiveCameraPreview? CameraPreview
    {
        get => cameraPreview;
        private set => SetProperty(ref cameraPreview, value);
    }

    private void ApplyInputCapabilities(JsonElement payload)
    {
        videoAllowed = false;
        streamFps = 0;
        ShowVideoDelegationNotice = false;
        textAllowed = true;

        if (payload.TryGetProperty("model", out var model) && model.TryGetProperty("capabilities", out var capabilities)
            && capabilities.ValueKind == JsonValueKind.Object)
        {
            videoAllowed = !string.IsNullOrWhiteSpace(cameraModelId)
                && model.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.ValueEquals(cameraModelId)
                && capabilities.TryGetProperty("continuousVideo", out var video) && video.ValueKind == JsonValueKind.True;
            if (videoAllowed && capabilities.TryGetProperty("videoStreamFps", out var rate)
                && rate.ValueKind == JsonValueKind.Number && rate.TryGetInt32(out var fps) && fps is > 0 and <= 60)
                streamFps = Math.Min(catalogStreamFps, fps);

            if (videoAllowed && streamFps == 0 && VoiceModelDto.RequiresH264(cameraModelId!, catalogStreamFps))
            {
                videoAllowed = false;
                CameraStatus = "Live video is unavailable for this call. Your audio call can continue.";
            }

            ShowVideoDelegationNotice = videoAllowed
                && capabilities.TryGetProperty("delegationModes", out var modes)
                && modes.ValueKind == JsonValueKind.Array
                && modes.EnumerateArray().Any(mode => mode.ValueKind == JsonValueKind.String && mode.ValueEquals("responses"));
            textAllowed = !capabilities.TryGetProperty("textContext", out var text) || text.ValueKind != JsonValueKind.False;
        }

        OnPropertyChanged(nameof(AcceptsText));
        OnPropertyChanged(nameof(CameraGuidance));
        OnPropertyChanged(nameof(ShowVideoDelegationNotice));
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
        catch (Exception exception)
        {
            if (!owner.IsCancellationRequested)
            {
                CameraAccessDenied = exception is UnauthorizedAccessException;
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

    private bool CanStartCamera => ShowCameraPicker && SelectedCamera != null && Cameras.Contains(SelectedCamera);

    [RelayCommand(CanExecute = nameof(CanStartCamera))]
    private void StartCamera()
    {
        if (!CanStartCamera)
            return;

        ShareCamera(SelectedCamera!);
    }

    [RelayCommand]
    private void SwitchCamera()
    {
        if (CanSwitchCamera)
            ShareCamera(Cameras[(cameraIndex + 1) % Cameras.Count]);
    }

    private void ShareCamera(LiveCameraSource source)
    {
        if (!ShowCamera || session == null || camera == null || lifetime == null)
            return;

        var previous = sharing;
        sharing = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        previous?.Cancel();
        CameraPreview = null;
        cameraIndex = Cameras.TakeWhile(item => item != source).Count();
        CameraStatus = "Starting camera…";
        NotifyCamera();
        cameraStream = StreamCameraAsync(camera, source, session, sharing, cameraStream);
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
        OnPropertyChanged(nameof(ShowCameraPicker));
        OnPropertyChanged(nameof(CanSwitchCamera));
        OnPropertyChanged(nameof(SwitchCameraLabel));
        StartCameraCommand.NotifyCanExecuteChanged();
    }

    private async Task StreamCameraAsync(ILiveCamera capture, LiveCameraSource source, ILiveVoiceSession current,
        CancellationTokenSource owner, Task previous)
    {
        var token = owner.Token;
        var failure = "Camera unavailable. Check the camera connection or close other camera apps. Your call can continue.";
        var denied = false;

        try
        {
            // Let Windows release the previous reader before opening another one, even on rapid switches.
            await previous;
            token.ThrowIfCancellationRequested();

            var sender = new LiveCameraSender(streamFps, streamFps > 0
                ? h264 => current.SendVideoAccessUnitAsync(h264, token)
                : jpeg => current.SendVideoFrameAsync(jpeg, token));

            await capture.StreamAsync(source, preview =>
            {
                if (!ReferenceEquals(sharing, owner) || token.IsCancellationRequested)
                    return;

                CameraPreview = preview;
                var rate = preview.StreamFps > 0 ? $"up to {preview.StreamFps} fps" : "1 frame per second";
                CameraStatus = $"Sharing {preview.Camera.Name} · {rate}";
            }, sender, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Stopping camera sharing cancels the stream.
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
            if (streamFps > 0)
                failure = "Live video is unavailable. Check your camera and Windows H.264 support. Your audio call can continue.";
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
