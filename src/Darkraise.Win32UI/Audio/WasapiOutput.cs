using System.Runtime.InteropServices;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Win32UI.Audio;

/// <summary>
/// The default render device through WASAPI in shared mode, taking 32-bit float frames at the stream's rate and channel
/// count and letting the audio engine convert them. Created on any thread; every other call comes from one thread of
/// the multithreaded apartment.
/// </summary>
internal sealed unsafe class WasapiOutput : IAudioOutput
{
    // Slots counted from mmdeviceapi.h and audioclient.h of the Windows SDK 10.0.26100, IUnknown's three included.
    private const int EnumeratorGetDefaultAudioEndpoint = 4;
    private const int DeviceActivate = 3;
    private const int DeviceGetId = 5;
    private const int ClientInitialize = 3;
    private const int ClientGetBufferSize = 4;
    private const int ClientGetCurrentPadding = 6;
    private const int ClientStart = 10;
    private const int ClientStop = 11;
    private const int ClientReset = 12;
    private const int ClientGetService = 14;
    private const int RenderGetBuffer = 3;
    private const int RenderReleaseBuffer = 4;

    private const int ERender = 0;
    private const int EConsole = 0;
    private const int ClsctxAll = 0x17;
    private const uint AutoConvertPcm = 0x8000_0000;
    private const uint SrcDefaultQuality = 0x0800_0000;
    private const long BufferDuration = 1_000_000; // 100 ms in 100-nanosecond units
    private const int ENotFound = unchecked((int)0x8007_0490);
    private const int DeviceInvalidated = unchecked((int)0x8889_0004);
    private const int ServiceNotRunning = unchecked((int)0x8889_0010);
    private const int ResourcesInvalidated = unchecked((int)0x8889_0026);

    private static readonly Guid ClsidEnumerator = new("bcde0395-e52f-467c-8e3d-c4579291692e");
    private static readonly Guid IidEnumerator = new("a95664d2-9614-4f35-a746-de8db63617e6");
    private static readonly Guid IidAudioClient = new("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2");
    private static readonly Guid IidRenderClient = new("f294acfc-3146-4483-a7bf-addca7c260e2");
    private static readonly Guid FloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

    private nint _enumerator;
    private nint _client;
    private nint _render;
    private int _channels;

    public string? DeviceId { get; private set; }

    public int BufferFrames { get; private set; }

    public string? DefaultDeviceId()
    {
        nint device = DefaultDevice();
        if (device == 0)
            return null;
        try
        {
            return IdOf(device);
        }
        finally
        {
            Marshal.Release(device);
        }
    }

    public bool Open(int sampleRate, int channels)
    {
        Close();
        nint device = DefaultDevice();
        if (device == 0)
            return false;
        try
        {
            string id = IdOf(device);
            nint client;
            Guid iid = IidAudioClient;
            int result = ((delegate* unmanaged[Stdcall]<nint, Guid*, int, nint, nint*, int>)Slot(device, DeviceActivate))(
                device,
                &iid,
                ClsctxAll,
                0,
                &client
            );
            if (IsLost(result))
                return false;
            Check(result, "open the audio device");
            _client = client;

            WaveFormat format = WaveFormat.Float(sampleRate, channels);
            result = (
                (delegate* unmanaged[Stdcall]<nint, int, uint, long, long, WaveFormat*, Guid*, int>)Slot(
                    _client,
                    ClientInitialize
                )
            )(_client, 0, AutoConvertPcm | SrcDefaultQuality, BufferDuration, 0, &format, null);
            if (IsLost(result))
            {
                Close();
                return false;
            }
            Check(result, "start the audio stream");

            uint frames;
            Check(
                ((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(_client, ClientGetBufferSize))(_client, &frames),
                "size the buffer"
            );
            nint render;
            iid = IidRenderClient;
            Check(
                ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(_client, ClientGetService))(_client, &iid, &render),
                "write to the audio device"
            );
            _render = render;
            BufferFrames = (int)frames;
            _channels = channels;
            DeviceId = id;
            return true;
        }
        catch
        {
            Close();
            throw;
        }
        finally
        {
            Marshal.Release(device);
        }
    }

    public int QueuedFrames()
    {
        uint padding;
        CheckPlaying(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(_client, ClientGetCurrentPadding))(_client, &padding));
        return (int)padding;
    }

    public void Write(ReadOnlySpan<float> samples)
    {
        uint frames = (uint)(samples.Length / _channels);
        if (frames == 0)
            return;
        byte* data;
        CheckPlaying(
            ((delegate* unmanaged[Stdcall]<nint, uint, byte**, int>)Slot(_render, RenderGetBuffer))(_render, frames, &data)
        );
        samples.CopyTo(new Span<float>(data, samples.Length));
        CheckPlaying(
            ((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)Slot(_render, RenderReleaseBuffer))(_render, frames, 0)
        );
    }

    public void Start() => CheckPlaying(CallClient(ClientStart));

    public void Stop()
    {
        if (_client != 0)
            CheckPlaying(CallClient(ClientStop));
    }

    public void Reset()
    {
        if (_client != 0)
            CheckPlaying(CallClient(ClientReset));
    }

    public void Close()
    {
        if (_render != 0)
            Marshal.Release(_render);
        if (_client != 0)
        {
            _ = CallClient(ClientStop);
            Marshal.Release(_client);
        }
        (_render, _client, DeviceId, BufferFrames) = (0, 0, null, 0);
    }

    public void Dispose()
    {
        Close();
        if (_enumerator != 0)
        {
            Marshal.Release(_enumerator);
            _enumerator = 0;
        }
    }

    private static bool IsLost(int result) =>
        result is DeviceInvalidated or ServiceNotRunning or ResourcesInvalidated or ENotFound;

    private static void CheckPlaying(int result) => Check(result, "play to the audio device");

    private static void Check(int result, string action)
    {
        if (IsLost(result))
            throw new AudioDeviceLostException();
        if (result < 0)
            throw new InvalidOperationException($"Could not {action} (0x{result:X8}).");
    }

    private static nint Slot(nint instance, int slot) => (*(nint**)instance)[slot];

    private static string IdOf(nint device)
    {
        char* id;
        Check(((delegate* unmanaged[Stdcall]<nint, char**, int>)Slot(device, DeviceGetId))(device, &id), "name the audio device");
        try
        {
            return new string(id);
        }
        finally
        {
            Marshal.FreeCoTaskMem((nint)id);
        }
    }

    private int CallClient(int slot) => ((delegate* unmanaged[Stdcall]<nint, int>)Slot(_client, slot))(_client);

    // The default render device, or 0 when there is none.
    private nint DefaultDevice()
    {
        if (_enumerator == 0)
        {
            int created = Wic.CoCreateInstance(ClsidEnumerator, 0, ClsctxAll, IidEnumerator, out nint enumerator);
            Check(created, "list the audio devices");
            _enumerator = enumerator;
        }

        nint device;
        int result = (
            (delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)Slot(_enumerator, EnumeratorGetDefaultAudioEndpoint)
        )(_enumerator, ERender, EConsole, &device);
        if (IsLost(result))
            return 0;
        Check(result, "find the default audio device");
        return device;
    }

    /// <summary><c>WAVEFORMATEXTENSIBLE</c> of mmreg.h, packed to its 40 bytes.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct WaveFormat
    {
        [FieldOffset(0)]
        public ushort Tag;

        [FieldOffset(2)]
        public ushort Channels;

        [FieldOffset(4)]
        public uint SamplesPerSecond;

        [FieldOffset(8)]
        public uint BytesPerSecond;

        [FieldOffset(12)]
        public ushort BlockAlign;

        [FieldOffset(14)]
        public ushort BitsPerSample;

        [FieldOffset(16)]
        public ushort ExtraSize;

        [FieldOffset(18)]
        public ushort ValidBitsPerSample;

        [FieldOffset(20)]
        public uint ChannelMask;

        [FieldOffset(24)]
        public Guid SubFormat;

        public static WaveFormat Float(int sampleRate, int channels) =>
            new()
            {
                Tag = 0xFFFE,
                Channels = (ushort)channels,
                SamplesPerSecond = (uint)sampleRate,
                BytesPerSecond = (uint)(sampleRate * channels * 4),
                BlockAlign = (ushort)(channels * 4),
                BitsPerSample = 32,
                ExtraSize = 22,
                ValidBitsPerSample = 32,
                ChannelMask = MaskFor(channels),
                SubFormat = FloatSubFormat,
            };

        // The speaker layouts of ksmedia.h for the common counts; any other count is mapped by position.
        private static uint MaskFor(int channels) =>
            channels switch
            {
                1 => 0x4,
                2 => 0x3,
                4 => 0x33,
                6 => 0x3F,
                8 => 0x63F,
                _ => 0,
            };
    }
}
