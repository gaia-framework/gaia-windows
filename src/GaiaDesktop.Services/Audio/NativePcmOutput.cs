using Vortice.Multimedia;
using Vortice.XAudio2;

namespace GaiaDesktop.Services.Audio;

internal interface INativePcmOutput : IDisposable
{
    void Enqueue(ReadOnlySpan<byte> pcm);

    void Flush();

    void Start();

    long PlayedSamples { get; }
}

/// <summary>Submits owned PCM to Windows; no managed callbacks run on the audio thread.</summary>
internal sealed class NativePcmOutput : INativePcmOutput
{
    private readonly IXAudio2 engine;
    private readonly IXAudio2MasteringVoice master;
    private readonly IXAudio2SourceVoice voice;
    private readonly Queue<AudioBuffer> buffers = new(64);
    private readonly PcmSubmissionBuffer pending;
    private bool disposed;

    public NativePcmOutput()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Native voice playback requires Windows.");

        engine = XAudio2.XAudio2Create(registerCallback: false);

        try
        {
            master = engine.CreateMasteringVoice();

            try
            {
                voice = engine.CreateSourceVoice(new WaveFormat(24000, 16, 1), enableCallbackEvents: false);
            }
            catch
            {
                master.DestroyVoice();
                master.Dispose();
                throw;
            }
        }
        catch
        {
            engine.Dispose();
            throw;
        }

        pending = new PcmSubmissionBuffer(Submit);
    }

    public void Enqueue(ReadOnlySpan<byte> pcm)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        pending.Enqueue(pcm);
    }

    public void Flush()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        pending.Flush();
    }

    public void Start()
    {
        Flush();
        voice.Start().CheckError();
    }

    public long PlayedSamples
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            var state = voice.State;

            // GetState includes the current buffer. Only free buffers Windows has finished reading.
            while (buffers.Count > state.BuffersQueued)
                buffers.Dequeue().Dispose();

            return checked((long)state.SamplesPlayed);
        }
    }

    private void Submit(ReadOnlySpan<byte> pcm)
    {
        _ = PlayedSamples;

        // Copy into native-owned memory before the managed input or assembly buffer is reused.
        var buffer = AudioBuffer.Create(pcm, BufferFlags.None);

        try
        {
            voice.SubmitSourceBuffer(buffer).CheckError();
        }
        catch
        {
            buffer.Dispose();
            throw;
        }

        buffers.Enqueue(buffer);
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;

        // DestroyVoice waits for native use of source data to finish before memory is released.
        try
        {
            voice.DestroyVoice();
            voice.Dispose();
        }
        finally
        {
            while (buffers.TryDequeue(out var buffer))
                buffer.Dispose();

            try
            {
                master.DestroyVoice();
                master.Dispose();
            }
            finally
            {
                engine.Dispose();
            }
        }
    }
}

internal delegate void SubmitPcm(ReadOnlySpan<byte> pcm);
/// <summary>Coalesces tiny network frames within the existing PCM budget.</summary>
internal sealed class PcmSubmissionBuffer(SubmitPcm submit)
{
    // 20-ms blocks keep one second of audio below XAudio2's 64-buffer limit.
    private readonly byte[] tail = new byte[960];
    private int length;

    public void Enqueue(ReadOnlySpan<byte> pcm)
    {
        if (pcm.IsEmpty || pcm.Length % 2 != 0)
            throw new ArgumentException("Audio requires complete PCM16 samples.", nameof(pcm));

        while (!pcm.IsEmpty)
        {
            if (length == 0 && pcm.Length >= tail.Length)
            {
                submit(pcm[..tail.Length]);
                pcm = pcm[tail.Length..];
                continue;
            }

            var take = Math.Min(tail.Length - length, pcm.Length);
            pcm[..take].CopyTo(tail.AsSpan(length));
            length += take;
            pcm = pcm[take..];

            if (length == tail.Length)
                Flush();
        }
    }

    public void Flush()
    {
        if (length == 0)
            return;

        submit(tail.AsSpan(0, length));
        length = 0;
    }
}
