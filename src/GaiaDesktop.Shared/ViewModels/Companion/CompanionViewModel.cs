using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Services.Auth;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Voice;

namespace GaiaDesktop.Shared.ViewModels.Companion;

public sealed record CompanionPreferences(bool Enabled = true, bool Auto = false, int Text = 0, int Background = 0,
    bool Personalize = false, bool Still = false, int Style = 0)
{
    [JsonIgnore]
    public string StyleName => Style switch { 1 => "calm", 2 => "lively", _ => "balanced" };

    [JsonIgnore]
    public bool Valid => Text is >= 0 and <= 2 && Background is >= 0 and <= 2 && Style is >= 0 and <= 2;
}

/// <summary>Account-scoped options and the owners of the current chat, voice and detached activity.</summary>
public sealed class CompanionViewModel : ObservableObject
{
    private readonly IUserSettingsService settings;
    private readonly IAuthService auth;
    private readonly IGaiaEndpointProvider endpoint;
    private readonly ICompanionDirectionService decisions;
    private readonly List<ChatPageViewModel> detached = [];
    private readonly List<ChatPageViewModel> queue = [];
    private readonly Dictionary<ChatPageViewModel, BackgroundState> dismissed = [];
    private ChatPageViewModel? selected;
    private ChatPageViewModel? reading;
    private long readingSince;
    private ChatPageViewModel? detachedCall;
    private string? key;
    private int generation;
    private bool loading;
    private LiveCallViewModel? call;
    private string? voiceId;
    private bool visible;
    private CompanionDirector? voiceDirector;
    private CompanionDirector? textDirector;
    private CompanionPreferences prefs = new();

    public CompanionViewModel(IUserSettingsService settings, IAuthService auth, IGaiaEndpointProvider endpoint,
        ICompanionDirectionService decisions, IEventAggregator events, IDispatcherService dispatcher)
    {
        this.settings = settings;
        this.auth = auth;
        this.endpoint = endpoint;
        this.decisions = decisions;
        events.LogoutRequested += (_, _) => _ = dispatcher.RunOnUIThreadAsync(Logout);
    }

    public CompanionPreferences Preferences => prefs;
    public bool Ready => key != null;
    public bool Enabled { get => Ready && prefs.Enabled; set => Save(prefs with { Enabled = value }); }
    public bool Auto { get => prefs.Auto; set => Save(prefs with { Auto = value }); }
    public bool Personalize { get => prefs.Personalize; set => Save(prefs with { Personalize = value }); }
    public bool Still { get => prefs.Still; set => Save(prefs with { Still = value }); }
    public int Style { get => prefs.Style; set => Save(prefs with { Style = value }); }
    public int Text { get => prefs.Text; set => Save(prefs with { Text = value }); }
    public int Background { get => prefs.Background; set => Save(prefs with { Background = value }); }
    public bool HasDetached => detached.Count != 0;
    public bool HasDetachedCall => detachedCall?.IsRealtimeCallActive == true;
    public int MoodReset { get; private set; }
    public ChatPageViewModel? Chat { get; private set; }
    public bool ShowVoice => Enabled && visible;
    public bool ShowText => Enabled && Text > 0 && !ShowVoice;
    public event Action? Changed;

    public async Task InitializeAsync()
    {
        if (loading || Ready) return;

        loading = true;
        var session = generation;
        try
        {
            var origin = endpoint.ApiBaseUrl;
            var user = await auth.GetCurrentUserAsync();
            if (session != generation || string.IsNullOrWhiteSpace(user?.Id) || endpoint.ApiBaseUrl != origin) return;

            var bytes = Encoding.UTF8.GetBytes($"{origin}\n{user.Id}");
            var name = $"Companion.v1.{Convert.ToHexString(SHA256.HashData(bytes))}";
            var saved = settings.Get(name, string.Empty);
            if (saved.Length > 0)
            {
                try
                {
                    var options = JsonSerializer.Deserialize<CompanionPreferences>(saved);
                    if (options is { Valid: true }) prefs = options;
                }
                catch (JsonException)
                {
                    // Leave all optional surfaces off for invalid local data.
                }
            }

            key = name;
            Notify();
        }
        catch (Exception)
        {
            // Identity unavailable. Never reuse another account's preferences.
        }
        finally
        {
            if (session == generation) loading = false;
        }
    }

    public void Reset() => Save(new());

    private void Save(CompanionPreferences value)
    {
        if (key == null || !value.Valid || prefs == value) return;
        settings.Set(key, JsonSerializer.Serialize(value));
        prefs = value;
        if (!Enabled) visible = false;
        ResetDirectors();
        Notify();
    }

    private void Notify()
    {
        Chat?.SetCompanionMode(Enabled && (Text != 0 || Background != 0), ShowText && Text == 2 && !Still, ShowText);
        OnPropertyChanged(string.Empty);
        Changed?.Invoke();
    }

    private void ResetDirectors()
    {
        voiceDirector?.Dispose();
        voiceDirector = null;
        textDirector?.Dispose();
        textDirector = null;
        MoodReset++;
    }

    public void Logout()
    {
        generation++;
        loading = false;
        key = null;
        prefs = new();
        call = null;
        voiceId = null;
        visible = false;
        Chat?.SetCompanionMode(false, false);
        Chat = null;
        ResetDirectors();
        foreach (var chat in detached.ToArray()) Release(chat);
        Notify();
    }

    public void ObserveCall(LiveCallViewModel current)
    {
        if (!current.Ready || current.History || string.IsNullOrWhiteSpace(current.SessionId)) return;
        if (ReferenceEquals(current, call) && current.SessionId == voiceId) return;

        ResetDirectors();
        call = current;
        voiceId = current.SessionId;
        visible = Enabled && Auto;
        Notify();
    }

    public void CheckEnded()
    {
        if (call != null && (!call.ShowCallControls || call.SessionId != voiceId))
        {
            ResetDirectors();
            call = null;
            voiceId = null;
            visible = false;
            Notify();
        }
    }

    public void Toggle(LiveCallViewModel current)
    {
        if (!Enabled || !current.Ready) return;
        ObserveCall(current);
        if (call != current) return;

        visible = !visible;
        ResetDirectors();
        Notify();
    }

    public CompanionDirector? VoiceDirector(LiveCallViewModel current)
    {
        if (!ShowVoice || call != current || Still) return null;
        return voiceDirector ??= new CompanionDirector(decisions);
    }

    public CompanionDirector? TextDirector(RunStatusViewModel status)
    {
        if (!ShowText || Still || Text != 2 || !status.IsActive || Chat == null ||
            Chat.CurrentConversation?.Id != status.ConversationId)
            return null;
        if (status.PauseTitle != null || Chat.CompanionHoldTitle != null)
        {
            PauseText();
            return null;
        }

        return textDirector ??= new CompanionDirector(decisions);
    }

    public void PauseText() => textDirector?.Suspend();

    public ChatPageViewModel? Restore(string? conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId)) return null;
        var chat = detached.Find(item => item.IsActiveViewModel && item.CurrentConversation?.Id == conversationId);
        if (chat == null) return null;

        Forget(chat);
        chat.SetCompanionDetached(false);
        return chat;
    }

    public void Attach(ChatPageViewModel chat)
    {
        Chat = chat;
        chat.SetCompanionMode(Enabled && (Text != 0 || Background != 0), ShowText && Text == 2 && !Still, ShowText);
        Changed?.Invoke();
    }

    public bool Detach(ChatPageViewModel chat)
    {
        if (chat == Chat)
        {
            Chat = null;
            chat.SetCompanionMode(Enabled && Background != 0, false);
            textDirector?.Dispose();
            textDirector = null;
        }

        var keep = Enabled && chat.IsActiveViewModel && !string.IsNullOrWhiteSpace(chat.CurrentConversation?.Id)
            && (chat.IsRealtimeCallActive && chat.LiveCall == call && ShowVoice || Background != 0 && chat.HasCompanionWork);
        if (keep)
        {
            if (chat.IsRealtimeCallActive) detachedCall = chat;
            chat.SetCompanionDetached(true);
            detached.Add(chat);
        }

        Changed?.Invoke();
        return keep;
    }

    private readonly record struct BackgroundState(string? Run, string? Approval, string? Hold, bool Active)
    {
        public static BackgroundState Of(ChatPageViewModel item) =>
            new(item.CompanionStatus?.RunId, item.CompanionApproval?.Approval.ApprovalRequestId,
                item.CompanionHoldTitle, item.HasCompanionWork);
    }

    public int BackgroundCount => queue.Count;
    public int BackgroundPosition { get; private set; }

    public void NextBackground(ChatPageViewModel current)
    {
        var index = queue.IndexOf(current);
        if (index >= 0) selected = queue[(index + 1) % queue.Count];
    }

    public void DismissBackground(ChatPageViewModel current)
    {
        if (!queue.Contains(current) || current.IsRealtimeCallActive) return;
        if (current.HasCompanionWork) dismissed[current] = BackgroundState.Of(current);
        else Release(current);
    }

    private bool IsQueued(ChatPageViewModel item)
    {
        if (dismissed.TryGetValue(item, out var state))
        {
            if (state == BackgroundState.Of(item)) return false;
            dismissed.Remove(item);
        }

        return Background == 2 || item.IsCompanionWaiting || item.CompanionHoldTitle != null || !item.HasCompanionWork;
    }

    private ChatPageViewModel? CurrentBackground()
    {
        if (selected != null && !queue.Contains(selected)) selected = null;
        return selected ?? queue.Find(task => task.IsCompanionWaiting)
            ?? queue.Find(task => task.CompanionHoldTitle != null)
            ?? queue.Find(task => !task.HasCompanionWork) ?? queue.FirstOrDefault();
    }

    public ChatPageViewModel? BackgroundItem(long now, bool canPresent = true)
    {
        queue.Clear();
        BackgroundPosition = 0;
        var showTasks = canPresent && Enabled && Background != 0;
        UpdateBackgroundQueue(showTasks);

        // Only count uninterrupted, visible time for the outcome being read.
        // A minimized window or a call can occupy the dock for hours.
        if (detachedCall != null || !showTasks)
        {
            reading = null;
            return detachedCall;
        }

        var current = CurrentBackground();
        if (reading != null && reading == current && !reading.HasCompanionWork && now - readingSince >= 4500)
        {
            Release(reading);
            current = CurrentBackground();
        }

        if (reading != current) readingSince = now;
        reading = current is { HasCompanionWork: false } ? current : null;

        if (current != null) BackgroundPosition = queue.IndexOf(current) + 1;
        return current;
    }

    private void UpdateBackgroundQueue(bool showTasks)
    {
        foreach (var item in detached.ToArray())
        {
            if (!item.IsActiveViewModel || item == detachedCall && !item.IsRealtimeCallActive) Release(item);
            else if (item.IsRealtimeCallActive) detachedCall = item;
            else if (!item.HasCompanionWork && (!Enabled || Background == 0)) Release(item);
            else if (showTasks && IsQueued(item)) queue.Add(item);
        }
    }

    private void Forget(ChatPageViewModel item)
    {
        if (item == detachedCall) detachedCall = null;
        if (item == reading) reading = null;
        if (item == selected) selected = null;
        detached.Remove(item);
        dismissed.Remove(item);
        queue.Remove(item);
    }

    private void Release(ChatPageViewModel item)
    {
        Forget(item);
        item.Dispose();
    }
}
