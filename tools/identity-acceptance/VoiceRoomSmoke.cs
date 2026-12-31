#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Services.Voice;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private static bool RoomTest => Environment.GetEnvironmentVariable("GAIA_VOICE_TEST_ROOM") == "true";

    private void EnableRoomTest(Grid host)
    {
        var cache = Path.Combine(Path.GetTempPath(), "gaia-voice-smoke-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", cache);
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
            "--mute-audio --use-fake-device-for-media-stream --disable-background-timer-throttling");
        ServiceHost.Services.GetRequiredService<VoiceRoomAudioFactory>().Attach(host);
    }

    private static async Task WaitForDeviceAsync(WebView2 view, string field, int seconds = 10)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed.TotalSeconds < seconds)
        {
            if (await view.ExecuteScriptAsync("window.testRoom?." + field) == "true")
                return;

            await Task.Delay(100);
        }

        throw new TimeoutException($"The synthetic room device did not reach {field}.");
    }

    private static async Task AskRoomAsync(Grid host, VoiceChatViewModel vm, byte[] pcm, bool activity)
    {
        var call = vm.LiveCall;
        var view = host.Children.OfType<WebView2>().Single();
        var session = call.SessionId;
        Require(!string.IsNullOrEmpty(session), "Missing logical call.");
        await WaitForDeviceAsync(view, "active");
        await call.MicrophoneCommand.ExecuteAsync(null);
        await call.OutputCommand.ExecuteAsync(null);
        await WaitForDeviceAsync(view, "muted");
        await call.OutputCommand.ExecuteAsync(null);
        await call.MicrophoneCommand.ExecuteAsync(null);
        await WaitForDeviceAsync(view, "active");
        Trace("Verified microphone and speaker controls on the LiveKit tracks.");

        if (Environment.GetEnvironmentVariable("GAIA_VOICE_RECOVER_ROOM") == "true")
        {
            // A signaling-only reconnect can leave the existing media tracks active.
            Require(await view.ExecuteScriptAsync("window.testRoom.disconnect()") == "true",
                "The room did not have an open signaling socket.");
            await WaitForDeviceAsync(view, "reconnected", 25);
            await Until(() => call.Ready);
            Require(call.UsesRtc && call.SessionId == session, "Recovery substituted a different session.");
            view = host.Children.OfType<WebView2>().Single();
            await WaitForDeviceAsync(view, "active");
            Trace("Resumed the original room session after a signaling interruption.");
        }

        var start = Stopwatch.StartNew();
        Require(await view.ExecuteScriptAsync($"window.testRoom.ask('{Convert.ToBase64String(pcm)}')") == "true",
            "Could not inject synthetic speech into the room.");
        if (Environment.GetEnvironmentVariable("GAIA_VOICE_TEST_SCENARIO") == "FreshRoom")
            await Until(() => vm.Transcript.Contains("release", StringComparison.OrdinalIgnoreCase));
        else if (activity)
        {
            await Until(() => call.Tasks.Count > 0 && call.Tasks.All(task => !task.Active));
            await Task.Delay(5000);
        }
        else
        {
            await Until(() => vm.Transcript.Contains("sky", StringComparison.OrdinalIgnoreCase) &&
                vm.Transcript.Contains("blue", StringComparison.OrdinalIgnoreCase));
        }

        await WaitForDeviceAsync(view, "finished", 35);
        await view.ExecuteScriptAsync("window.testRoom.stop()");
        await WaitForDeviceAsync(view, "evidence?.length > 0");
        var encoded = JsonSerializer.Deserialize<string>(await view.ExecuteScriptAsync("window.testRoom.evidence"));
        var recording = Convert.FromBase64String(Required(encoded));
        Require(recording.Length > 2000, "Missing LiveKit response audio.");
        var file = Path.Combine(DirectoryPath, File.Exists(Path.Combine(DirectoryPath, "reply.webm")) ? "clarified.webm" : "reply.webm");
        await File.WriteAllBytesAsync(file, recording);
        Trace($"Captured {recording.Length} bytes from the remote audio track over {start.Elapsed.TotalSeconds:F1} seconds.");
    }
}
