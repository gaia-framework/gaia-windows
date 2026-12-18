using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Voice;

namespace GaiaDesktop.Tests;

public sealed partial class LiveCallViewModelTests
{
    private static readonly string[] ClientOnly = ["client"];
    private static readonly string[] ClientAndProvider = ["client", "responses"];
    private const string CameraModelId = "openai:gpt-live-1.2";

    private static VoiceModelDto CameraModel(bool enabled = true, int? fps = null) => new()
    {
        Id = CameraModelId,
        Runtime = "live",
        WebsocketRoute = "/live",
        ProtocolVersion = 1,
        Capabilities = new() { ContinuousVideo = enabled, VideoStreamFps = fps }
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CameraIsExplicitIndependentOfAudioAndNeverRestartsOnRecovery(bool textContext)
    {
        using var audio = new Audio();
        var camera = new Camera();
        var session = new RecoveringSession();
        using var call = new LiveCallViewModel(new Dispatcher(), audio, null, camera: camera);
        call.Begin(session, selectedModel: CameraModel());
        Assert.False(call.ShowCamera);

        await call.ApplyAsync(CameraReady(textContext));
        Assert.True(call.ShowCamera);
        Assert.Equal(textContext, call.ShowCallEditor);
        Assert.Equal(0, camera.Opened);

        call.Input.Text = "New turn";
        Assert.Equal(textContext, call.Input.SendCommand.CanExecute(null));

        call.ToggleCameraCommand.Execute(null);
        Assert.True(call.ShowCameraPicker);
        Assert.False(call.SharingCamera);
        Assert.Equal(0, camera.Opened);
        call.SelectedCamera = call.Cameras[1];
        call.StartCameraCommand.Execute(null);
        Assert.Equal("usb", camera.Source?.Id);
        Assert.True(call.SharingCamera);
        Assert.Same(camera.Source, call.CameraPreview?.Camera);
        Assert.Equal(camera.Jpeg, Assert.Single(session.CameraFrames));

        await call.ApplyAsync(Event(new { type = "voice.playback.clear" }));
        Assert.Equal(1, audio.Clears);
        Assert.True(call.SharingCamera);

        session.Recover();
        Assert.True(camera.Token.IsCancellationRequested);
        Assert.False(call.ShowCamera);
        Assert.False(call.SharingCamera);
        Assert.Null(call.CameraPreview);

        await call.ApplyAsync(CameraReady(textContext));
        Assert.True(call.ShowCamera);
        Assert.False(call.SharingCamera);
        Assert.Equal(1, camera.Opened);

        call.ToggleCameraCommand.Execute(null);
        call.StartCameraCommand.Execute(null);
        await camera.Reopened.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, camera.Opened);
        call.StopCamera();
        Assert.False(call.SharingCamera);
        Assert.True(camera.Token.IsCancellationRequested);
        Assert.True(call.Ready);

        call.ToggleCameraCommand.Execute(null);
        call.StartCameraCommand.Execute(null);
        call.StopAudio();
        Assert.True(camera.Token.IsCancellationRequested);
        Assert.Null(call.CameraPreview);
    }

    [Theory]
    [InlineData(30, 60, 30)]
    [InlineData(60, 30, 30)]
    [InlineData(60, 60, 60)]
    [InlineData(null, 30, 0)]
    [InlineData(60, null, 0)]
    [InlineData(60, 61, 0)]
    public async Task CameraSwitchKeepsNegotiatedRateAndRequiresExplicitConsentAfterStop(
        int? advertised, int? ready, int expected)
    {
        using var audio = new Audio();
        var camera = new Camera();
        using var call = new LiveCallViewModel(new Dispatcher(), audio, null, camera: camera);
        call.Begin(new Session(), selectedModel: CameraModel(fps: advertised));
        await call.ApplyAsync(CameraReady(true, videoStreamFps: ready));
        Assert.False(call.CanSwitchCamera);
        call.SwitchCameraCommand.Execute(null);
        Assert.Equal(0, camera.Opened);

        call.ToggleCameraCommand.Execute(null);
        call.StartCameraCommand.Execute(null);
        Assert.Equal(expected, call.CameraPreview?.StreamFps);
        Assert.True(call.CanSwitchCamera);
        Assert.False(call.ShowCameraPicker);
        Assert.Equal("Switch to USB camera", call.SwitchCameraLabel);
        var original = camera.Token;

        call.SwitchCameraCommand.Execute(null);
        await camera.Reopened.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(original.IsCancellationRequested);
        Assert.Equal("usb", call.CameraPreview?.Camera.Id);
        Assert.Equal(expected, call.CameraPreview?.StreamFps);
        Assert.Equal("Switch to Built-in", call.SwitchCameraLabel);

        call.StopCamera();
        call.SwitchCameraCommand.Execute(null);
        Assert.True(camera.Token.IsCancellationRequested);
        Assert.Null(call.CameraPreview);
        Assert.False(call.CanSwitchCamera);
        Assert.True(call.Ready);
        Assert.Equal(2, camera.Opened);
    }

    [Theory]
    [InlineData(false, CameraModelId, true)]
    [InlineData(true, CameraModelId, false)]
    [InlineData(true, "openai:gpt-live-1.1", true)]
    [InlineData(true, null, true)]
    public async Task CameraRequiresMatchingCatalogAndReadyCapabilitiesAcrossRecovery(
        bool catalogVideo, string? readyModel, bool readyVideo)
    {
        using var audio = new Audio();
        var camera = new Camera();
        var session = new RecoveringSession();
        using var call = new LiveCallViewModel(new Dispatcher(), audio, null, camera: camera);
        call.Begin(session, selectedModel: CameraModel(catalogVideo));
        await call.ApplyAsync(CameraReady(true));
        Assert.Equal(catalogVideo, call.ShowCamera);

        session.Recover();
        await call.ApplyAsync(CameraReady(true, continuousVideo: readyVideo, id: readyModel));
        call.ToggleCameraCommand.Execute(null);

        Assert.True(call.Ready);
        Assert.False(call.ShowCamera);
        Assert.False(call.ShowCameraPicker);
        Assert.Equal(0, camera.Opened);
        Assert.Empty(session.CameraFrames);
    }

    [Fact]
    public async Task SwitchingToAnAudioOnlyCallStopsCaptureAndReturningNeedsFreshConsent()
    {
        using var audio = new Audio();
        var camera = new Camera();
        using var call = new LiveCallViewModel(new Dispatcher(), audio, null, camera: camera);
        call.Begin(new Session(), selectedModel: CameraModel());
        await call.ApplyAsync(CameraReady(true, providerTools: true));
        Assert.True(call.ShowVideoDelegationNotice);
        call.ToggleCameraCommand.Execute(null);
        call.StartCameraCommand.Execute(null);
        Assert.True(call.SharingCamera);

        var audioOnly = new Session();
        call.Begin(audioOnly);
        await call.ApplyAsync(CameraReady(true, continuousVideo: false));

        Assert.True(camera.Token.IsCancellationRequested);
        Assert.Null(call.CameraPreview);
        Assert.False(call.ShowCamera);
        Assert.False(call.ShowVideoDelegationNotice);
        Assert.False(call.SharingCamera);
        call.ToggleCameraCommand.Execute(null);
        Assert.False(call.ShowCameraPicker);
        Assert.Empty(audioOnly.CameraFrames);
        Assert.True(call.Ready);

        call.Begin(new Session(), selectedModel: CameraModel());
        await call.ApplyAsync(CameraReady(true));
        Assert.True(call.ShowCamera);
        Assert.False(call.ShowVideoDelegationNotice);
        Assert.False(call.SharingCamera);
        Assert.Equal(1, camera.Opened);
    }

    [Fact]
    public async Task DismissingPickerAndDenyingCameraLeaveAudioActive()
    {
        using var audio = new Audio();
        var camera = new Camera { Denied = true };
        using var call = new LiveCallViewModel(new Dispatcher(), audio, null, camera: camera);
        call.Begin(new Session(), selectedModel: CameraModel());
        await call.ApplyAsync(CameraReady(true));

        call.ToggleCameraCommand.Execute(null);
        call.ToggleCameraCommand.Execute(null);
        Assert.False(call.ShowCameraPicker);
        Assert.Equal(0, camera.Opened);

        call.ToggleCameraCommand.Execute(null);
        call.StartCameraCommand.Execute(null);
        Assert.True(call.CameraAccessDenied);
        Assert.False(call.SharingCamera);
        Assert.True(call.Ready);
        Assert.Empty(call.Error);
    }

    [Fact]
    public async Task CameraIsUnavailableOnOlderModelsAndDeviceFailurePreservesSpeech()
    {
        using var audio = new Audio();
        var camera = new Camera { Missing = true };
        var session = new Session();
        using var call = new LiveCallViewModel(new Dispatcher(), audio, null, camera: camera);
        call.Begin(session);
        await call.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = true } }));
        Assert.False(call.ShowCamera);
        Assert.True(call.ShowCallEditor);
        call.ToggleCameraCommand.Execute(null);
        Assert.Equal(0, camera.Opened);

        call.Begin(session, selectedModel: CameraModel());
        await call.ApplyAsync(CameraReady(false));
        call.ToggleCameraCommand.Execute(null);
        Assert.Contains("No camera", call.CameraStatus);
        Assert.False(call.SharingCamera);
        Assert.Empty(session.CameraFrames);
        Assert.True(call.Ready);

        await call.ApplyAsync(Event(new { type = "voice.audio.delta", audioSequence = 1, audio = "AAAA" }));
        Assert.Equal(1, audio.Played);
        Assert.Empty(call.Error);
    }

    private static JsonElement CameraReady(bool textContext, bool continuousVideo = true, bool providerTools = false,
        string? id = CameraModelId, int? videoStreamFps = null) => Event(new
    {
        type = "voice.session.ready",
        model = new
        {
            id,
            capabilities = new
            {
                continuousVideo,
                videoStreamFps,
                textContext,
                delegationModes = providerTools ? ClientAndProvider : ClientOnly
            }
        },
        recording = new { allowed = false }
    });

    private sealed record TestPreview(LiveCameraSource Device, int Fps) : LiveCameraPreview(Device, Fps);

    private sealed class Camera : ILiveCamera
    {
        public bool Missing { get; init; }

        public bool Denied { get; init; }

        public LiveCameraSource? Source { get; private set; }

        public int Opened { get; private set; }

        public TaskCompletionSource Reopened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken Token { get; private set; }

        public byte[] Jpeg { get; } = [0xff, 0xd8, 0xff, 0xd9];

        public Task<IReadOnlyList<LiveCameraSource>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LiveCameraSource>>(Missing ? [] : [new("front", "Built-in"), new("usb", "USB camera")]);

        public async Task StreamAsync(LiveCameraSource source, Action<LiveCameraPreview> attachPreview,
            LiveCameraSender sender, CancellationToken cancellationToken)
        {
            Source = source;
            Opened++;
            Token = cancellationToken;

            if (Denied)
                throw new UnauthorizedAccessException();

            attachPreview(new TestPreview(source, sender.StreamFps));
            await sender.SendJpeg(Jpeg);
            if (Opened > 1)
                Reopened.TrySetResult();

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }
}
