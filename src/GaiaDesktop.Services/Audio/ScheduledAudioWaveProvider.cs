using System.Runtime.InteropServices;
using NAudio.Wave;

namespace GaiaDesktop.Services.Audio;
/// <summary>Registers only the WASAPI render thread with the Windows audio scheduler.</summary>
internal sealed class ScheduledAudioWaveProvider(IWaveProvider source, Func<Action?>? register = null, Action<bool>? registrationObserved = null) : IWaveProvider
{
    private readonly Func<Action?> register = register ?? RegisterAudioThread;
    private Action? release;
    private int ownerThread;

    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(byte[] buffer, int offset, int count)
    {
        var current = Environment.CurrentManagedThreadId;

        if (ownerThread == 0)
        {
            ownerThread = current;
            release = register();
            registrationObserved?.Invoke(release != null);
        }

        if (ownerThread != current)
            throw new InvalidOperationException("Audio rendering changed threads.");

        return source.Read(buffer, offset, count);
    }

    // NAudio invokes PlaybackStopped on the render thread when no UI context was captured.
    public void RenderStopped()
    {
        if (ownerThread == 0)
            return;

        if (ownerThread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Audio scheduler cleanup must run on its render thread.");

        var cleanup = release;
        release = null;
        ownerThread = 0;
        cleanup?.Invoke();
    }

    private static Action? RegisterAudioThread()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        uint taskIndex = 0;
        var handle = AvSetMmThreadCharacteristics("Audio", ref taskIndex);

        // Some managed Windows environments disable MMCSS. Keep their existing playback path.
        return handle == 0 ? null : () => AvRevertMmThreadCharacteristics(handle);
    }

    [DllImport("avrt.dll", EntryPoint = "AvSetMmThreadCharacteristicsW", CharSet = CharSet.Unicode)]
    private static extern nint AvSetMmThreadCharacteristics(string taskName, ref uint taskIndex);

    [DllImport("avrt.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AvRevertMmThreadCharacteristics(nint handle);
}
