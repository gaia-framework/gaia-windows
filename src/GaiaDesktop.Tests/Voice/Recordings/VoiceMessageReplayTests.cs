using System.Reflection;
using Gaia.Sdk.Voice;
using GaiaDesktop.Services.Voice;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Services.Audio;

namespace GaiaDesktop.Tests;

public sealed class VoiceMessageReplayTests
{
    [Fact]
    public async Task PartialOriginalClipCompletesOnlyAfterAudioAndReleasesOwnership()
    {
        using var calls = new VoiceCallCoordinator();
        using var player = new Player();
        var voice = Client((method, _) => method.Name switch
        {
            "GetEntryReplayAsync" => Task.FromResult(Clip("partial")),
            "DownloadEntryReplayAsync" => Task.FromResult(new byte[] { 1, 2, 3 }),
            _ => throw new NotSupportedException()
        });
        var notices = new List<string>();
        var started = 0;
        var service = new VoiceMessageReplayService(voice, player, calls);
        var replay = service.PlayAsync("session", "entry", notices.Add, () => started++, CancellationToken.None);

        Assert.Equal(1, started);
        Assert.False(replay.IsCompleted);
        Assert.Contains("Original audio · Partial coverage", notices);
        Assert.NotNull(player.Context);
        Assert.Equal("session", player.Context.SessionId);
        Assert.Equal("entry", player.Context.EntryId);
        Assert.Equal(2, player.Context.Revision);
        Assert.Equal("media", player.Context.MediaId);
        Assert.Equal("partial", player.Context.ClipStatus);
        Assert.Equal(3, player.Context.ByteCount);
        Assert.Equal("039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81", player.Context.DownloadedSha256);
        Assert.True(Guid.TryParse(player.Context.AttemptId, out _));
        player.Complete.TrySetResult();
        await replay;

        var owner = new object();

        Assert.True(calls.TryAcquireReplay(owner, () =>
        {
        }));
        calls.ReleaseReplay(owner);
    }

    [Fact]
    public async Task ClipReadinessHintIsScopedAndCancellationRemovesTheWaiter()
    {
        using var calls = new VoiceCallCoordinator();
        using var cancelled = new CancellationTokenSource();
        var wait = calls.WaitForClipUpdateAsync("session", "entry", cancelled.Token);
        calls.NotifyClipUpdated("other", "entry");

        Assert.False(wait.IsCompleted);
        calls.NotifyClipUpdated("session", "entry");
        await wait.WaitAsync(TimeSpan.FromSeconds(1));

        var next = calls.WaitForClipUpdateAsync("session", "entry", cancelled.Token);
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
        calls.NotifyClipUpdated("session", "entry");
    }

    [Fact]
    public async Task ActiveCallBlocksOriginalReplayBeforeFetching()
    {
        using var calls = new VoiceCallCoordinator();
        using var player = new Player();
        var owner = new object();
        await calls.AcquireAsync(owner, () => Task.CompletedTask, CancellationToken.None);

        var service = new VoiceMessageReplayService(Client((_, _) => throw new InvalidOperationException("Unexpected fetch")), player, calls);
        string? notice = null;
        await service.PlayAsync("session", "entry", value => notice = value, () => throw new InvalidOperationException(), CancellationToken.None);

        Assert.Contains("End the active", notice);
        Assert.Equal(0, player.Plays);
        calls.Release(owner);
    }

    [Theory]
    [InlineData("wrong-session", "entry", 1)]
    [InlineData("session", "wrong-entry", 1)]
    [InlineData("session", "entry", -1)]
    public async Task OwnershipAndRevisionFailuresCannotReachPlayback(string session, string entry, int revision)
    {
        using var calls = new VoiceCallCoordinator();
        using var player = new Player();
        var clip = Clip("available");
        clip.SessionId = session;
        clip.EntryId = entry;
        clip.Revision = revision;

        var service = new VoiceMessageReplayService(Client((_, _) => Task.FromResult(clip)), player, calls);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.PlayAsync("session", "entry", _ =>
        {
        }, () =>
        {
        }, CancellationToken.None));

        Assert.Equal(0, player.Plays);
    }

    [Fact]
    public async Task StartingCallCancelsReplayBeforeCaptureOwnerIsReturned()
    {
        using var calls = new VoiceCallCoordinator();
        using var player = new Player();
        var voice = Client((method, _) => method.Name == "GetEntryReplayAsync" ? Task.FromResult(Clip("available")) : Task.FromResult(new byte[] { 1 }));
        var replay = new VoiceMessageReplayService(voice, player, calls).PlayAsync("session", "entry", _ =>
        {
        }, () =>
        {
        }, CancellationToken.None);
        var owner = new object();
        await calls.AcquireAsync(owner, () => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(1, player.Stops);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => replay);

        Assert.True(calls.IsActive);
        calls.Release(owner);
    }

    [Fact]
    public async Task CancelledPreparationDoesNotDownloadAnInterimClip()
    {
        using var calls = new VoiceCallCoordinator();
        using var player = new Player();
        using var cancellation = new CancellationTokenSource();
        var fetches = 0;
        var voice = Client((method, _) =>
        {
            Assert.Equal("GetEntryReplayAsync", method.Name);
            fetches++;

            return Task.FromResult(Clip("preparing"));
        });
        var replay = new VoiceMessageReplayService(voice, player, calls).PlayAsync("session", "entry", _ =>
        {
        }, () =>
        {
        }, cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => replay);

        Assert.Equal(1, fetches);
        Assert.Equal(0, player.Plays);
    }

    private static VoiceEntryReplayDto Clip(string status) => new()
    {
        SessionId = "session",
        EntryId = "entry",
        Scope = "message",
        Status = status,
        Revision = 2,
        MediaId = "media",
        Media = new VoiceRecordingMediaDto
        {
            MediaId = "media",
            Url = "https://example.test/clip.wav"
        }
    };

    private static IVoiceClient Client(Func<MethodInfo, object?[]?, object?> handler)
    {
        var client = DispatchProxy.Create<IVoiceClient, ChatImageDraftSettingsTests.InterfaceStub>();
        ((ChatImageDraftSettingsTests.InterfaceStub)(object)client).Handler = handler;

        return client;
    }

    private sealed class Player : IAudioMediaPlayerService
    {
        public TaskCompletionSource Complete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Plays { get; private set; }

        public int Stops { get; private set; }

        public AudioReplayContext? Context { get; private set; }

        public Task PlayAudioAsync(
            Stream stream,
            string? contentType,
            AudioReplayContext context,
            CancellationToken cancellationToken = default)
        {
            Context = context;

            return PlayAudioAsync(stream, contentType, cancellationToken);
        }

        public Task PlayAudioAsync(Stream stream, string? contentType, CancellationToken cancellationToken = default)
        {
            Plays++;

            Assert.Equal("audio/wav", contentType);

            return Complete.Task.WaitAsync(cancellationToken);
        }

        public void Stop() => Stops++;

        public void Dispose()
        {
        }
    }
}
