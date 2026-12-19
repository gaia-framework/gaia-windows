using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Vortice.MediaFoundation;
using static Vortice.MediaFoundation.MediaFactory;
using Keys = Vortice.MediaFoundation.MediaTypeAttributeKeys;

namespace GaiaDesktop.Services.Voice;

/// <summary>One synchronous Windows encoder per camera. Input is tightly packed NV12, output is Annex B.</summary>
[SupportedOSPlatform("windows")]
public sealed class LiveH264Encoder : IDisposable
{
    private readonly IMFTransform transform;
    private readonly int capacity;
    private readonly int length;
    private readonly int fps;
    private long frame;
    private bool disposed;

    public LiveH264Encoder(int width, int height, int fps)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fps, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fps, 60);

        if (width is < 2 or > 640 || height is < 2 or > 640 || width % 2 != 0 || height % 2 != 0)
            throw new ArgumentException("NV12 requires even dimensions up to 640 pixels.");

        length = width * height * 3 / 2;
        this.fps = fps;
        MFStartup(true).CheckError();

        try
        {
            transform = CreateTransform();
            Configure(transform, width, height, fps);
            capacity = transform.GetOutputStreamInfo(0).Size;
            transform.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
            transform.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);
        }
        catch
        {
            transform?.Dispose();
            MFShutdown();
            throw;
        }
    }

    public byte[] Encode(byte[] nv12)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(nv12);
        if (nv12.Length != length)
            throw new ArgumentException("The camera format changed.", nameof(nv12));

        using var input = MFCreateSample();
        using var raw = MFCreateMemoryBuffer(length);
        raw.Lock(out var source, out _, out _);
        try
        {
            Marshal.Copy(nv12, 0, source, length);
        }
        finally
        {
            raw.Unlock();
        }

        raw.CurrentLength = length;
        input.AddBuffer(raw);
        input.SampleTime = frame++ * TimeSpan.TicksPerSecond / fps;
        input.SampleDuration = TimeSpan.TicksPerSecond / fps;
        transform.ProcessInput(0, input, 0);
        return ReadAccessUnit();
    }

    private byte[] ReadAccessUnit()
    {
        using var output = MFCreateSample();
        using var encoded = MFCreateMemoryBuffer(capacity);
        output.AddBuffer(encoded);
        var data = new OutputDataBuffer { Sample = output };
        var result = transform.ProcessOutput(0, 1, ref data, out _);
        data.Events?.Dispose();
        result.CheckError();

        encoded.Lock(out var source, out _, out var size);
        try
        {
            var bytes = new byte[size];
            Marshal.Copy(source, bytes, 0, size);
            return bytes;
        }
        finally
        {
            encoded.Unlock();
        }
    }

    private static IMFTransform CreateTransform()
    {
        // The Windows inbox synchronous encoder emits SPS and PPS with each IDR.
        Guid classId = new("6ca50344-051a-4ded-9779-a43305165e35"); // CLSID_CMSH264EncoderMFT
        var iid = typeof(IMFTransform).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(in classId, 0, 1, in iid, out var pointer));
        return new IMFTransform(pointer);
    }

    private static void Configure(IMFTransform encoder, int width, int height, int fps)
    {
        var codec = (ICodecApi)Marshal.GetObjectForIUnknown(encoder.NativePointer);
        try
        {
            Set(codec, new("9c27891a-ed7a-40e1-88e8-b22727a024ee"), true); // AVLowLatencyMode
            Set(codec, new("95f31b26-95a4-41aa-9303-246a7fc6eef1"), (uint)fps); // AVEncMPVGOPSize
            Set(codec, new("8d390aac-dc5c-4200-b57f-814d04babab2"), 0u); // AVEncMPVDefaultBPictureCount
        }
        finally
        {
            Marshal.ReleaseComObject(codec);
        }

        using var output = MFCreateMediaType();
        SetFormat(output, VideoFormatGuids.H264, width, height, fps);
        output.Set(Keys.AvgBitrate, fps switch { <= 15 => 500_000u, <= 30 => 800_000u, _ => 1_200_000u }).CheckError();
        output.Set(Keys.Mpeg2Profile, 66u).CheckError(); // Baseline
        output.Set(Keys.Mpeg2Level, 31u).CheckError();
        encoder.SetOutputType(0, output, 0);

        using var input = MFCreateMediaType();
        SetFormat(input, VideoFormatGuids.NV12, width, height, fps);
        encoder.SetInputType(0, input, 0);
    }

    private static void SetFormat(IMFMediaType type, Guid format, int width, int height, int fps)
    {
        type.Set(Keys.MajorType, MediaTypeGuids.Video).CheckError();
        type.Set(Keys.Subtype, format).CheckError();
        type.Set(Keys.InterlaceMode, (uint)VideoInterlaceMode.Progressive).CheckError();
        MFSetAttributeSize(type, Keys.FrameSize, (uint)width, (uint)height).CheckError();
        MFSetAttributeRatio(type, Keys.FrameRate, (uint)fps, 1).CheckError();
        MFSetAttributeRatio(type, Keys.PixelAspectRatio, 1, 1).CheckError();
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        transform.Dispose();
        MFShutdown();
    }

    private static void Set(ICodecApi codec, Guid key, object value) => codec.SetValue(in key, ref value);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(in Guid classId, nint outer, int context, in Guid iid, out nint result);

    // strmif.h ICodecAPI through SetValue. Windows uses a VARIANT to distinguish BOOL and UINT32.
    [ComImport, Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICodecApi
    {
        void IsSupported(in Guid key);

        void IsModifiable(in Guid key);

        void GetParameterRange(in Guid key, nint minimum, nint maximum, nint step);

        void GetParameterValues(in Guid key, nint values, nint count);

        void GetDefaultValue(in Guid key, nint value);

        void GetValue(in Guid key, nint value);

        void SetValue(in Guid key, [MarshalAs(UnmanagedType.Struct)] ref object value);
    }
}
