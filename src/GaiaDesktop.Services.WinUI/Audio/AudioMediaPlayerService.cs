using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;
using GaiaDesktop.Services.Audio;
using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;

namespace GaiaDesktop.Services.WinUI.Audio;

public sealed class AudioMediaPlayerService(ILoggerService? logger = null) : IAudioMediaPlayerService
{
    private readonly AudioMediaPlaybackLifecycle lifecycle = new();

    public Task PlayAudioAsync(Stream stream, string? contentType, CancellationToken cancellationToken = default) => PlayCoreAsync(stream, contentType, null, cancellationToken);

    public Task PlayAudioAsync(
        Stream stream,
        string? contentType,
        AudioReplayContext context,
        CancellationToken cancellationToken = default) => PlayCoreAsync(stream, contentType, context, cancellationToken);

    private async Task PlayCoreAsync(
        Stream stream,
        string? contentType,
        AudioReplayContext? context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var attempt = lifecycle.Begin(context, receipt => logger?.Info("Voice original replay terminal " + JsonSerializer.Serialize(receipt)), cancellationToken);
        NativePlaybackResources? resources = null;
        InMemoryRandomAccessStream? buffered = null;
        MediaSource? source = null;
        MediaPlayer? player = null;

        try
        {
            using var audioBuffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;

            while ((read = await stream.ReadAsync(chunk, attempt.Token)) > 0)
            {
                if (audioBuffer.Length + read > 32 * 1024 * 1024)
                    throw new InvalidOperationException("Speech audio exceeds the 32 MB playback limit.");

                await audioBuffer.WriteAsync(chunk.AsMemory(0, read), attempt.Token);
            }

            var bytes = audioBuffer.ToArray();

            if (bytes.Length == 0)
                throw new InvalidOperationException("GAIA returned an empty speech audio response.");

            var resolvedType = AudioContentTypeDetector.Resolve(bytes, contentType);
            buffered = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(buffered))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync().AsTask(attempt.Token);
                await writer.FlushAsync().AsTask(attempt.Token);
                writer.DetachStream();
            }

            attempt.Token.ThrowIfCancellationRequested();
            buffered.Seek(0);
            source = MediaSource.CreateFromStream(buffered, resolvedType);
            player = new MediaPlayer();
            resources = new(player, source, buffered, resolvedType, (owner, error) => lifecycle.Complete(attempt, owner, error));
            lifecycle.TryStart(attempt, resources);
        }
        catch (Exception error)
        {
            lifecycle.FailPreparation(attempt, error);
        }

        try
        {
            await attempt.Completion.Task;
        }
        finally
        {
            if (resources != null)
                resources.Dispose();
            else
            {
                Cleanup(() => player?.Dispose());
                Cleanup(() => source?.Dispose());
                Cleanup(() => buffered?.Dispose());
            }
        }
    }

    public void Stop() => lifecycle.Stop();

    public void Dispose()
    {
        lifecycle.Dispose();
        GC.SuppressFinalize(this);
    }

    private static void Cleanup(Action dispose)
    {
        try
        {
            dispose();
        }
        catch
        { /* Attempt completion survives best-effort resource disposal. */
        }
    }

    private sealed class NativePlaybackResources : IAudioMediaPlaybackResources
    {
        private readonly MediaPlayer player;
        private readonly MediaSource source;
        private readonly InMemoryRandomAccessStream stream;
        private readonly string contentType;
        private readonly Action<IAudioMediaPlaybackResources, Exception?> completed;
        private int disposed;

        public NativePlaybackResources(
            MediaPlayer player,
            MediaSource source,
            InMemoryRandomAccessStream stream,
            string contentType,
            Action<IAudioMediaPlaybackResources, Exception?> completed)
        {
            this.player = player;
            this.source = source;
            this.stream = stream;
            this.contentType = contentType;
            this.completed = completed;
            player.MediaEnded += Ended;
            player.MediaFailed += Failed;
        }

        public void Start()
        {
            player.Source = source;
            player.Play();
        }

        private void Ended(MediaPlayer sender, object args)
        {
            if (ReferenceEquals(sender, player) && Volatile.Read(ref disposed) == 0)
                completed(this, null);
        }

        private void Failed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            if (!ReferenceEquals(sender, player) || Volatile.Read(ref disposed) != 0)
                return;

            var detail = string.IsNullOrWhiteSpace(args.ErrorMessage) ? $"{args.Error}; {args.ExtendedErrorCode.Message}" : args.ErrorMessage;
            completed(this, new InvalidOperationException($"Audio playback failed for {contentType}: {detail}"));
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;

            Cleanup(() => player.MediaEnded -= Ended);
            Cleanup(() => player.MediaFailed -= Failed);
            Cleanup(player.Pause);
            Cleanup(() => player.Source = null);
            Cleanup(player.Dispose);
            Cleanup(source.Dispose);
            Cleanup(stream.Dispose);
        }
    }
}
