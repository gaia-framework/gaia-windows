using GaiaDesktop.Services.Speech;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Models.Settings;
using Gaia.Sdk.Contracts.Models.Speech;
using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Speech;
using GaiaDesktop.Shared.ViewModels;
using Newtonsoft.Json;

namespace GaiaDesktop.Tests;

public sealed class MessageActionsTests
{
    [Fact]
    public void MessageActionEligibility_TracksRoleContentErrorsAndStreaming()
    {
        var assistant = CreateMessage("assistant", "answer");
        var changedProperties = new List<string?>();
        assistant.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        Assert.True(assistant.CanShowTextActions);
        Assert.True(assistant.CanReadAloud);

        assistant.IsAwaitingResponse = true;
        Assert.False(assistant.CanShowTextActions);
        Assert.False(assistant.CanReadAloud);

        assistant.IsAwaitingResponse = false;
        assistant.Content[0].Text = "updated";
        Assert.True(assistant.CanShowTextActions);
        Assert.Contains(nameof(ChatMessageViewModel.HasTextContent), changedProperties);

        assistant.ErrorMessage = "failed";
        Assert.False(assistant.CanShowTextActions);

        var user = CreateMessage("user", "question");
        Assert.True(user.CanShowTextActions);
        Assert.False(user.CanReadAloud);

        var mediaOnly = new ChatMessageViewModel(new ChatMessageDto
        {
            Id = "media-message",
            ConversationId = "conversation",
            Role = "assistant",
            Content = [new MessageContentItem { Type = "image", Url = "https://example.test/image.png" }],
        });
        Assert.False(mediaOnly.CanShowTextActions);
    }

    [Fact]
    public void ReadAloudState_RaisesDependentNotifications()
    {
        var message = CreateMessage("assistant", "answer");
        var changedProperties = new List<string?>();
        message.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        message.ReadAloudState = MessageReadAloudState.Synthesizing;
        message.ReadAloudState = MessageReadAloudState.Playing;
        message.ReadAloudState = MessageReadAloudState.Idle;

        Assert.Contains(nameof(ChatMessageViewModel.IsReadAloudIdle), changedProperties);
        Assert.Contains(nameof(ChatMessageViewModel.IsReadAloudSynthesizing), changedProperties);
        Assert.Contains(nameof(ChatMessageViewModel.IsReadAloudPlaying), changedProperties);
    }

    [Fact]
    public async Task MessageCommands_UseConfiguredMessageActionsAndTrackEligibility()
    {
        var copied = false;
        var usedAsPrompt = false;
        var read = false;
        var stopped = false;
        var message = CreateMessage("assistant", "answer");

        Assert.False(message.CopyCommand.CanExecute(null));
        message.ConfigureMessageActions(
            _ => copied = true,
            _ => usedAsPrompt = true,
            _ =>
            {
                read = true;
                return Task.CompletedTask;
            },
            _ => stopped = true);

        message.CopyCommand.Execute(null);
        message.UseAsPromptCommand.Execute(null);
        await message.ReadAloudCommand.ExecuteAsync(null);

        Assert.True(copied);
        Assert.True(usedAsPrompt);
        Assert.True(read);
        Assert.False(message.StopReadAloudCommand.CanExecute(null));

        message.ReadAloudState = MessageReadAloudState.Playing;
        Assert.False(message.ReadAloudCommand.CanExecute(null));
        Assert.True(message.StopReadAloudCommand.CanExecute(null));
        message.StopReadAloudCommand.Execute(null);
        Assert.True(stopped);
    }

    [Fact]
    public async Task ReadAloud_TransitionsThroughSynthesisPlaybackAndCompletion_WithoutAutomaticSpeechSetting()
    {
        var speech = new ImmediateSpeechService();
        var audio = new ControllableAudioPlayer();
        using var service = CreateService(speech, audio);
        var message = CreateMessage("assistant", "answer");

        var playback = service.ReadAloudAsync(message);
        await audio.WaitForPlayCountAsync(1);

        Assert.Equal(MessageReadAloudState.Playing, message.ReadAloudState);
        Assert.Equal("answer", speech.LastText);
        Assert.Equal("test-provider", speech.LastProvider);

        audio.CompleteLatest();
        await playback;
        Assert.Equal(MessageReadAloudState.Idle, message.ReadAloudState);
    }

    [Fact]
    public async Task ReadAloud_StopDuringSynthesisCancelsSilently()
    {
        var speech = new BlockingSpeechService();
        var audio = new ControllableAudioPlayer();
        var notifications = new RecordingNotificationService();
        using var service = CreateService(speech, audio, notifications: notifications);
        var message = CreateMessage("assistant", "answer");

        var playback = service.ReadAloudAsync(message);
        await speech.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(MessageReadAloudState.Synthesizing, message.ReadAloudState);

        service.Stop(message);
        await playback;

        Assert.Equal(MessageReadAloudState.Idle, message.ReadAloudState);
        Assert.Empty(notifications.Messages);
        Assert.Equal(0, audio.PlayCount);
    }

    [Fact]
    public async Task ReadAloud_SwitchingMessagesStopsThePreviousPlayback()
    {
        var speech = new ImmediateSpeechService();
        var audio = new ControllableAudioPlayer();
        using var service = CreateService(speech, audio);
        var first = CreateMessage("assistant", "first");
        var second = CreateMessage("assistant", "second");

        var firstPlayback = service.ReadAloudAsync(first);
        await audio.WaitForPlayCountAsync(1);
        var secondPlayback = service.ReadAloudAsync(second);
        await audio.WaitForPlayCountAsync(2);

        Assert.Equal(MessageReadAloudState.Idle, first.ReadAloudState);
        Assert.Equal(MessageReadAloudState.Playing, second.ReadAloudState);

        audio.CompleteLatest();
        await Task.WhenAll(firstPlayback, secondPlayback);
        Assert.Equal(MessageReadAloudState.Idle, second.ReadAloudState);
    }

    [Fact]
    public async Task ReadAloud_FailureResetsStateAndNotifiesOnce()
    {
        var notifications = new RecordingNotificationService();
        using var service = CreateService(new FailingSpeechService(), new ControllableAudioPlayer(), notifications: notifications);
        var message = CreateMessage("assistant", "answer");

        await service.ReadAloudAsync(message);

        Assert.Equal(MessageReadAloudState.Idle, message.ReadAloudState);
        Assert.Single(notifications.Messages);
        Assert.Contains("Read aloud couldn't play", notifications.Messages[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAloud_PlaybackFailureResetsStateAndNotifiesOnce()
    {
        var notifications = new RecordingNotificationService();
        using var service = CreateService(new ImmediateSpeechService(), new FailingAudioPlayer(), notifications: notifications);
        var message = CreateMessage("assistant", "answer");

        await service.ReadAloudAsync(message);

        Assert.Equal(MessageReadAloudState.Idle, message.ReadAloudState);
        Assert.Single(notifications.Messages);
        Assert.Contains("Read aloud couldn't play", notifications.Messages[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAloud_DisposeIsIdempotentAndRejectsReuse()
    {
        var service = CreateService(new ImmediateSpeechService(), new ControllableAudioPlayer());
        service.Dispose();
        service.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            service.ReadAloudAsync(CreateMessage("assistant", "answer")));
    }

    private static ChatMessageViewModel CreateMessage(string role, string text) => new(new ChatMessageDto
    {
        Id = $"{role}-message",
        ConversationId = "conversation",
        Role = role,
        Content = [new MessageContentItem { Type = "text", Text = text }],
    });

    private static MessageReadAloudService CreateService(
        ISpeechService speech,
        IAudioMediaPlayerService audio,
        RecordingNotificationService? notifications = null) =>
        new(
            speech,
            audio,
            new TestSettings(new Dictionary<string, object?>
            {
                [UserSettings.SpeechProvider] = "test-provider",
            }),
            notifications ?? new RecordingNotificationService(),
            new NullLogger());

    private sealed class ImmediateSpeechService : ISpeechService
    {
        public string? LastProvider { get; private set; }
        public string? LastText { get; private set; }

        public Task<SpeechAudioResult> SynthesizeSpeechAsync(string speechProvider, string text, CancellationToken cancellationToken = default)
        {
            LastProvider = speechProvider;
            LastText = text;
            return Task.FromResult(new SpeechAudioResult(new MemoryStream([1, 2, 3]), "audio/mpeg"));
        }

        public Task<string> RecognizeSpeechAsync(Stream audio, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class BlockingSpeechService : ISpeechService
    {
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<SpeechAudioResult> SynthesizeSpeechAsync(string speechProvider, string text, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult(true);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new SpeechAudioResult(new MemoryStream(), "audio/mpeg");
        }

        public Task<string> RecognizeSpeechAsync(Stream audio, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FailingSpeechService : ISpeechService
    {
        public Task<SpeechAudioResult> SynthesizeSpeechAsync(string speechProvider, string text, CancellationToken cancellationToken = default) =>
            Task.FromException<SpeechAudioResult>(new InvalidOperationException("backend unavailable"));

        public Task<string> RecognizeSpeechAsync(Stream audio, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class ControllableAudioPlayer : IAudioMediaPlayerService
    {
        private readonly object _sync = new();
        private readonly List<TaskCompletionSource<bool>> _playbacks = [];

        public int PlayCount
        {
            get
            {
                lock (_sync)
                {
                    return _playbacks.Count;
                }
            }
        }

        public async Task PlayAudioAsync(Stream stream, string? contentType, CancellationToken cancellationToken = default)
        {
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_sync)
            {
                _playbacks.Add(completion);
            }

            await completion.Task.WaitAsync(cancellationToken);
        }

        public void Stop()
        {
            TaskCompletionSource<bool>? active;
            lock (_sync)
            {
                active = _playbacks.LastOrDefault();
            }
            active?.TrySetCanceled();
        }

        public void CompleteLatest()
        {
            TaskCompletionSource<bool>? active;
            lock (_sync)
            {
                active = _playbacks.LastOrDefault();
            }
            active?.TrySetResult(true);
        }

        public async Task WaitForPlayCountAsync(int count)
        {
            using var cancellationSource = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            while (PlayCount < count)
            {
                await Task.Delay(10, cancellationSource.Token);
            }
        }

        public void Dispose()
        {
            Stop();
        }
    }

    private sealed class FailingAudioPlayer : IAudioMediaPlayerService
    {
        public Task PlayAudioAsync(Stream stream, string? contentType, CancellationToken cancellationToken = default) =>
            Task.FromException(new InvalidOperationException("media failure"));

        public void Stop() { }

        public void Dispose() { }
    }

    private sealed class RecordingNotificationService : IInAppNotificationService
    {
        public List<string> Messages { get; } = [];

        public void Display(string message, int duration = 3000)
        {
            Messages.Add(message);
        }
    }

    private sealed class TestSettings(Dictionary<string, object?> values) : IUserSettingsService
    {
        public event EventHandler<string>? SettingChanged;

        public void Set<T>(string settingKey, T value)
        {
            values[settingKey] = value;
            SettingChanged?.Invoke(this, settingKey);
        }

        public T? Get<T>(string settingKey) =>
            values.TryGetValue(settingKey, out var value) && value is T typed ? typed : default;

        public T Get<T>(string settingKey, T defaultOverride) => Get<T>(settingKey) ?? defaultOverride;

        public T? GetAndDeserialize<T>(string settingKey, JsonSerializerSettings jsonSerializerSettings) => default;

        public void SetAndSerialize<T>(string settingKey, T value, JsonSerializerSettings jsonSerializerSettings) =>
            Set(settingKey, value);
    }

    private sealed class NullLogger : ILoggerService
    {
        public void Debug(string message) { }
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message) { }
        public void Error(Exception ex, string message) { }
        public void Fatal(string message) { }
        public void Fatal(Exception ex, string message) { }
    }
}
