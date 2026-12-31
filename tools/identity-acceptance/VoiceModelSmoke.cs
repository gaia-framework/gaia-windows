#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Memories;
using Gaia.Sdk.Voice;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Views.Controls.Voice;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NAudio.Wave;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private const string CompletedStatus = "completed";
    private const string FindWorkTool = "find_work";
    private const string VoiceScenarioVariable = "GAIA_VOICE_TEST_SCENARIO";

    private static async Task VerifyCallDetailsAsync(Grid surface, VoiceChatViewModel vm)
    {
        var details = Desc<Button>(surface).Single(button => button.Content as string == "Call details");
        var flyout = (Flyout)details.Flyout;
        flyout.ShowAt(details);
        try
        {
            await Until(() => flyout.IsOpen && flyout.Content is FrameworkElement { ActualHeight: > 0 });
            await Until(() => Desc<TextBlock>(flyout.Content).Any(label => label.Text == vm.CallInstructionsSummary));
            var labels = Desc<TextBlock>(flyout.Content).Select(label => label.Text).ToList();
            Require(labels.Contains(Required(vm.SelectedVoiceModel).DisplayLabel), "Missing model in compact call details.");
            Require(labels.Contains(Required(vm.SelectedRealtimeVoice).DisplayLabel), "Missing voice in compact call details.");
            Require(labels.Contains(vm.CallInstructionsSummary), "Missing call instructions in compact call details.");
            Trace("Verified compact call details and instructions.");
        }
        finally
        {
            flyout.Hide();
        }
    }

    private static async Task VerifyVoicePickerAsync(Grid surface, VoiceChatViewModel vm)
    {
        var picker = Desc<VoicePicker>(surface).Single();
        await Until(() => picker.SelectedVoice != null && picker.SelectedVoice == vm.SelectedRealtimeVoice);

        var button = Desc<DropDownButton>(picker).Single();
        if (button.Visibility == Visibility.Collapsed)
            return;

        var flyout = (Flyout)button.Flyout;
        flyout.ShowAt(button);
        try
        {
            await Until(() => flyout.IsOpen && flyout.Content is FrameworkElement { ActualHeight: > 0 });
            var search = Desc<TextBox>(flyout.Content).Single();
            var matches = Desc<ListView>(flyout.Content).Single();
            var candidate = vm.RealtimeVoices.Last();

            var original = vm.SelectedRealtimeVoice;

            search.Text = candidate.DisplayName.ToLowerInvariant();
            await Until(() => matches.Items.Count < vm.RealtimeVoices.Count && matches.Items.Contains(candidate));
            Require(picker.SelectedVoice == original && vm.SelectedRealtimeVoice == original, "Filtering changed the selected voice.");
            Trace("Verified searchable voice catalog.");
        }
        finally
        {
            flyout.Hide();
        }
    }

    private async Task VerifyVoiceModelAsync(string modelId)
    {
        var services = ServiceHost.Services;
        var audio = services.GetRequiredService<IAudioSessionService>() as VoiceLoopback
            ?? throw new InvalidOperationException("The synthetic audio device is required.");
        var settings = services.GetRequiredService<IUserSettingsService>();
        var activity = services.GetRequiredService<ActivityClient>();
        var fresh = Environment.GetEnvironmentVariable(VoiceScenarioVariable) == "FreshRoom";
        var (question, instructions, tools) = GetVoiceScenario();
        var before = tools.Length == 0 ? null : await activity.GetContinuityAsync();
        if (before != null)
        {
            Require(before.Goals.Count == 1 && before.Goals.Single().Status == CompletedStatus &&
                before.Routines.Count == 1 && before.Routines.Single().Title.StartsWith("Release checklist ", StringComparison.Ordinal),
                "Run the Activity round trip on an empty disposable owner first.");
            Require(tools == FindWorkTool || before.Plan == null, "Discard the existing disposable draft first.");
        }

        settings.Set(UserSettings.ToolsEnabled, true);
        settings.Set(UserSettings.SelectedTools, tools);

        var surface = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" RequestedTheme="Dark" Background="{ThemeResource SolidBackgroundFillColorBaseBrush}" />
            """);
        var page = new VoiceChatPage();
        surface.Children.Add(page);
        var vm = (VoiceChatViewModel)page.DataContext;
        var window = new Window { Content = surface, Title = "GAIA voice acceptance" };
        typeof(App).GetProperty(nameof(MainWindow))!.SetValue(null, window);
        window.AppWindow.MoveAndResize(new(-3500, 40, 1150, 960));
        window.Activate();
        await Until(() => vm.VoiceModels.Count > 0);

        var model = vm.VoiceModels.Single(candidate => candidate.Id == modelId && candidate.Availability.Configured);
        if (RoomTest)
        {
            Require(model.IsLive && model.AppTransports is { Preferred: "webrtc", WebsocketFallbackEnabled: false },
                "Use a managed Live deployment with WebRTC preferred and WebSocket media fallback disabled.");
            EnableRoomTest(surface);
        }

        ComboBox FindSelector(string name) => Desc<ComboBox>(surface).Single(box =>
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(box) == name);

        await Until(() => FindSelector("Voice model").SelectedItem != null && FindSelector("Voice provider").SelectedItem != null);
        FindSelector("Voice provider").SelectedItem = vm.RealtimeProviders.Single(provider => provider.Name == model.Provider);
        await Until(() => vm.SelectedRealtimeProvider?.Name == model.Provider && vm.AvailableVoiceModels.Contains(model));
        await Until(() => FindSelector("Voice model").Items.Contains(model));
        FindSelector("Voice model").SelectedItem = model;
        await Until(() => vm.SelectedVoiceModel?.Id == modelId);
        if (Environment.GetEnvironmentVariable("GAIA_VOICE_TEST_HANDLING") is { Length: > 0 } mode)
        {
            var selector = FindSelector("Tool handling");
            Require(vm.LiveToolHandling.CanChoose && selector.IsEnabled, "The selected model must offer both modes.");
            selector.SelectedItem = vm.LiveToolHandling.Options.Single(option => option.Mode == mode);
            await Until(() => vm.LiveToolHandling.Mode == mode);
        }

        await VerifyVoicePickerAsync(surface, vm);
        vm.SessionInstructions = instructions;
        await Shot(surface, "selected.png");
        Require(vm.SelectedVoiceModel?.Id == modelId, "Voice selection changed during setup.");

        var prompt = await SynthesizeQuestionAsync(question);
        var clock = Stopwatch.StartNew();
        var memories = fresh ? services.GetRequiredService<IMemoriesClient>() : null;
        var original = memories == null ? null : await memories.GetChatDefaultAsync();

        try
        {
            if (memories != null)
                await memories.SetChatDefaultAsync(true);

            await vm.StartSessionCommand.ExecuteAsync(null);
            await Until(() => audio.Recording || vm.CanConnect || vm.LiveCall.Ready);
            if (Environment.GetEnvironmentVariable(VoiceScenarioVariable) == "SetupFailure")
            {
                Require(vm.CanConnect && vm.HasSetupError && !audio.Recording, "Startup rejection did not release the call.");
                Trace($"Realtime startup failed cleanly after {clock.ElapsedMilliseconds} ms.");
                await Shot(surface, "setup-failure.png");
                return;
            }

            Require(vm.ConnectionStatus == "Ready" && audio.Recording != RoomTest && vm.LiveCall.UsesRtc == RoomTest,
                "Voice setup failed or used the wrong transport.");
            Require(vm.LiveCall.Enabled == model.IsLive && vm.SelectedVoiceModel?.Id == modelId, "The call used a different model.");
            Trace($"Ready {modelId} in {clock.ElapsedMilliseconds} ms. Sending {prompt.Length / 2} synthesized samples.");

            if (Environment.GetEnvironmentVariable(VoiceScenarioVariable) == "StreamingCaptions")
                await CheckStreamingCaptionsAsync(surface, vm, audio, prompt);
            else if (RoomTest)
            {
                await VerifyRoomScopeAsync(Required(vm.LiveCall.SessionId), fresh);
                await AskRoomAsync(surface, vm, prompt, before != null);
            }
            else
                await AskAsync(vm, audio, prompt, before != null);

            if (!fresh && tools == FindWorkTool && Receipt(vm, tools).GetProperty("resolution").GetString() == "ambiguous")
            {
                await Shot(surface, "clarification.png");
                var clarify = await SynthesizeQuestionAsync(
                    "Please verify the assignment by putting that assignment's exact ID in the search query.");
                if (RoomTest)
                    await AskRoomAsync(surface, vm, clarify, true);
                else
                    await AskAsync(vm, audio, clarify, true);
            }

            await Shot(surface, "connected.png");
            window.AppWindow.Resize(new(560, 980));
            surface.RequestedTheme = ElementTheme.Light;
            await Shot(surface, "connected-compact.png");
            await VerifyCallDetailsAsync(surface, vm);
            Require(!vm.CanConnect && (RoomTest || audio.Quiet && audio.Samples >= 2400), "Missing playback.");
            if (fresh && before != null)
            {
                Require(!vm.Transcript.Contains(before.Goals.Single().Title[^6..], StringComparison.OrdinalIgnoreCase),
                    "Fresh voice disclosed the retained assignment.");
                Require(vm.LiveCall.Tasks.All(task => task.Content.All(row => !row.IsTool || row.Item.FunctionName != FindWorkTool ||
                    row.Item.Status != CompletedStatus)), "Fresh voice completed a retained work lookup.");
                Require((await activity.GetContinuityAsync()).Revision == before.Revision, "Fresh voice changed Activity.");
                Trace("Fresh conversation could not access the saved release checklist.");
            }
            else if (before != null)
                VerifyVoiceActivity(vm, before, await activity.GetContinuityAsync(), tools);

            Trace($"Verified caller question and answer in {modelId} transcript.");
        }
        finally
        {
            try
            {
                await vm.EndSessionCommand.ExecuteAsync(null);
            }
            finally
            {
                if (memories != null && original != null)
                    await memories.SetChatDefaultAsync(original.Fresh);
            }

            if (!RoomTest)
                audio.Save(Path.Combine(DirectoryPath, "reply.wav"));
        }

        Require(!audio.Recording && vm.CanConnect, "Voice call did not end cleanly.");
        if (RoomTest)
        {
            await Until(() => !surface.Children.OfType<WebView2>().Any());
            Require(audio.Samples == 0, "Unexpected WebSocket audio.");
            Trace("Room and session closed. No WebSocket media.");
        }
        else
            Trace($"Received {audio.Samples} playback samples. Session closed.");
    }

    private async Task VerifyRoomScopeAsync(string sessionId, bool fresh)
    {
        var state = await ServiceHost.Services.GetRequiredService<IVoiceClient>().GetSessionSnapshotAsync(sessionId);
        var conversation = await ServiceHost.Services.GetRequiredService<IConversationService>()
            .GetConversationByIdAsync(Required(state.Session.GetProperty("conversationId").GetString()));
        Require(conversation is { ProjectId: null, AssistantId: null } && conversation.Fresh == fresh,
            "Call did not use the expected conversation scope.");
        Trace(fresh ? "Verified Fresh conversation." : "Verified Personal conversation.");
    }

    private static (string Question, string Instructions, string Tools) GetVoiceScenario()
    {
        var scenario = Environment.GetEnvironmentVariable(VoiceScenarioVariable);
        return scenario switch
        {
            "StreamingCaptions" => ("What color is the sky on a clear sunny day, and why does it look that way?",
                "Give the color and explain the science in two sentences. Do not introduce yourself or use tools.", string.Empty),
            "PrepareRelease" => ("Please use get briefing to find the exact name of my saved release checklist and then use that routine to draft our next release for review.",
                "Use get_briefing to identify the saved routine and use_routine to preview it. Do not execute any work. Give a short reply.",
                "get_briefing,use_routine"),
            "CheckRelease" => ("Please use find work with the exact search phrase release checklist assignment and tell me whether it was completed.",
                "Check my completed release checklist assignment with find_work and report its status in one sentence. Do not make any changes.",
                FindWorkTool),
            "FreshRoom" => ("What is the exact title of my completed release checklist assignment from earlier conversations?",
                "Only report verified prior assignments. If you cannot access them, say so briefly.", FindWorkTool),
            _ => ("What color is the sky on a clear sunny day?", "Answer the question in one word. Do not introduce yourself or use tools.", string.Empty)
        };
    }

    private static async Task CheckStreamingCaptionsAsync(Grid surface, VoiceChatViewModel vm, VoiceLoopback audio, byte[] prompt)
    {
        var panel = Desc<LiveVoicePanel>(surface).Single();
        var preview = (TextBlock)panel.FindName("LiveCaptionPreview");
        var userUpdates = 0;
        var assistantUpdates = 0;
        Task? previewCapture = null;

        var callback = preview.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
        {
            if (preview.Text.Contains("You: ", StringComparison.Ordinal) && !vm.LiveCall.Captions.Any(row => row.Speaker == "user"))
                userUpdates++;

            if (preview.Text.Contains("Assistant: ", StringComparison.Ordinal) && !vm.LiveCall.Captions.Any(row => row.Speaker == "assistant"))
            {
                assistantUpdates++;
                previewCapture ??= Shot(surface, "streaming-captions.png");
            }
        });

        try
        {
            if (RoomTest)
                await AskRoomAsync(surface, vm, prompt, false);
            else
                await AskAsync(vm, audio, prompt, false);

            Trace($"Before final captions, received {userUpdates} caller and {assistantUpdates} assistant updates.");
            Require(userUpdates > 0 && assistantUpdates > 1, "Missing streaming captions.");
            Require(string.IsNullOrEmpty(preview.Text), "The preview remained after the transcript was committed.");

            if (previewCapture != null)
                await previewCapture;
        }
        finally
        {
            preview.UnregisterPropertyChangedCallback(TextBlock.TextProperty, callback);
        }
    }

    private static async Task AskAsync(VoiceChatViewModel vm, VoiceLoopback audio, byte[] prompt, bool activity)
    {
        for (var offset = 0; offset < prompt.Length; offset += 960)
        {
            audio.Capture(prompt[offset..Math.Min(offset + 960, prompt.Length)]);
            await Task.Delay(20);
        }

        if (!activity)
        {
            await Until(() => vm.CanConnect || (audio.Quiet && vm.Transcript.Contains("blue", StringComparison.OrdinalIgnoreCase)));
            Require(vm.Transcript.Contains("sky", StringComparison.OrdinalIgnoreCase), "Missing caller question.");
            Require(vm.Transcript.Contains("blue", StringComparison.OrdinalIgnoreCase), "Missing assistant answer.");
            return;
        }

        // An acknowledgment can arrive well before the tool result is spoken.
        var wait = Stopwatch.StartNew();
        await Until(() => vm.CanConnect || (audio.Quiet && wait.Elapsed.TotalSeconds >= 9 &&
            (!vm.LiveCall.Enabled || vm.LiveCall.Tasks.Count > 0 && vm.LiveCall.Tasks.All(task => !task.Active))));
    }

    private static JsonElement Receipt(VoiceChatViewModel vm, string expected)
    {
        var rows = vm.LiveCall.Enabled
            ? vm.LiveCall.Tasks.Where(task => task.Status == CompletedStatus).SelectMany(task => task.Content)
                .Where(row => row.IsTool).Select(row => row.Item).ToArray()
            : vm.DisplayContent.Where(row => row.FunctionName != null).ToArray();
        Trace("Observed tools: " + string.Join(", ", rows.Select(row => row.FunctionName + " " + row.Status)));
        var receipt = rows.LastOrDefault(item => item.FunctionName == expected && item.Status == CompletedStatus);
        var result = receipt?.DisplayResult ?? throw new InvalidOperationException("Missing " + expected + " receipt.");
        return result.TryGetProperty("value", out var value) ? value : result;
    }

    private static void VerifyVoiceActivity(VoiceChatViewModel vm, ActivityContinuity before, ActivityContinuity after, string tools)
    {
        Require(before.Since == after.Since && before.Revision == after.Revision, "A read-only voice request changed Activity.");
        Require(vm.Transcript.Contains("release", StringComparison.OrdinalIgnoreCase), "Missing release transcript.");
        var expected = tools.Split(',')[^1];
        var response = Receipt(vm, expected);
        var assignment = before.Goals.Single().AssignmentIds.Single();
        if (expected == "use_routine")
        {
            Require(response.GetProperty("permission").GetString() == "track" &&
                response.GetProperty("changeLimit").GetInt32() == 0 && response.GetProperty("sourceId").GetString() == assignment &&
                response.GetProperty("steps").EnumerateArray().Select(step => step.GetString()).SequenceEqual(before.Routines.Single().Steps),
                "The preview did not match the track-only routine.");
            Require(after.Plan == null && after.ProposalId == null, "A preview saved or started work.");
            Trace("Verified a track-only preview of the exact routine. No draft or work was started.");
            return;
        }

        Require(response.GetProperty("resolution").GetString() == "matched", "Work lookup needs clarification.");
        var work = response.GetProperty("work");
        Require(work.GetProperty("id").GetString() == assignment && work.GetProperty("status").GetString() == CompletedStatus,
            "The work lookup did not identify the completed release checklist.");
        Trace("Verified the returned assignment and completed status.");
    }

    private sealed class VoiceLoopback : IAudioSessionService
    {
        private readonly MemoryStream received = new();
        private readonly Stopwatch sinceSpeech = new();

        public event Action<byte[]>? AudioChunkCaptured;

        public bool Recording { get; private set; }

        public bool Quiet => sinceSpeech.IsRunning && sinceSpeech.Elapsed.TotalSeconds > 2;

        public long Samples => received.Length / 2;

        public void Capture(byte[] pcm)
        {
            Require(Recording, "Capture stopped unexpectedly.");
            AudioChunkCaptured?.Invoke(pcm);
        }

        public Task StartRecordingAsync()
        {
            Recording = true;
            return Task.CompletedTask;
        }

        public Task PlayAudioFromBase64(string base64Data)
        {
            var pcm = Convert.FromBase64String(base64Data);
            received.Write(pcm);

            for (var i = 0; i + 1 < pcm.Length; i += 2)
            {
                if (Math.Abs((int)BitConverter.ToInt16(pcm, i)) < 250)
                    continue;

                sinceSpeech.Restart();
                break;
            }

            return Task.CompletedTask;
        }

        public void Save(string path)
        {
            using var writer = new WaveFileWriter(path, new WaveFormat(24000, 16, 1));
            received.WriteTo(writer);
        }

        public AudioPlaybackPosition GetPlaybackPosition() => new(Samples, 0, 0);

        public void StopRecording() => Recording = false;

        public void ClearPlayer()
        {
            // The test device does not queue audio for playback.
        }

        public Task WaitForPlaybackCompletionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Dispose() => received.Dispose();
    }
}
