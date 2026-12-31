using System;
using System.ComponentModel;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Companion;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Voice;
using GaiaDesktop.WinUI.Services.Voice;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.ViewManagement;

namespace GaiaDesktop.WinUI.Views.Companion;

/// <summary>Native call and task controls around the shared, presentation-only WebView2 scene.</summary>
public sealed partial class CompanionStage : UserControl
{
    private readonly CompanionViewModel model;
    private readonly CompanionScene scene;
    private readonly DeferredCompanionAction viewportRefresh;
    private XamlRoot? windowRoot;
    private bool hostVisible;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly UISettings system = new();
    private LiveCallViewModel? voice;
    private ChatPageViewModel? item;
    private INotifyPropertyChanged? context;
    private ChatPageViewModel? chat;
    private VoiceChatViewModel? standalone;
    private IVoiceCompanionWindowService? popOut;
    private bool working;
    private bool inViewport;
    private bool painting;
    private bool running;

    public string Role { get; set; } = "Voice";
    public string? Heading { get; set; }
    public event Action<bool>? PresentationChanged;

    public CompanionStage()
    {
        InitializeComponent();
        model = App.Current.ServiceHost.Services.GetRequiredService<CompanionViewModel>();
        scene = new(Actor);
        viewportRefresh = new(callback => DispatcherQueue.TryEnqueue(() => callback()));
        ActualThemeChanged += (_, _) =>
        {
            if (!running) return;
            scene.ApplySurface(Role);
            Refresh();
        };
        Loaded += Start;
        Unloaded += Stop;
        timer.Tick += (_, _) => Refresh();
        EffectiveViewportChanged += (_, args) =>
        {
            if (Role != "Preview") return;
            var bounds = args.EffectiveViewport;
            inViewport = bounds.Bottom > 0 && bounds.Top < ActualHeight && bounds.Right > 0 && bounds.Left < ActualWidth;
            // EffectiveViewportChanged runs inside layout. Coalesce transient
            // bounds during restore before changing children or visibility.
            if (running) viewportRefresh.Request(Refresh);
        };
        DataContextChanged += (_, _) =>
        {
            if (!running) return;
            Disconnect();
            Connect();
        };
    }

    private void Start(object sender, RoutedEventArgs args)
    {
        if (running) return;
        running = true;
        // Place the margin inside the collapsed root so an empty dock reserves no space.
        if (Role == "Dock") PanelRoot.Margin = new Thickness(8, 4, 12, 8);
        windowRoot = XamlRoot;
        hostVisible = windowRoot?.IsHostVisible == true;
        if (windowRoot != null) windowRoot.Changed += WindowChanged;
        if (Role is "Dock" or "Auxiliary" or "Full")
        {
            popOut = App.Current.ServiceHost.Services.GetRequiredService<IVoiceCompanionWindowService>();
            popOut.VisibilityChanged += PopOutVisibilityChanged;
        }

        scene.ApplySurface(Role);
        model.Changed += Refresh;
        Connect();
        if (Role == "Dock") _ = model.InitializeAsync();
    }

    private void PopOutVisibilityChanged() => viewportRefresh.Request(Refresh);

    private void WindowChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        // The preview timer is stopped while hidden. A restored window need
        // not report new viewport bounds, so visibility itself must wake it.
        if (!running || hostVisible == sender.IsHostVisible) return;
        hostVisible = sender.IsHostVisible;
        viewportRefresh.Request(Refresh);
    }

    private void Connect()
    {
        chat = Role == "Text" ? model.Chat : DataContext as ChatPageViewModel;
        standalone = DataContext as VoiceChatViewModel ?? (DataContext as ShellPageViewModel)?.VoiceSession as VoiceChatViewModel;
        context = DataContext as INotifyPropertyChanged;
        if (context != null) context.PropertyChanged += OwnerChanged;
        voice = chat?.LiveCall ?? standalone?.LiveCall;
        if (voice != null) voice.PropertyChanged += OwnerChanged;
        Refresh();
    }

    private void OwnerChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is "Ready" or "ShowCallControls" or "Status" or "IsTyping" or "CompanionStatus"
            or "IsRealtimeCallActive" or "ShowVoiceChromeEntry" or "HasRunPauseNotice" or "IsSessionActive")
            DispatcherQueue.TryEnqueue(Refresh);
    }

    private void Disconnect()
    {
        viewportRefresh.Cancel();
        timer.Stop();
        if (voice != null) voice.PropertyChanged -= OwnerChanged;
        if (context != null) context.PropertyChanged -= OwnerChanged;
        context = null;
        if (Role == "Text" && working && chat == model.Chat) model.PauseText();
        working = false;
        scene.Close();
        chat = null;
        voice = null;
        standalone = null;
        item = null;
    }

    private void Stop(object sender, RoutedEventArgs args)
    {
        running = false;
        if (windowRoot != null) windowRoot.Changed -= WindowChanged;
        windowRoot = null;
        if (popOut != null) popOut.VisibilityChanged -= PopOutVisibilityChanged;
        popOut = null;
        model.Changed -= Refresh;
        Disconnect();
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    private sealed class Presentation
    {
        public long Now { get; } = Environment.TickCount64;
        public bool Dock { get; init; }
        public bool Text { get; init; }
        public bool Preview { get; init; }
        public bool Motion { get; init; }
        public bool Hidden { get; init; }
        public LiveCallViewModel? Call { get; set; }
        public string Phase { get; set; } = "idle";
        public bool Done { get; set; }
        public bool Show { get; set; }
        public bool Animate { get; set; }
        public bool KeepAlive { get; set; }
        public CompanionDirector? Director { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
    }

    private void Refresh()
    {
        if (!running || painting) return;
        painting = true;
        try
        {
            model.CheckEnded();
            var state = new Presentation
            {
                Dock = Role == "Dock",
                Text = Role == "Text",
                Preview = Role == "Preview",
                Motion = !model.Still && system.AnimationsEnabled,
                Hidden = XamlRoot?.IsHostVisible != true || Role == "Text" && chat?.IsRunStatusViewVisible != true ||
                    Role == "Preview" && !inViewport,
                Call = voice
            };

            if (state.Preview)
                state.Show = state.Animate = model.Enabled;
            else if (state.Text && chat != null)
                UpdateText(state, chat);
            else
                UpdateCallOrTask(state);

            Present(state);
        }
        finally
        {
            painting = false;
        }
    }

    private void UpdateText(Presentation state, ChatPageViewModel current)
    {
        var status = current.CompanionStatus;
        var anchored = current == model.Chat && model.ShowText &&
            DataContext is GaiaDesktop.Shared.ViewModels.ChatMessageViewModel { HasCompanion: true };
        state.Done = anchored && status?.IsCompleted == true;
        var active = anchored && !state.Done && current.HasCompanionWork;
        var hold = current.CompanionHoldTitle;
        if (working && (!active || hold != null) || state.Hidden || !state.Motion) model.PauseText();
        working = active && hold == null;
        state.Show = state.Animate = active || state.Done;
        if (!state.Show) return;

        var tool = current.CompanionToolActivity;
        var waiting = current.IsCompanionWaiting || status?.WaitingForApproval == true || tool == "approval";
        state.Phase = WorkPhase(state.Done, hold, waiting);
        status?.Tick(DateTimeOffset.UtcNow);
        state.Title = state.Done ? "Completed" : WorkTitle(current.CompanionWorkStartedAt, status?.Text, hold, tool, waiting, state.Now);

        if (working && state.Motion && scene.Ready && !state.Hidden && status != null)
        {
            state.Director = model.TextDirector(status);
            state.Director?.Text(status.RunId, waiting, tool, current.CompanionDialogueEligible, model.Preferences, state.Now);
        }
    }

    private static string WorkPhase(bool done, string? hold, bool waiting)
    {
        if (done) return "idle";
        return hold != null || waiting ? "attend" : "busy";
    }

    private static string WorkTitle(long startedAt, string? status, string? hold, string? tool, bool waiting, long now)
    {
        var title = hold ?? tool switch
        {
            _ when waiting => "Waiting for approval",
            "researching" => "Researching",
            "tool" => "Using a tool",
            _ => "Working on your request"
        };
        var seconds = startedAt > 0 ? Math.Max(0, now - startedAt) / 1000 : 0;
        title += status?.Split('·') is [_, var duration] ? $"  ·  {duration.Trim()}" : $"  ·  {seconds / 60}:{seconds % 60:00}";
        return title;
    }

    private void UpdateCallOrTask(Presentation state)
    {
        var shellEntry = (DataContext as ShellPageViewModel)?.ShowVoiceChromeEntry == true;
        if (state.Dock)
        {
            UpdateDock(state, shellEntry);
        }

        if (state.Dock && item?.IsRealtimeCallActive == true)
        {
            // Detached chat calls have their own owner and controls.
            state.Call = item.LiveCall;
        }
        else if (!VoiceCompanionWindowState.OwnsCall(Role, popOut?.IsVisible == true, shellEntry) ||
                 state.Dock && !model.ShowVoice)
        {
            state.Call = null;
        }

        if (state.Call is { ShowCallControls: true, Enabled: true } call && (model.Enabled || state.Dock))
            UpdateCall(state, call);
        else if (state.Dock && item != null)
            UpdateTask(state, item);
    }

    private void UpdateDock(Presentation state, bool shellEntry)
    {
        // A standalone call can become ready after leaving Voice Chat.
        if (shellEntry && !model.HasDetachedCall && model.Enabled && state.Call is { Ready: true, Enabled: true })
            model.ObserveCall(state.Call);
        item = model.BackgroundItem(state.Now, !state.Hidden && !(shellEntry && model.ShowVoice));
        state.KeepAlive = model.HasDetached;
    }

    private void UpdateCall(Presentation state, LiveCallViewModel call)
    {
        model.ObserveCall(call);
        state.Show = state.Dock || call.Ready || model.ShowVoice;
        state.Animate = state.Show && model.ShowVoice;
        if (state.Animate && (!state.Motion || state.Hidden))
            model.VoiceDirector(call)?.Suspend();
        else if (state.Animate)
        {
            state.Director = model.VoiceDirector(call);
            state.Director?.Voice(call, model.Preferences, state.Now, scene.Ready && !state.Hidden);
            state.Phase = state.Director?.Phase ?? "idle";
        }
        if (state.Dock)
        {
            state.Title = item != null ? $"Voice call   ·   {item.RealtimeCallDurationText}" : "Voice call";
            BindCallButtons(call);
        }
        else if (state.Animate)
        {
            state.Title = VoiceTitle(call, state.Phase);
        }
        Show.IsChecked = state.Animate;
        Show.IsEnabled = call.Ready;
    }

    private static string VoiceTitle(LiveCallViewModel call, string phase)
    {
        if (!call.Ready) return call.Status;
        return phase switch
        {
            "speaking" => "Speaking",
            "busy" => "Working",
            _ => call.MicrophoneMuted ? "Microphone muted" : "Listening"
        };
    }

    private void BindCallButtons(LiveCallViewModel call)
    {
        Mic.Command = call.MicrophoneCommand;
        Audio.Command = call.OutputCommand;
        End.Command = item?.EndRealtimeCallCommand ?? standalone?.EndSessionCommand;
        SetButton(Mic, call.MicrophoneLabel);
        SetButton(Audio, call.OutputLabel);
        MicIcon.Glyph = call.MicrophoneMuted ? "\uEC54" : "\uE720";
        AudioIcon.Glyph = call.OutputMuted ? "\uE74F" : "\uE767";
    }

    private void UpdateTask(Presentation state, ChatPageViewModel current)
    {
        state.Done = !current.HasCompanionWork;
        var hold = current.CompanionHoldTitle;
        state.Phase = WorkPhase(state.Done, hold, current.IsCompanionWaiting);
        if (state.Done)
            state.Title = current.CompanionStatus switch
            {
                { IsCompleted: true } => "Task completed",
                { IsFailed: true } => "Task failed",
                { IsCancelled: true } => "Task cancelled",
                _ => "Task finished"
            };
        else
            state.Title = hold ?? (current.IsCompanionWaiting ? "Waiting for approval" : "Working in the background");
        state.Description = current.CurrentConversation?.Title;
        state.Show = state.Animate = model.Enabled;
    }

    private void Present(Presentation state)
    {
        if (PanelRoot.Visibility != Visible(state.Show))
        {
            PanelRoot.Visibility = Visible(state.Show);
            PresentationChanged?.Invoke(state.Show);
        }
        if (state.Show)
        {
            UpdateLayoutAndLabels(state);
            UpdateActions(state);
            UpdateScene(state);
        }
        else
        {
            scene.Close();
            Mic.Command = Audio.Command = End.Command = null;
        }

        if (state.KeepAlive || state.Show && (!state.Preview || state.Motion && !state.Hidden))
        {
            if (!timer.IsEnabled) timer.Start();
        }
        else timer.Stop();
    }

    private void UpdateScene(Presentation state)
    {
        if (state.Animate && !state.Hidden)
        {
            scene.Update(new(state.Phase, model.Preferences.StyleName, !state.Motion, state.Preview, state.Director?.Interrupt ?? 0,
                model.MoodReset, state.Director?.CueId ?? 0, state.Director?.Direction, state.Done, state.Phase == "speaking" ? .38 : 0));
        }
        else scene.Close();
    }

    private void UpdateLayoutAndLabels(Presentation state)
    {
        var header = Heading != null;
        PageHeading.Text = Heading ?? "";
        PageHeading.Visibility = Visible(header);
        int width = state switch
        {
            { Preview: true } => 114,
            { Dock: true } => 60,
            { Text: true } => 58,
            _ => header ? 104 : 86
        };
        Actor.Width = width;
        Actor.Height = width + (state.Text ? 4 : 10);
        Actor.Visibility = Visible(state.Animate);
        Details.Visibility = Visible(!state.Preview);
        Layout.ColumnSpacing = state.Animate && !state.Preview ? 10 : 0;
        if (state.Dock)
            Layout.Margin = new Thickness(12);
        else if (state.Preview || header)
            Layout.Margin = new Thickness(0);
        else if (state.Text)
            Layout.Margin = new Thickness(0, 4, 12, 4);
        else if (state.Animate)
            Layout.Margin = new Thickness(10, 6, 16, 6);
        else
            Layout.Margin = new Thickness(0, 5, 0, 5);
        Title.Text = state.Title ?? "";
        Title.Visibility = Visible(state.Title != null);
        Description.Text = state.Description ?? "";
        Description.Visibility = Visible(state.Description != null);
    }

    private void UpdateActions(Presentation state)
    {
        Actions.Visibility = Visible(!state.Text && !state.Preview);
        ButtonLabel.Visibility = Visible(!state.Dock);
        Show.Visibility = Visible(!state.Dock || state.Call != null && model.Enabled);
        DockBackground.Visibility = Visible(state.Dock);
        Open.Visibility = Visible(state.Dock);
        Mic.Visibility = Audio.Visibility = End.Visibility = Visible(state.Dock && state.Call != null);
        Dismiss.Visibility = Visible(state.Dock && state.Call == null);
        NextUpdate.Visibility = Visible(state.Dock && state.Call == null && model.BackgroundCount > 1);
        if (NextUpdate.Visibility == Visibility.Visible)
            Position.Text = $"{model.BackgroundPosition}/{model.BackgroundCount}";
    }

    private static void SetButton(Button button, string label)
    {
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
    }

    private void Toggle_Click(object sender, RoutedEventArgs args)
    {
        var target = item?.LiveCall ?? voice;
        if (target != null) model.Toggle(target);
    }

    private void NextUpdate_Click(object sender, RoutedEventArgs args)
    {
        if (item != null) model.NextBackground(item);
        Refresh();
    }

    private void Dismiss_Click(object sender, RoutedEventArgs args)
    {
        if (item != null) model.DismissBackground(item);
        Refresh();
    }

    private void Open_Click(object sender, RoutedEventArgs args)
    {
        var navigation = App.Current.ServiceHost.Services.GetRequiredService<INavigationService>();
        if (item?.CurrentConversation != null)
            navigation.NavigateTo(NavigationPageKeys.ChatPage, item.CurrentConversation.ToDto());
        else navigation.NavigateTo(NavigationPageKeys.VoiceChatPage);
    }
}
