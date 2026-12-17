using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Services.Voice;
using Gaia.Sdk.Contracts.Services.Common;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Services.Voice;
/// <summary>The window hosts an audio-only WebView for the lifetime of the call, including while minimized.</summary>
public sealed class VoiceRoomAudioFactory(ILoggerService logger) : IVoiceRoomAudioFactory
{
    private Panel? host;

    public void Attach(Panel panel) => host = panel;

    public IVoiceRoomAudio Create() => new VoiceRoomAudio(host ?? throw new InvalidOperationException("Voice audio host is unavailable."), logger);

    private sealed class VoiceRoomAudio(Panel host, ILoggerService logger) : IVoiceRoomAudio
    {
        private const string Origin = "https://gaia-voice.local";
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private WebView2? view;
        private bool disposed;
        private bool started;
        private int generation;
        private readonly VoiceRoomControlReceipt controlReceipts = new();
        private readonly VoiceMicrophoneDiagnostics microphoneDiagnostics = new();
        private VoiceMediaGrantDto? grant;
        private TaskCompletionSource loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource connected = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public event Action<bool>? ConnectionChanged;

        public event Action<Exception>? Failed;

        public VoiceRtcPlaybackReport? Playback { get; private set; }

        public async Task ConnectAsync(VoiceMediaGrantDto value, CancellationToken token)
        {
            if (disposed || started)
                throw new InvalidOperationException("Voice audio is already connected.");

            started = true;
            grant = value;
            generation = value.MediaGeneration;

            var startupStage = "host";

            try
            {
                await OnUi(async () =>
                {
                    if (disposed)
                        throw new OperationCanceledException();

                    view = new WebView2
                    {
                        Width = 1,
                        Height = 1,
                        Opacity = 0,
                        IsHitTestVisible = false,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Top
                    };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(view, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
                    host.Children.Add(view);
                    startupStage = "webview-initialize";

                    var environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, AudioCacheDirectory(), null);
                    var options = environment.CreateCoreWebView2ControllerOptions();
                    options.ProfileName = "GaiaVoiceAudio";
                    options.IsInPrivateModeEnabled = true;
                    await view.EnsureCoreWebView2Async(environment, options);

                    if (disposed)
                        throw new OperationCanceledException();

                    var core = view.CoreWebView2;
                    core.Settings.AreDevToolsEnabled = false;
                    core.Settings.AreDefaultContextMenusEnabled = false;
                    core.Settings.AreHostObjectsAllowed = false;
                    core.Settings.AreBrowserAcceleratorKeysEnabled = false;
                    core.Settings.IsStatusBarEnabled = false;
                    core.Settings.IsBuiltInErrorPageEnabled = false;
                    core.NavigationStarting += (_, args) =>
                    {
                        if (!Allowed(args.Uri))
                            args.Cancel = true;
                    };
                    core.NewWindowRequested += (_, args) => args.Handled = true;
                    core.DownloadStarting += (_, args) => args.Cancel = true;
                    core.PermissionRequested += (_, args) =>
                    {
                        // Native call controls start playback; the packaged bridge has no browser gesture.
                        args.SavesInProfile = false;
                        args.State = !disposed && started && Allowed(args.Uri) && args.PermissionKind is CoreWebView2PermissionKind.Microphone or CoreWebView2PermissionKind.Autoplay ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                    };
                    await core.Profile.SetPermissionStateAsync(CoreWebView2PermissionKind.Autoplay, Origin, CoreWebView2PermissionState.Allow);

                    if (disposed)
                        throw new OperationCanceledException();

                    core.ProcessFailed += (_, _) => Fail("webview-process");
                    core.WebMessageReceived += Received;
                    core.SetVirtualHostNameToFolderMapping("gaia-voice.local", Path.Combine(AppContext.BaseDirectory, "VoiceAudio"), CoreWebView2HostResourceAccessKind.DenyCors);
                    view.Source = new Uri(Origin + "/index.html");
                });
                startupStage = "bridge-load";
                await loaded.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
                await OnUi(() =>
                {
                    if (disposed)
                        throw new OperationCanceledException();

                    Post(new { type = "connect", generation, grant = value });
                    grant = null; // Credentials live only in the connecting room, never persisted or logged.

                    return Task.CompletedTask;
                });
                startupStage = "room-ready";
                await connected.Task.WaitAsync(TimeSpan.FromSeconds(25), token);
            }
            catch (Exception error)
            {
                logger.Warn($"Live RTC startup failed: stage={startupStage}; exception={error.GetType().Name}; hresult={error.HResult}");
                throw;
            }
        }

        private static string AudioCacheDirectory()
        {
            const int noPackage = unchecked((int)0x80073D54);
            try
            {
                return Path.Combine(Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path, "VoiceAudioWebView");
            }
            catch (InvalidOperationException error) when (error.HResult == noPackage)
            {
                // Unpackaged desktop builds have no Windows application data container.
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "GaiaFramework", "Desktop", "VoiceAudioWebView");
            }
        }

        private void Received(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            if (disposed || !Allowed(args.Source))
                return;

            try
            {
                if (args.WebMessageAsJson.Length > 8192)
                {
                    Fail();

                    return;
                }

                using var message = JsonDocument.Parse(args.WebMessageAsJson);
                var root = message.RootElement;
                var type = root.GetProperty("type").GetString();

                if (type == "loaded")
                {
                    loaded.TrySetResult();

                    return;
                }

                if (type == "microphone-diagnostics")
                {
                    microphoneDiagnostics.Observe(root, generation, controlReceipts, Environment.TickCount64, logger.Info);

                    return;
                }

                if (!root.TryGetProperty("generation", out var identity) || identity.GetInt32() != generation)
                    return;

                switch (type)
                {
                    case "connected":
                        connected.TrySetResult();
                        ConnectionChanged?.Invoke(true);
                        break;
                    case "reconnecting":
                        ConnectionChanged?.Invoke(false);
                        break;
                    case "failed":
                        var stage = root.TryGetProperty("stage", out var failureStage) ? failureStage.GetString() : null;
                        Fail(stage is "room" or "room-connect" or "room-identity" or "microphone" or "publish" or "track-identity" or "playback" or "playback-permission" or "playback-interrupted" or "playback-format" or "subscription" or "statistics" or "controls" ? stage : "bridge");
                        break;
                    case "controls-applied":
                        var outcome = controlReceipts.Accept(root, out var request);
                        if (outcome == VoiceRoomControlReceipt.Outcome.Invalid)
                        {
                            Fail("controls-receipt");

                            return;
                        }

                        if (outcome == VoiceRoomControlReceipt.Outcome.Applied && request != null)
                            logger.Info($"Live RTC controls applied: generation={request.Generation}; revision={request.Revision}; active={request.Active}; microphoneMuted={request.MicrophoneMuted}; outputMuted={request.OutputMuted}; microphoneEnabled={root.GetProperty("microphoneEnabled").GetBoolean()}; microphoneTrackMuted={root.GetProperty("microphoneTrackMuted").GetBoolean()}");
                        break;
                    case "playback":
                        var report = root.GetProperty("report").Deserialize<VoiceRtcPlaybackReport>(Json);
                        if (report == null || report.MediaGeneration != generation || report.Provenance != "rtc_track_statistics" || !double.IsFinite(report.PlaybackSeconds) || report.PlaybackSeconds < 0 || string.IsNullOrEmpty(report.AssistantTrackId) || string.IsNullOrEmpty(report.MicrophoneTrackId))
                        {
                            Fail();

                            return;
                        }

                        Playback = report;
                        break;
                }
            }
            catch
            {
                Fail();
            }
        }

        private void Fail(string stage = "bridge-message")
        {
            if (disposed)
                return;

            logger.Warn($"Live RTC audio failed: stage={stage}; generation={generation}");

            var error = new IOException("The call audio connection was lost.");
            connected.TrySetException(error);
            loaded.TrySetException(error);
            Dispose();
            Failed?.Invoke(error);
        }

        public void SetControls(bool active, bool microphoneMuted, bool outputMuted)
        {
            if (disposed)
                return;

            var request = controlReceipts.Create(generation, active, microphoneMuted, outputMuted);
            _ = SendControlsAsync(request);
        }

        private async Task SendControlsAsync(VoiceRoomControlReceipt.Request request)
        {
            try
            {
                await OnUi(() =>
                {
                    if (!disposed && controlReceipts.IsCurrent(request))
                        Post(new { type = "controls", generation = request.Generation, revision = request.Revision, active = request.Active, microphoneMuted = request.MicrophoneMuted, outputMuted = request.OutputMuted });

                    return Task.CompletedTask;
                });
            }
            catch (Exception error)
            {
                // A delayed dispatcher failure belongs only to its captured controls and call.
                if (disposed || !controlReceipts.IsCurrent(request))
                    return;

                logger.Warn($"Live RTC controls dispatch failed: generation={request.Generation}; revision={request.Revision}; exception={error.GetType().Name}; hresult={error.HResult}");
                Fail("controls-dispatch");
            }
        }

        private void Post(object value) => view?.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(value, Json));

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            started = false;
            grant = null;
            Playback = null;
            controlReceipts.Clear();
            connected.TrySetCanceled();
            loaded.TrySetCanceled();
            _ = OnUi(() =>
            {
                var previous = view;
                view = null;

                if (previous != null)
                {
                    if (previous.CoreWebView2 != null)
                        previous.CoreWebView2.WebMessageReceived -= Received;

                    previous.Close();
                    host.Children.Remove(previous);
                }

                return Task.CompletedTask;
            });
        }

        private Task OnUi(Func<Task> action)
        {
            if (host.DispatcherQueue.HasThreadAccess)
                return action();

            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            if (!host.DispatcherQueue.TryEnqueue(async () =>
            {
                try
                {
                    await action();
                    done.TrySetResult();
                }
                catch (Exception error)
                {
                    done.TrySetException(error);
                }
            }))
                done.TrySetException(new IOException("The call window is closing."));

            return done.Task;
        }

        private static bool Allowed(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host == "gaia-voice.local" && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment) && uri.AbsolutePath is "/" or "/index.html";
    }
}
