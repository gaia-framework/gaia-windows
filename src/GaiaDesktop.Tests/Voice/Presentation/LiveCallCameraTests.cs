using System.Text.Json;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Voice;

namespace GaiaDesktop.Tests;

public sealed partial class LiveCallViewModelTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CameraIsExplicitIndependentOfAudioAndNeverRestartsOnRecovery(bool textContext)
    {
        using var audio = new Audio();
        var camera = new Camera();
        var session = new RecoveringSession();
        using var call = new LiveCallViewModel(new Dispatcher(), audio, null, camera: camera);
        call.Begin(session);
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
        Assert.Same(camera.Jpeg, call.CameraPreview);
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

    [Fact]
    public async Task DismissingPickerAndDenyingCameraLeaveAudioActive()
    {
        using var audio = new Audio();
        var camera = new Camera { Denied = true };
        using var call = new LiveCallViewModel(new Dispatcher(), audio, null, camera: camera);
        call.Begin(new Session());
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

        call.Begin(session);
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

    private static JsonElement CameraReady(bool textContext) => Event(new
    {
        type = "voice.session.ready",
        model = new { capabilities = new { continuousVideo = true, textContext } },
        recording = new { allowed = false }
    });

    private sealed class Camera : ILiveCamera
    {
        public bool Missing { get; init; }

        public bool Denied { get; init; }

        public LiveCameraSource? Source { get; private set; }

        public int Opened { get; private set; }

        public CancellationToken Token { get; private set; }

        public byte[] Jpeg { get; } = [0xff, 0xd8, 0xff, 0xd9];

        public Task<IReadOnlyList<LiveCameraSource>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LiveCameraSource>>(Missing ? [] : [new("front", "Built-in"), new("usb", "USB camera")]);

        public async Task StreamAsync(LiveCameraSource source, Func<byte[], Task> send, CancellationToken cancellationToken)
        {
            Source = source;
            Opened++;
            Token = cancellationToken;

            if (Denied)
                throw new UnauthorizedAccessException();

            await send(Jpeg);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }
}
