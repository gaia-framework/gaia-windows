using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Threading;
using GaiaDesktop.Services.Audio;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Media.Render;
using WinRT;

namespace GaiaDesktop.Services.WinUI.Audio;
/// <summary>Windows communications processing stays enabled during simultaneous playback.</summary>
public sealed class CommunicationsAudioCapture : IAudioCommunicationsCapture
{
    private readonly object gate = new();
    private AudioGraph? graph;
    private AudioDeviceInputNode? input;
    private AudioFrameOutputNode? output;
    private long generation;
    private long muteGeneration;
    private int disposed;
    private bool muted;
    private readonly BoundedVoiceCaptureDelivery delivery;
    private byte[] chunk = new byte[1920];
    private int chunkBytes;

    public event Action<byte[]>? AudioCaptured;

    public event Action<Exception>? Failed;

    public CommunicationsAudioCapture(ILoggerService? logger = null) => delivery = new(IsCurrentFrame, DeliverFrame, ReportDeliveryFailure, logger: logger);

    private bool IsCurrentFrame(VoiceCaptureFrame frame)
    {
        lock (gate)
            return disposed == 0 && graph != null && frame.Generation == generation;
    }

    private void DeliverFrame(VoiceCaptureFrame frame)
    {
        // Stop/mute and delivery share the same fence. PCM subscribers only enqueue transport work;
        // UI updates and failure handling marshal themselves through IDispatcherService.
        lock (gate)
        {
            if (disposed != 0 || graph == null || frame.Generation != generation)
                return;

            if (muted || frame.MuteGeneration != muteGeneration)
                Array.Clear(frame.Pcm);

            AudioCaptured?.Invoke(frame.Pcm);
        }
    }

    private void ReportDeliveryFailure(VoiceCaptureFrame frame, Exception error)
    {
        lock (gate)
        {
            if (disposed == 0 && graph != null && frame.Generation == generation)
                Failed?.Invoke(error);
        }
    }

    public async Task StartAsync()
    {
        long started;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed != 0, this);

            if (graph != null)
                return;

            started = ++generation;
        }

        var encoding = AudioEncodingProperties.CreatePcm(24000, 1, 32);
        encoding.Subtype = MediaEncodingSubtypes.Float;

        var created = await AudioGraph.CreateAsync(new AudioGraphSettings(AudioRenderCategory.Communications) { DesiredRenderDeviceAudioProcessing = AudioProcessing.Default, EncodingProperties = encoding, QuantumSizeSelectionMode = QuantumSizeSelectionMode.ClosestToDesired, DesiredSamplesPerQuantum = 480, });

        if (!IsCurrent(started))
        {
            created.Graph?.Dispose();

            return;
        }

        if (created.Status != AudioGraphCreationStatus.Success)
            throw new InvalidOperationException($"Communications audio could not start: {created.Status}.");

        var candidate = created.Graph;

        try
        {
            var capture = await candidate.CreateDeviceInputNodeAsync(MediaCategory.Communications, encoding);

            if (!IsCurrent(started))
            {
                candidate.Dispose();

                return;
            }

            if (capture.Status != AudioDeviceNodeCreationStatus.Success)
                throw new InvalidOperationException($"Microphone unavailable: {capture.Status}. Check Windows microphone permissions and your audio device.");

            var frames = candidate.CreateFrameOutputNode(encoding);
            capture.DeviceInputNode.AddOutgoingConnection(frames);
            lock (gate)
            {
                if (started != generation)
                {
                    candidate.Dispose();

                    return;
                }

                if (frames.EncodingProperties.SampleRate != 24000 || frames.EncodingProperties.ChannelCount != 1 || frames.EncodingProperties.BitsPerSample != 32)
                    throw new InvalidOperationException("Windows did not provide the requested voice audio format.");

                graph = candidate;
                input = capture.DeviceInputNode;
                output = frames;
                chunkBytes = 0;
                graph.QuantumStarted += OnQuantum;
                graph.UnrecoverableErrorOccurred += OnGraphError;
                graph.Start();
            }
        }
        catch
        {
            candidate.Dispose();
            throw;
        }
    }

    private unsafe void OnQuantum(AudioGraph sender, object args)
    {
        List<byte[]> completed = [];
        long capturedGeneration;
        long capturedMuteGeneration;

        try
        {
            lock (gate)
            {
                if (!ReferenceEquals(graph, sender) || output == null)
                    return;

                capturedGeneration = generation;
                capturedMuteGeneration = muteGeneration;

                using var frame = output.GetFrame();
                using var buffer = frame.LockBuffer(AudioBufferAccessMode.Read);
                using var reference = buffer.CreateReference();
                reference.As<IMemoryBufferByteAccess>().GetBuffer(out var bytes, out var capacity);

                if (buffer.Length > capacity || buffer.Length % 4 != 0)
                    throw new InvalidOperationException("Invalid microphone frame.");

                var samples = new ReadOnlySpan<float>(bytes, checked((int)buffer.Length / 4));

                AppendSamples(samples, completed);
            }

            foreach (var pcm in completed)
            {
                lock (gate)
                {
                    if (generation != capturedGeneration || graph == null)
                        return;

                    if (muted)
                        Array.Clear(pcm);
                }

                if (!delivery.TryEnqueue(pcm, capturedGeneration, capturedMuteGeneration))
                    throw new VoiceCaptureDeliveryException("capture_queue_capacity", delivery.QueueDepth);
            }
        }
        catch (Exception exception)
        {
            ReportGraphFailure(sender, exception);
        }
    }

    private void AppendSamples(ReadOnlySpan<float> samples, List<byte[]> completed)
    {
        foreach (var sample in samples)
        {
            var normalized = muted || !float.IsFinite(sample) ? 0 : Math.Clamp(sample, -1, 1);
            var pcm = (short)Math.Clamp((int)MathF.Round(normalized * 32768), short.MinValue, short.MaxValue);
            chunk[chunkBytes++] = (byte)pcm;
            chunk[chunkBytes++] = (byte)(pcm >> 8);

            if (chunkBytes == chunk.Length)
            {
                completed.Add(chunk);
                chunk = new byte[1920];
                chunkBytes = 0;
            }
        }
    }

    private void OnGraphError(AudioGraph sender, AudioGraphUnrecoverableErrorOccurredEventArgs args) => ReportGraphFailure(sender, new InvalidOperationException($"Voice audio device failed: {args.Error}."));

    private bool IsCurrent(long started)
    {
        lock (gate)
            return started == generation && disposed == 0;
    }

    private void ReportGraphFailure(AudioGraph sender, Exception exception)
    {
        // Failed subscribers marshal UI work asynchronously; no task is allocated per failed quantum.
        lock (gate)
        {
            if (disposed == 0 && ReferenceEquals(graph, sender))
                Failed?.Invoke(exception);
        }
    }

    public void SetMuted(bool muted)
    {
        lock (gate)
        {
            this.muted = muted;
            muteGeneration++;
            Array.Clear(chunk);
            chunkBytes = 0;
        }
    }

    public void Stop()
    {
        AudioGraph? previous;
        lock (gate)
        {
            generation++;
            previous = graph;
            graph = null;
            input = null;
            output = null;
            chunkBytes = 0;
            Array.Clear(chunk);
        }

        if (previous != null)
        {
            previous.QuantumStarted -= OnQuantum;
            previous.UnrecoverableErrorOccurred -= OnGraphError;
            previous.Stop();
            previous.Dispose();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;

        Stop();
        delivery.Dispose();
    }

    [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private unsafe interface IMemoryBufferByteAccess
    {
        void GetBuffer(out byte* buffer, out uint capacity);
    }
}
