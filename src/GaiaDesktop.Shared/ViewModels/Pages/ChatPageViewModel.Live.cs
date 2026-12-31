using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Chat;
using Gaia.Sdk.Contracts.Dto.Realtime;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Models.Realtime;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Voice;
using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    private readonly Dictionary<string, (int Epoch, int Index)> liveMessagePositions = new();

    // Live and saved history share canonical message/media identities and the existing chat templates.
    private void ApplyLiveTimelineMessage(ChatMessageDto incoming, int? epoch, int? index)
    {
        if (_isDisposed || incoming.ConversationId != CurrentConversation?.Id || string.IsNullOrWhiteSpace(incoming.Id))
            return;

        incoming.ConversationSources = VisibleSources(incoming.ConversationSources);

        var existing = Messages.FirstOrDefault(message => message.Id == incoming.Id);
        if (existing == null)
        {
            InsertLiveMessage(incoming, epoch, index);
        }
        else
        {
            // Captions only replace text. Existing image elements and receipt identities remain intact.
            foreach (var content in incoming.Content)
            {
                var match = existing.Content.FirstOrDefault(item => MatchesLiveContent(item, content, incoming.Voice?.TaskId));

                MergeLiveContent(existing, content, match, incoming.Voice?.TaskId);
            }

            existing.PersistedSequence = incoming.Sequence ?? existing.PersistedSequence;
            if (!CanShowSources || incoming.ConversationSources != null)
                existing.ConversationSources = incoming.ConversationSources;
            existing.ApplyRealtimeMetadata(incoming);
        }

        if (epoch.HasValue && index.HasValue)
            liveMessagePositions[incoming.Id] = (epoch.Value, index.Value);

        ObserveSummary();
        MessageAdded?.Invoke(this, EventArgs.Empty);
    }

    private bool MatchesLiveContent(MessageContentItem item, MessageContentItem content, string? taskId)
    {
        if (item.Type != content.Type)
            return false;

        if (content.Type == "tool_invocation")
            return _toolInvocations.Matches(item, content, taskId);

        if (content.ContentItemId != null)
            return item.ContentItemId == content.ContentItemId;

        return content.MediaId != null ? item.MediaId == content.MediaId : item.Type == "text";
    }

    private void InsertLiveMessage(ChatMessageDto incoming, int? epoch, int? index)
    {
        var existing = _chatMessageViewModelFactory.CreateViewModelFromDto(incoming);

        var before = epoch.HasValue && index.HasValue ? Messages.FirstOrDefault(message => message.Voice?.SessionId == incoming.Voice?.SessionId && liveMessagePositions.TryGetValue(message.Id, out var position) && (position.Epoch > epoch || (position.Epoch == epoch && position.Index > index))) : null;

        if (before == null)
            Messages.Add(existing);
        else
            Messages.Insert(Messages.IndexOf(before), existing);
    }

    private void MergeLiveContent(ChatMessageViewModel existing, MessageContentItem content, MessageContentItem? match, string? taskId)
    {
        if (match == null)
            existing.Content.Add(content);
        else if (content.Type == "text")
            match.Text = content.Text;
        else if (content.Type == "tool_invocation")
            _toolInvocations.Merge(match, content, taskId, null);
        else
        {
            match.Url = content.Url;
            match.UrlExpiresAt = content.UrlExpiresAt;
        }
    }

    private async Task RefreshLiveInputHistoryAsync(ILiveVoiceSession expectedSession, string expectedConversation)
    {
        var rows = (await ReadLatestAsync(expectedConversation)).Select(ChatMessageDto.FromChatMessage).ToList();

        foreach (var row in rows)
        {
            row.Content = row.Content.Where(item => item.Type != "intermediate_text" || _userSettingsService.Get<bool>(UserSettings.ShowIntermediateMessages) || item.IsSubagentProgressUpdate).ToList();
        }

        await _dispatcherService.RunOnUIThreadAsync(() =>
        {
            if (_isDisposed || !ReferenceEquals(expectedSession, _realtimeVoiceSession) || CurrentConversation?.Id != expectedConversation)
                return;

            MergeLiveInputHistory(rows);
        });
    }

    private void MergeLiveInputHistory(List<ChatMessageDto> rows)
    {
        var known = Messages.Where(message => message.Id.Length != 0).DistinctBy(message => message.Id)
            .ToDictionary(message => message.Id);

        // Work backwards so every missing row already has a known successor.
        ChatMessageViewModel? successor = null;
        for (var index = rows.Count - 1; index >= 0; index--)
        {
            var row = rows[index];
            if (known.TryGetValue(row.Id, out var loaded))
            {
                if (liveMessagePositions.ContainsKey(row.Id))
                    row.Content.RemoveAll(item => item.Type == "text");
                ApplyLiveTimelineMessage(row, null, null);
                successor = loaded;
                continue;
            }

            row.ConversationSources = VisibleSources(row.ConversationSources);
            var added = _chatMessageViewModelFactory.CreateViewModelFromDto(row);
            Messages.Insert(successor == null ? Messages.Count : Messages.IndexOf(successor), added);
            known[row.Id] = added;
            successor = added;
        }
    }

    private IRealtimeProviderService? voiceCatalog;
    private IVoiceCallCoordinator? voiceCallCoordinator;
    private readonly SemaphoreSlim voiceCloseGate = new(1, 1);
    private bool voiceEnding;

    public LiveCallViewModel LiveCall { get; private set; } = null!;

    public VoiceConversationHistoryViewModel CallHistory { get; private set; }

    public ObservableCollection<VoiceModelDto> VoiceModels { get; } = new();

    public ObservableCollection<RealtimeVoiceInfoDto> VoiceChoices { get; private set; } = new();

    private VoiceModelDto? selectedVoiceModel;
    private RealtimeVoiceInfoDto? selectedVoice;

    private async Task OpenVoiceHistoryAsync(ChatMessageViewModel message)
    {
        if (IsRealtimeCallActive || _isDisposed || message.ConversationId != CurrentConversation.Id || string.IsNullOrWhiteSpace(message.Voice?.SessionId))
            return;

        await LiveCall.OpenHistoryAsync(message.Voice.SessionId, message.ConversationId);
        UpdateRealtimeCallBindings();
    }

    private void ResetVoiceContext()
    {
        if (LiveCall == null)
            return;

        CallHistory.Reset();
        liveMessagePositions.Clear();
        _realtimeAudioSession.SetMicrophoneMuted(true);
        _realtimeAudioSession.StopRecording();
        _realtimeAudioSession.ClearPlayer();
        _realtimeVoiceCts?.Cancel();

        if (_realtimeVoiceSession != null || _realtimeVoiceCts != null)
            _ = EndRealtimeCallAsync();

        LiveCall.Begin(null);
        UpdateRealtimeCallBindings();
    }

    public LiveToolHandlingViewModel LiveToolHandling { get; private set; } = new();

    public VoiceModelDto? SelectedVoiceModel
    {
        get => selectedVoiceModel;

        set
        {
            if (!SetProperty(ref selectedVoiceModel, value))
                return;

            LiveToolHandling = new(value);
            OnPropertyChanged(nameof(LiveToolHandling));
            VoiceChoices = new(value?.Voices ?? []);
            OnPropertyChanged(nameof(VoiceChoices));

            SelectedVoice = VoiceChoices.FirstOrDefault(voice => voice.Id == value?.DefaultVoice) ?? VoiceChoices.FirstOrDefault();
            OnPropertyChanged(nameof(RealtimeCallProviderLabel));
            OnPropertyChanged(nameof(RealtimeCallStatusSummary));
        }
    }

    public RealtimeVoiceInfoDto? SelectedVoice
    {
        get => selectedVoice;

        set
        {
            if (SetProperty(ref selectedVoice, value))
            {
                OnPropertyChanged(nameof(RealtimeCallVoiceLabel));
                OnPropertyChanged(nameof(RealtimeCallStatusSummary));
            }
        }
    }

    public async Task LoadVoiceModelsAsync()
    {
        if (voiceCatalog == null)
            return;

        try
        {
            var catalog = await voiceCatalog.GetVoiceModelsAsync();
            var legacy = await voiceCatalog.GetProvidersAsync();

            if (_isDisposed)
                return;

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (IsRealtimeCallActive)
                    return;

                var savedProvider = _userSettingsService.Get<string>(UserSettings.RealtimeProvider) ?? "openai";
                var savedModel = _userSettingsService.Get<string>(UserSettings.RealtimeModel);
                var providers = RealtimeProviderSelection.ForCalls(legacy, catalog.Models);
                var selected = providers.FirstOrDefault(provider =>
                    string.Equals(provider.Name, savedProvider, StringComparison.OrdinalIgnoreCase));
                var previous = SelectedVoiceModel?.Id;
                VoiceModels.Clear();

                foreach (var model in RealtimeProviderSelection.AvailableModels(catalog))
                    VoiceModels.Add(model);

                SelectedVoiceModel = VoiceModels.FirstOrDefault(model => model.Id == previous)
                    ?? RealtimeProviderSelection.SelectModel(VoiceModels, selected, savedModel)
                    ?? VoiceModels.FirstOrDefault(model => model.Runtime == "realtime")
                    ?? VoiceModels.FirstOrDefault(model => model.IsDefault)
                    ?? VoiceModels.FirstOrDefault();

                var savedVoice = _userSettingsService.Get<string>(UserSettings.RealtimeVoice);
                SelectedVoice = VoiceChoices.FirstOrDefault(voice => voice.Id == savedVoice) ?? SelectedVoice;
            });
        }
        catch (Exception exception)
        {
            _loggerService.Warn($"Voice catalog unavailable: {exception.Message}");
        }
    }
}
