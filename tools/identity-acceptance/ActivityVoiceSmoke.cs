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
        var voice = ServiceHost.Services.GetRequiredService<IVoiceClient>();
        var api = ServiceHost.Services.GetRequiredService<ActivityClient>();
        var before = await api.GetContinuityAsync(token: token);
        var model = (await voice.GetModelsAsync(token)).Models.First(item => item.IsLive && item.Availability.Configured);
        string[] names = ["get_briefing", "plan_next_steps", "use_routine"];
        var tools = await ServiceHost.Services.GetRequiredService<IToolService>().ListToolsAsync();
        Require(tools != null && names.All(name => tools.Tools.SelectMany(tool => tool.Functions).Any(fn => fn.Name == name)),
            "The Windows catalog does not expose all three Activity functions.");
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
        surface.Children.Add(live);
        var window = new Window { Content = surface, Title = "GAIA Activity Live acceptance" };
        typeof(App).GetProperty(nameof(MainWindow))!.SetValue(null, window);
        window.AppWindow.MoveAndResize(new(-3500, 40, 790, 550));
        window.Activate();
        var prompt = await SynthesizeActivityQuestionAsync();
        await using var session = await voice.ConnectAsync(model, conversation.Id, cancellationToken: token);
        vm.Begin(session, conversation.Id);
        await session.ConfigureAsync(new()
        {
            Voice = model.DefaultVoice, Tools = selected, ClientTransports = ["websocket"],
            VoiceInstructions = "Use get_briefing to answer questions about my assignments. Keep the answer brief. Do not make any changes."
        }, token);
        var frames = 0;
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
                    frames++;
                else if (type is "voice.session.ready" or "voice.error" or "voice.task.associated" or "voice.task.result")
                    Trace(type + " " + vm.Error);
            }
        }

        var receive = ReceiveAsync();
        try
        {
            await Until(() => vm.Ready || vm.Error.Length > 0 || receive.IsCompleted);
            Require(vm.Ready, "Live did not become ready. " + vm.Error);
            Trace($"Connected {model.Id} with three discovered Activity functions. Sending {prompt.Length / 2} synthesized samples.");
            for (var i = 0; i < prompt.Length; i += 1920)
            {
                await session.SendAudioAsync(prompt[i..Math.Min(i + 1920, prompt.Length)], token);
                await Task.Delay(40, token);
            }

            await Until(() => frames > 0 && vm.Tasks.Any(task => task.Status == "completed") || receive.IsCompleted ||
                vm.Tasks.Any(task => task.Status == "failed") || vm.Error.Length > 0);
            await Task.Delay(8000, token);
            var observed = vm.Tasks.SelectMany(task => task.Content).Where(row => row.IsTool)
                .Select(row => row.Item.FunctionName + " " + row.Item.Status).ToArray();
            Trace($"Received {frames} audio frames. Tools · {string.Join(", ", observed)}");
            Require(frames > 0 && vm.Tasks.Any(task => task.Status == "completed" &&
                task.Content.Any(row => row.Item.FunctionName == "get_briefing")), "Missing completed briefing call. " + vm.Error);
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
            }
        }
    }

    private static async Task<byte[]> SynthesizeActivityQuestionAsync()
    {
        using var synth = new SpeechSynthesizer();
        using var speech = await synth.SynthesizeTextToStreamAsync(
            "Please check my personal activity now. Use your get briefing tool and tell me what changed in my assignments since my last review.");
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
