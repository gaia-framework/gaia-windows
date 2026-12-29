#nullable enable

using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Services.Voice;
using Gaia.Sdk.Insights;
using GaiaDesktop.Services.Voice;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.ViewModels.Voice;
using GaiaDesktop.WinUI.Services.Voice;
using GaiaDesktop.WinUI.Views.Controls.Voice;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Playback;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private async Task VerifyBriefingVoiceAsync(Grid surface, Access access)
    {
        using var server = new BriefingTransport();
        using var http = new HttpClient(server);
        var client = new InsightsClient(http, access, access, access);
        using var audio = new SyntheticCapture();
        var completed = 0;
        var player = new WindowsInsightOfferPlayer(() =>
        {
            var muted = new MediaPlayer { IsMuted = true };
            muted.MediaEnded += (_, _) => Interlocked.Increment(ref completed);
            return muted;
        });
        using var offer = new InsightVoiceOffer(client, access, player);
        using var coordinator = new VoiceCallCoordinator(offer);
        using var vm = new LiveCallViewModel(ServiceHost.Services.GetRequiredService<IDispatcherService>(), audio, null, coordinator);
        await coordinator.AcquireAsync(vm, () => Task.CompletedTask, default);
        var live = new LiveVoicePanel { ViewModel = vm, ShowDetails = false, Margin = new Thickness(24) };
        surface.Children.Clear();
        surface.Children.Add(live);
        vm.Begin(new SyntheticCall(), "conversation");
        await vm.ApplyAsync(CallEvent("voice.session.ready", new { recording = new { allowed = true } }));
        await Until(() => vm.HasBriefing);
        Require(completed == 1 && server.Answers == 0, "No private details before consent.");
        Require(Desc<Button>(live).Any(button => button.Content as string == "Read aloud") &&
            Desc<Button>(live).Any(button => button.Content as string == "Not now"), "Missing briefing choices.");
        await Shot(surface, "spoken-choices.png");
        audio.Talk();
        await vm.ApplyAsync(CallEvent("conversation.entry.added", new
        {
            entry = new { id = "user-turn", speaker = "user", revision = 1, text = "Read my", partial = true }
        }));
        Require(server.Answers == 0, "A partial phrase granted consent.");
        await vm.ApplyAsync(CallEvent("conversation.entry.added", new
        {
            entry = new { id = "assistant-turn", speaker = "assistant", revision = 1, text = "Okay." }
        }));
        await Task.Delay(600);
        await vm.ApplyAsync(CallEvent("conversation.entry.updated", new
        {
            entry = new { id = "user-turn", speaker = "user", revision = 2, text = "Read my briefing." }
        }));
        await Until(() => completed == 2);
        Require(server.Answers == 1 && !vm.HasBriefing, "Expected one in-session spoken acceptance.");
        Trace("Windows speech synthesis and muted native playback completed for the invitation and approved details after simulated caller speech.");
        coordinator.Release(vm);
    }

    private static JsonElement CallEvent(string type, object payload) =>
        JsonSerializer.SerializeToElement(new { type, sessionId = "session", conversationId = "conversation", generation = 1, epoch = 1, payload });

    private sealed class BriefingTransport : HttpMessageHandler
    {
        private readonly Guid offerId = Guid.NewGuid();

        public int Answers { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Require(request.RequestUri!.IsLoopback, "Only synthetic traffic is allowed.");
            var path = request.RequestUri.Segments[^1];
            object body = path switch
            {
                "preferences" => new InsightPreferences { Enabled = true, Voice = true, QuietStart = "00:00", QuietEnd = "00:00" },
                "status" => new InsightStatus(true, false, true, null, true, true, DateTimeOffset.UtcNow)
                    { ContinuityEnabled = true, VoiceEnabled = true },
                "voice" => await VoiceAsync(request, cancellationToken),
                _ => throw new InvalidOperationException("Unexpected synthetic request.")
            };
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
        }

        private async Task<object> VoiceAsync(HttpRequestMessage request, CancellationToken token)
        {
            var input = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            Require(input.GetProperty("conversationId").GetString() == "conversation" &&
                input.GetProperty("sessionId").GetString() == "session", "Mismatched call.");
            if (input.TryGetProperty("briefing", out var enabled) && enabled.GetBoolean())
                return new { announcement = InsightVoiceOffer.Prompt, offerId, count = 2 };

            Require(input.GetProperty("offerId").GetGuid() == offerId && input.GetProperty("answer").GetString() == "accept",
                "Unexpected invitation response.");
            Answers++;
            return new { briefing = "The release passed. Two applications are ready." };
        }
    }

    private sealed class SyntheticCapture : IAudioSessionService
    {
        public event Action<byte[]>? AudioChunkCaptured;

        public void Talk() => AudioChunkCaptured?.Invoke([0, 80]);

        public Task StartRecordingAsync() => Task.CompletedTask;

        public void StopRecording()
        {
            // This test uses no physical microphone.
        }

        public void ClearPlayer()
        {
            // The fake player holds no audio buffers.
        }

        public Task PlayAudioFromBase64(string base64Data) => Task.CompletedTask;

        public Task WaitForPlaybackCompletionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Dispose()
        {
            // The fake session owns no device resources.
        }
    }

    private sealed class SyntheticCall : ILiveVoiceSession
    {
        public bool IsOpen => true;

        public string SessionId => "session";

        public Task ConfigureAsync(RealtimeVoiceConfigureOptions options, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SendTextAsync(string text, string platform, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SendToolApprovalDecisionAsync(string approvalRequestId, string decision, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SendPlaybackCompletedAsync(string continuationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SendAudioAsync(byte[] audio, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<RealtimeVoiceSessionMessage> ReceiveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task CloseAsync(string reason, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetMicrophoneMutedAsync(bool muted, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetOutputMutedAsync(bool muted, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetRecordingAsync(bool enabled, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ReportPlaybackAsync(VoicePlaybackReport report, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
