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

    private void Refresh()
    {
        if (!running || painting) return;
        painting = true;
        try
        {
            model.CheckEnded();
            var now = Environment.TickCount64;
            var dock = Role == "Dock";
            var text = Role == "Text";
            var preview = Role == "Preview";
            var motion = !model.Still && system.AnimationsEnabled;
            var hidden = XamlRoot?.IsHostVisible != true || text && chat?.IsRunStatusViewVisible != true || preview && !inViewport;
            var phase = "idle";
            var done = false;
            var show = false;
            var animate = false;
            var keepAlive = false;
            var call = voice;
            CompanionDirector? director = null;
            string? title = null;
            string? description = null;

            if (preview)
            {
                show = animate = model.Enabled;
            }
            else if (text && chat != null)
            {
                var status = chat.CompanionStatus;
                var anchored = chat == model.Chat && model.ShowText &&
                    DataContext is GaiaDesktop.Shared.ViewModels.ChatMessageViewModel { HasCompanion: true };
                done = anchored && status?.IsCompleted == true;
                var active = anchored && !done && chat.HasCompanionWork;
                var hold = chat.CompanionHoldTitle;
                if (working && (!active || hold != null) || hidden || !motion) model.PauseText();
                working = active && hold == null;
                show = animate = active || done;
                if (show)
                {
                    var tool = chat.CompanionToolActivity;
                    var waiting = chat.IsCompanionWaiting || status?.WaitingForApproval == true || tool == "approval";
                    if (done)
                        phase = "idle";
                    else if (hold != null || waiting)
                        phase = "attend";
                    else
                        phase = "busy";
                    status?.Tick(DateTimeOffset.UtcNow);
                    if (done)
                        title = "Completed";
                    else
                        title = hold ?? tool switch
                        {
                            _ when waiting => "Waiting for approval",
                            "researching" => "Researching",
                            "tool" => "Using a tool",
                            _ => "Working on your request"
                        };
                    if (!done)
                    {
                        var seconds = chat.CompanionWorkStartedAt > 0 ? Math.Max(0, now - chat.CompanionWorkStartedAt) / 1000 : 0;
                        title += status?.Text.Split('·') is [_, var duration] ? $"  ·  {duration.Trim()}" : $"  ·  {seconds / 60}:{seconds % 60:00}";
                    }
                    if (working && motion && scene.Ready && !hidden && status != null)
                    {
                        director = model.TextDirector(status);
                        director?.Text(status.RunId, waiting, tool, chat.CompanionDialogueEligible, model.Preferences, now);
                    }
                }
            }
            else
            {
                var shellEntry = (DataContext as ShellPageViewModel)?.ShowVoiceChromeEntry == true;
                if (dock)
                {
                    // A standalone call can become ready after leaving Voice Chat.
                    if (shellEntry && !model.HasDetachedCall && model.Enabled && call is { Ready: true, Enabled: true })
                        model.ObserveCall(call);
                    item = model.BackgroundItem(now, !hidden && !(shellEntry && model.ShowVoice));
                    keepAlive = model.HasDetached;
                }

                if (dock && item?.IsRealtimeCallActive == true)
                {
                    // Detached chat calls have their own owner and controls.
                    call = item.LiveCall;
                }
                else
                {
                    if (!VoiceCompanionWindowState.OwnsCall(Role, popOut?.IsVisible == true, shellEntry) ||
                        dock && !model.ShowVoice)
                        call = null;
                }

                if (call is { ShowCallControls: true, Enabled: true } && (model.Enabled || dock))
                {
                    model.ObserveCall(call);
                    show = dock || call.Ready || model.ShowVoice;
                    animate = show && model.ShowVoice;
                    if (animate && (!motion || hidden))
                        model.VoiceDirector(call)?.Suspend();
                    else if (animate)
                    {
                        director = model.VoiceDirector(call);
                        director?.Voice(call, model.Preferences, now, scene.Ready && !hidden);
                        phase = director?.Phase ?? "idle";
                    }
                    if (dock)
                    {
                        title = item != null ? $"Voice call   ·   {item.RealtimeCallDurationText}" : "Voice call";
                        Mic.Command = call.MicrophoneCommand;
                        Audio.Command = call.OutputCommand;
                        End.Command = item?.EndRealtimeCallCommand ?? standalone?.EndSessionCommand;
                        SetButton(Mic, call.MicrophoneLabel);
                        SetButton(Audio, call.OutputLabel);
                        MicIcon.Glyph = call.MicrophoneMuted ? "\uEC54" : "\uE720";
                        AudioIcon.Glyph = call.OutputMuted ? "\uE74F" : "\uE767";
                    }
                    else if (animate)
                    {
                        if (!call.Ready)
                            title = call.Status;
                        else
                            title = phase switch
                            {
                                "speaking" => "Speaking",
                                "busy" => "Working",
                                _ => call.MicrophoneMuted ? "Microphone muted" : "Listening"
                            };
                    }
                    Show.IsChecked = animate;
                    Show.IsEnabled = call.Ready;
                }
                else if (dock && item != null)
                {
                    done = !item.HasCompanionWork;
                    var hold = item.CompanionHoldTitle;
                    if (done)
                        phase = "idle";
                    else if (hold != null || item.IsCompanionWaiting)
                        phase = "attend";
                    else
                        phase = "busy";
                    if (done)
                        title = item.CompanionStatus switch
                        {
                            { IsCompleted: true } => "Task completed",
                            { IsFailed: true } => "Task failed",
                            { IsCancelled: true } => "Task cancelled",
                            _ => "Task finished"
                        };
                    else
                        title = hold ?? (item.IsCompanionWaiting ? "Waiting for approval" : "Working in the background");
                    description = item.CurrentConversation?.Title;
                    show = animate = model.Enabled;
                }
            }

            if (PanelRoot.Visibility != Visible(show))
            {
                PanelRoot.Visibility = Visible(show);
                PresentationChanged?.Invoke(show);
            }
            if (show)
            {
                var header = Heading != null;
                PageHeading.Text = Heading ?? "";
                PageHeading.Visibility = Visible(header);
                int width;
                if (preview)
                    width = 114;
                else if (dock)
                    width = 60;
                else if (text)
                    width = 58;
                else if (header)
                    width = 104;
                else
                    width = 86;
                Actor.Width = width;
                Actor.Height = width + (text ? 4 : 10);
                Actor.Visibility = Visible(animate);
                Details.Visibility = Visible(!preview);
                Layout.ColumnSpacing = animate && !preview ? 10 : 0;
                if (dock)
                    Layout.Margin = new Thickness(12);
                else if (preview || header)
                    Layout.Margin = new Thickness(0);
                else if (text)
                    Layout.Margin = new Thickness(0, 4, 12, 4);
                else if (animate)
                    Layout.Margin = new Thickness(10, 6, 16, 6);
                else
                    Layout.Margin = new Thickness(0, 5, 0, 5);
                Title.Text = title ?? "";
                Title.Visibility = Visible(title != null);
                Description.Text = description ?? "";
                Description.Visibility = Visible(description != null);
                Actions.Visibility = Visible(!text && !preview);
                ButtonLabel.Visibility = Visible(!dock);
                Show.Visibility = Visible(!dock || call != null && model.Enabled);
                DockBackground.Visibility = Visible(dock);
                Open.Visibility = Visible(dock);
                Mic.Visibility = Audio.Visibility = End.Visibility = Visible(dock && call != null);
                Dismiss.Visibility = Visible(dock && call == null);
                NextUpdate.Visibility = Visible(dock && call == null && model.BackgroundCount > 1);
                if (NextUpdate.Visibility == Visibility.Visible)
                    Position.Text = $"{model.BackgroundPosition}/{model.BackgroundCount}";
                if (animate && !hidden)
                {
                    scene.Update(new(phase, model.Preferences.StyleName, !motion, preview, director?.Interrupt ?? 0,
                        model.MoodReset, director?.CueId ?? 0, director?.Direction, done, phase == "speaking" ? .38 : 0));
                }
                else scene.Close();
            }
            else
            {
                scene.Close();
                Mic.Command = Audio.Command = End.Command = null;
            }

            if (keepAlive || show && (!preview || motion && !hidden))
            {
                if (!timer.IsEnabled) timer.Start();
            }
            else timer.Stop();
        }
        finally
        {
            painting = false;
        }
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
