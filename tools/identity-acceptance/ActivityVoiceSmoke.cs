#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Services.Voice;
using Gaia.Sdk.Voice;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Tools;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Voice;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Views.Pages;
using GaiaDesktop.WinUI.Views.Controls.Voice;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NAudio.Wave;
using Windows.Media.SpeechSynthesis;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private async Task VerifyActivityVoiceAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = deadline.Token;
        var voice = ServiceHost.Services.GetRequiredService<IRealtimeVoiceSessionService>();
        var api = ServiceHost.Services.GetRequiredService<ActivityClient>();
        var before = await api.GetContinuityAsync(token: token);
        var modelId = Environment.GetEnvironmentVariable("GAIA_ACTIVITY_VOICE_MODEL");
        var lookup = Environment.GetEnvironmentVariable("GAIA_ACTIVITY_VOICE_LOOKUP") == "true";
        var expected = lookup ? "find_work" : "get_briefing";
        string[] names = ["get_briefing", "plan_next_steps", "use_routine", "find_work", "propose_routine"];
        var tools = await ServiceHost.Services.GetRequiredService<IToolService>().ListToolsAsync();
        Require(tools != null && names.All(name => tools.Tools.SelectMany(tool => tool.Functions).Any(fn => fn.Name == name)),
            "The Windows catalog does not expose all expected Activity functions.");
        var selected = names.Select(name => new ToolReference { Name = name }).ToArray();
        var conversation = await ServiceHost.Services.GetRequiredService<IConversationService>().CreateConversationAsync(new()
        {
            Title = "Activity voice acceptance", Tools = selected, Fresh = false
        }) ?? throw new InvalidOperationException("Could not create the test conversation.");
        Require(conversation is { Fresh: false, ProjectId: null, AssistantId: null }, "Expected a personal test conversation.");

        using var audio = new SyntheticCapture();
        using var vm = new LiveCallViewModel(ServiceHost.Services.GetRequiredService<IDispatcherService>(), audio,
            ServiceHost.Services.GetRequiredService<IVoiceSessionDataService>());
        var live = new LiveVoicePanel { ViewModel = vm, ShowInput = false, Margin = new Thickness(24) };
        var surface = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" RequestedTheme="Dark" Background="{ThemeResource SolidBackgroundFillColorBaseBrush}" />
            """);
        var page = new VoiceChatPage();
        surface.Children.Add(page);
        var picker = (VoiceChatViewModel)page.DataContext;
        var window = new Window { Content = surface, Title = "GAIA Activity Live acceptance" };
        typeof(App).GetProperty(nameof(MainWindow))!.SetValue(null, window);
        window.AppWindow.MoveAndResize(new(-3500, 40, 1200, 910));
        window.Activate();
        await Until(() => picker.VoiceModels.Count > 0);
        var model = picker.VoiceModels.First(item => item.IsLive && item.Availability.Configured &&
            (string.IsNullOrEmpty(modelId) || item.Id == modelId));
        picker.SelectedVoiceModel = model;
        await Until(() => picker.SelectedRealtimeProvider?.Name == model.Provider &&
            picker.SelectedVoiceModel?.Id == model.Id && picker.SelectedRealtimeVoice is { } voice && picker.RealtimeVoices.Contains(voice));
        await Shot(page, "voice-picker.png");
        window.AppWindow.Resize(new(580, 920));
        surface.RequestedTheme = ElementTheme.Light;
        await Shot(page, "voice-picker-compact.png");
        surface.Children.Remove(page);
        surface.Children.Add(live);
        surface.RequestedTheme = ElementTheme.Dark;
        window.AppWindow.Resize(new(790, 690));

        var prompt = await SynthesizeActivityQuestionAsync(lookup);
        await using var connected = await voice.ConnectVoiceAsync(model, conversation.Id, cancellationToken: token);
        var session = connected as ILiveVoiceSession ?? throw new InvalidOperationException("Expected managed Live.");
        vm.Begin(session, conversation.Id);
        await session.ConfigureAsync(new()
        {
            Voice = model.DefaultVoice, Tools = selected, ClientTransports = ["websocket"],
            VoiceInstructions = $"Use {expected} to answer questions about my assignments. Keep the answer brief. Do not make any changes."
        }, token);
        var frames = 0;
        var quiet = System.Diagnostics.Stopwatch.StartNew();
        async Task ReceiveAsync()
        {
            while (session.IsOpen && !token.IsCancellationRequested)
            {
                var message = await session.ReceiveAsync(token);
                if (message.LiveEvent is not { } value)
                    return;

                await vm.ApplyAsync(value);
                var type = value.GetProperty("type").GetString();
                if (type == "voice.audio.delta")
                {
                    frames++;
                    quiet.Restart();
                }
                else if (type is "voice.session.ready" or "voice.error" or "voice.task.associated" or "voice.task.result")
                    Trace(type + " " + vm.Error);
            }
        }

        var receive = ReceiveAsync();
        try
        {
            await Until(() => vm.Ready || vm.Error.Length > 0 || receive.IsCompleted);
            Require(vm.Ready, "Live did not become ready. " + vm.Error);
            Trace($"Connected {model.Id} with {names.Length} discovered Activity functions. Sending {prompt.Length / 2} synthesized samples.");
            for (var i = 0; i < prompt.Length; i += 1920)
            {
                await session.SendAudioAsync(prompt[i..Math.Min(i + 1920, prompt.Length)], token);
                await Task.Delay(40, token);
            }

            await Until(() => frames > 0 && vm.Tasks.Any(task => task.Status == "completed") || receive.IsCompleted ||
                vm.Tasks.Any(task => task.Status == "failed") || vm.Error.Length > 0);
            // The Run can finish before GAIA starts speaking its result. Allow the
            // actual answer to finish instead of capturing the first acknowledgment.
            var afterRun = System.Diagnostics.Stopwatch.StartNew();
            await Until(() => receive.IsCompleted || vm.Error.Length > 0 ||
                (afterRun.Elapsed.TotalSeconds >= 8 && quiet.Elapsed.TotalSeconds >= 2.5));
            var observed = vm.Tasks.SelectMany(task => task.Content).Where(row => row.IsTool)
                .Select(row => row.Item.FunctionName + " " + row.Item.Status).ToArray();
            Trace($"Received {frames} audio frames. Tools · {string.Join(", ", observed)}");
            Require(frames > 0 && vm.Tasks.Any(task => task.Status == "completed" &&
                task.Content.Any(row => row.Item.FunctionName == expected)), $"Missing completed {expected} call. " + vm.Error);
            await Shot(surface, "voice-briefing.png");
            var after = await api.GetContinuityAsync(token: token);
            Require(after.Revision == before.Revision && after.Since == before.Since, "Voice moved the review checkpoint.");
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                await Shot(surface, "voice-final.png");
                await session.CloseAsync("End Activity acceptance", token);
            }

            await deadline.CancelAsync();
            try
            {
                await receive;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // The test owns the receive loop and cancels it on teardown.
            }
        }
    }

    private static Task<byte[]> SynthesizeActivityQuestionAsync(bool lookup) =>
        SynthesizeQuestionAsync(lookup
            ? "Please use your find work tool to look up my completed release checklist assignment and tell me the status."
            : "Please check my personal activity now. Use your get briefing tool and tell me what changed in my assignments since my last review.");

    private static async Task<byte[]> SynthesizeQuestionAsync(string question)
    {
        using var synth = new SpeechSynthesizer();
        using var speech = await synth.SynthesizeTextToStreamAsync(question);
        using var reader = new WaveFileReader(speech.AsStreamForRead());
        using var resampler = new MediaFoundationResampler(reader, new WaveFormat(24000, 16, 1));
        using var pcm = new MemoryStream();
        var bytes = new byte[4800];
        int read;
        while ((read = resampler.Read(bytes, 0, bytes.Length)) > 0)
            await pcm.WriteAsync(bytes.AsMemory(0, read));

        await pcm.WriteAsync(new byte[96000]);
        return pcm.ToArray();
    }
}
