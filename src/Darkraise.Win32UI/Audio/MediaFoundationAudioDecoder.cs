using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Darkraise.Audio;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Audio;

/// <summary>
/// Decodes MP3 files with Media Foundation's source reader, to 32-bit float. The frame count is Media Foundation's
/// duration, which for a file without a Xing or VBRI header is estimated from its bit rate, so a stream may end before
/// it; one never reads past it. Seeking is exact: it decodes forward to the frame, from the start of the file when the
/// frame is behind the position, so a seek back costs a decode up to it. Windows N editions without the Media Feature
/// Pack have no Media Foundation: there every file is refused as unsupported.
/// </summary>
public sealed class MediaFoundationAudioDecoder : IAudioDecoder
{
    /// <inheritdoc />
    public AudioFormatInfo Format { get; } = new("mp3", "MP3", [".mp3"]);

    /// <inheritdoc />
    public bool CanDecode(ReadOnlySpan<byte> header, string? extension)
    {
        if (header.StartsWith("ID3"u8))
            return true;
        // An MPEG audio frame header of layer III: eleven sync bits, then any version but the reserved one.
        if (
            header.Length >= 2
            && header[0] == 0xFF
            && (header[1] & 0xE0) == 0xE0
            && (header[1] & 0x18) != 0x08
            && (header[1] & 0x06) == 0x02
        )
            return true;
        return extension is not null && Format.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public AudioStream Open(IByteSource source, AudioDecodeOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        AudioLimits limits = options.Limits;
        if (source.Length > limits.MaxInputBytes)
            throw new AudioLimitExceededException(
                $"the file holds {source.Length} bytes, over the MaxInputBytes cap of {limits.MaxInputBytes}."
            );
        if (source.Length > Array.MaxLength)
            throw new AudioLimitExceededException($"the file holds {source.Length} bytes, more than one array holds.");
        cancellationToken.ThrowIfCancellationRequested();

        var bytes = new byte[source.Length];
        int at = 0;
        while (at < bytes.Length)
        {
            int read = source.ReadAt(at, bytes.AsSpan(at));
            if (read <= 0)
                throw new MalformedFileException("the file ended before its length.");
            at += read;
        }

        return MediaFoundationAudioStream.Open(bytes, limits, cancellationToken);
    }
}

internal sealed unsafe class MediaFoundationAudioStream : AudioStream
{
    // Slots counted from mfobjects.h and mfreadwrite.h of the Windows SDK 10.0.26100, IUnknown's three included.
    private const int QueryInterface = 0;
    private const int AttributesGetUInt32 = 7;
    private const int AttributesSetGuid = 24;
    private const int AttributesSetString = 25;
    private const int ReaderSetStreamSelection = 4;
    private const int ReaderGetCurrentMediaType = 6;
    private const int ReaderSetCurrentMediaType = 7;
    private const int ReaderSetCurrentPosition = 8;
    private const int ReaderReadSample = 9;
    private const int ReaderGetPresentationAttribute = 12;
    private const int SampleConvertToContiguousBuffer = 41;
    private const int BufferLock = 3;
    private const int BufferUnlock = 4;

    private const uint AllStreams = 0xFFFF_FFFE;
    private const uint FirstAudioStream = 0xFFFF_FFFD;
    private const uint MediaSource = 0xFFFF_FFFF;
    private const uint FlagError = 0x1;
    private const uint FlagEndOfStream = 0x2;
    private const ushort VtI8 = 20;
    private const ushort VtUI4 = 19;
    private const ushort VtUI8 = 21;
    private const long TicksPerSecond = 10_000_000;

    private static readonly Guid IidAttributes = new("2cd2d921-c447-44a7-a13c-4adabfc247e3");
    private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid SubType = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid AudioMajor = new("73647561-0000-0010-8000-00aa00389b71");
    private static readonly Guid FloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");
    private static readonly Guid NumChannels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid SamplesPerSecond = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid Duration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
    private static readonly Guid EncodingBitRate = new("6c990d35-bb8e-477a-8598-0d5d96fcd88a");
    private static readonly Guid ContentType = new("fc358289-3cb6-460c-a424-b6681260375a");

    private nint _reader;
    private float[] _pending = [];
    private int _pendingAt;
    private int _pendingCount;
    private bool _ended;
    private long _frame;
    private ExceptionDispatchInfo? _failure;

    private MediaFoundationAudioStream(AudioStreamInfo info, nint reader)
        : base(info) => _reader = reader;

    ~MediaFoundationAudioStream() => Dispose(false);

    public static MediaFoundationAudioStream Open(byte[] file, AudioLimits limits, CancellationToken cancellationToken)
    {
        try
        {
            return OpenReader(file, limits, cancellationToken);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new UnsupportedFormatException("Media Foundation is not available on this system.");
        }
    }

    private static MediaFoundationAudioStream OpenReader(byte[] file, AudioLimits limits, CancellationToken cancellationToken)
    {
        if (NativeMethods.MFStartup(NativeMethods.MfVersion, NativeMethods.MfStartupLite) < 0)
            throw new UnsupportedFormatException("Media Foundation is not available on this system.");
        nint stream = 0,
            byteStream = 0,
            reader = 0;
        try
        {
            fixed (byte* bytes = file)
                stream = NativeMethods.SHCreateMemStream(bytes, (uint)file.Length);
            if (stream == 0)
                throw new InsufficientMemoryException("The file could not be copied into a stream.");
            Check(NativeMethods.MFCreateMFByteStreamOnStream(stream, &byteStream), "wrap the file");
            SetContentType(byteStream);
            Check(NativeMethods.MFCreateSourceReaderFromByteStream(byteStream, 0, &reader), "read the file");
            cancellationToken.ThrowIfCancellationRequested();

            Check(Call(reader, ReaderSetStreamSelection, AllStreams, 0), "deselect the streams");
            Check(Call(reader, ReaderSetStreamSelection, FirstAudioStream, 1), "find an audio stream");
            SetFloatOutput(reader);
            (int channels, int rate) = ReadFormat(reader);
            if (channels < 1 || channels > limits.MaxChannels)
                throw new AudioLimitExceededException(
                    $"the file declares {channels} channels, outside 1 to the MaxChannels cap of {limits.MaxChannels}."
                );
            if (rate < 1 || rate > limits.MaxSampleRate)
                throw new AudioLimitExceededException(
                    $"the file declares {rate} frames a second, outside 1 to the MaxSampleRate cap of {limits.MaxSampleRate}."
                );

            long? frames = null;
            if (TryPresentationAttribute(reader, Duration, out ulong ticks))
            {
                frames = (long)Math.Round((double)ticks * rate / TicksPerSecond);
                if (frames > limits.MaxFrames)
                    throw new AudioLimitExceededException(
                        $"the file declares {frames} frames, over the MaxFrames cap of {limits.MaxFrames}."
                    );
            }

            int? bitRate =
                TryPresentationAttribute(reader, EncodingBitRate, out ulong bits) && bits is > 0 and <= int.MaxValue
                    ? (int)bits
                    : null;
            var opened = new MediaFoundationAudioStream(
                new AudioStreamInfo("MP3", rate, channels, frames, bitRate, null),
                reader
            );
            reader = 0;
            return opened;
        }
        catch
        {
            if (reader != 0)
                Marshal.Release(reader);
            _ = NativeMethods.MFShutdown();
            throw;
        }
        finally
        {
            if (byteStream != 0)
                Marshal.Release(byteStream);
            if (stream != 0)
                Marshal.Release(stream);
        }
    }

    protected override int ReadFrames(Span<float> destination, CancellationToken cancellationToken)
    {
        if (_failure is { } failure)
        {
            _failure = null;
            failure.Throw();
        }

        int channels = Info.Channels;
        int wanted = destination.Length / channels;
        if (Info.FrameCount is long count)
            wanted = (int)Math.Min(wanted, Math.Max(0, count - _frame));
        int written = 0;
        while (written < wanted)
        {
            if (_pendingAt == _pendingCount && !TryNext(written, cancellationToken))
                break;
            int take = Math.Min(wanted - written, (_pendingCount - _pendingAt) / channels);
            _pending.AsSpan(_pendingAt, take * channels).CopyTo(destination[(written * channels)..]);
            _pendingAt += take * channels;
            written += take;
        }

        _frame += written;
        return written;
    }

    // Media Foundation's sample times after a seek do not match the frames a sequential decode yields (the decoder
    // trims the encoder delay only from the start), so a seek decodes forward to the frame, from the start when the
    // frame is behind the position.
    protected override long SeekFrames(long frame, CancellationToken cancellationToken)
    {
        _failure = null;
        if (Info.FrameCount is long count && frame >= count)
            return _frame = frame;
        if (frame < _frame)
        {
            SetPosition(0);
            _frame = 0;
        }

        int channels = Info.Channels;
        while (_frame < frame)
        {
            if (_pendingAt == _pendingCount && !Next(cancellationToken))
                break;
            int skip = (int)Math.Min(frame - _frame, (_pendingCount - _pendingAt) / channels);
            _pendingAt += skip * channels;
            _frame += skip;
        }

        return _frame;
    }

    protected override void Dispose(bool disposing)
    {
        if (_reader != 0)
        {
            Marshal.Release(_reader);
            _reader = 0;
            _ = NativeMethods.MFShutdown();
        }

        base.Dispose(disposing);
    }

    // Next in the middle of a read: a failure ends the read when it already has frames to return. A cancelled read goes on in
    // the next one, and any other failure is thrown there.
    private bool TryNext(int written, CancellationToken cancellationToken)
    {
        try
        {
            return Next(cancellationToken);
        }
        catch (OperationCanceledException) when (written > 0)
        {
            return false;
        }
        catch (MalformedFileException exception) when (written > 0)
        {
            _failure = ExceptionDispatchInfo.Capture(exception);
            return false;
        }
    }

    // Reads the next decoded sample into the pending buffer; false at the end.
    private bool Next(CancellationToken cancellationToken)
    {
        _pendingAt = _pendingCount = 0;
        if (_ended)
            return false;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            uint actual,
                flags;
            long time;
            nint sample = 0;
            int hr = (
                (delegate* unmanaged[Stdcall]<nint, uint, uint, uint*, uint*, long*, nint*, int>)Slot(_reader, ReaderReadSample)
            )(_reader, FirstAudioStream, 0, &actual, &flags, &time, &sample);
            try
            {
                if (hr < 0 || (flags & FlagError) != 0)
                    throw new MalformedFileException($"Media Foundation cannot decode the file (HRESULT 0x{hr:X8}).");
                if ((flags & FlagEndOfStream) != 0)
                {
                    _ended = true;
                    return false;
                }

                if (sample == 0 || !CopySample(sample))
                    continue;
                return true;
            }
            finally
            {
                if (sample != 0)
                    Marshal.Release(sample);
            }
        }
    }

    // Copies a sample's whole frames into the pending buffer; false when it holds none.
    private bool CopySample(nint sample)
    {
        nint buffer = 0;
        Check(
            ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(sample, SampleConvertToContiguousBuffer))(sample, &buffer),
            "read a decoded sample"
        );
        try
        {
            byte* data;
            uint maximum,
                length;
            Check(
                ((delegate* unmanaged[Stdcall]<nint, byte**, uint*, uint*, int>)Slot(buffer, BufferLock))(
                    buffer,
                    &data,
                    &maximum,
                    &length
                ),
                "lock a decoded sample"
            );
            try
            {
                int floats = (int)(length / sizeof(float)) / Info.Channels * Info.Channels;
                if (_pending.Length < floats)
                    _pending = new float[floats];
                new ReadOnlySpan<float>(data, floats).CopyTo(_pending);
                _pendingAt = 0;
                _pendingCount = floats;
                return floats > 0;
            }
            finally
            {
                ((delegate* unmanaged[Stdcall]<nint, int>)Slot(buffer, BufferUnlock))(buffer);
            }
        }
        finally
        {
            Marshal.Release(buffer);
        }
    }

    private void SetPosition(long ticks)
    {
        var position = new PropVariant { Type = VtI8, Value = ticks };
        Guid none = Guid.Empty;
        Check(
            ((delegate* unmanaged[Stdcall]<nint, Guid*, PropVariant*, int>)Slot(_reader, ReaderSetCurrentPosition))(
                _reader,
                &none,
                &position
            ),
            "seek"
        );
        _ended = false;
        _pendingAt = _pendingCount = 0;
    }

    private static void SetContentType(nint byteStream)
    {
        Guid iid = IidAttributes;
        nint attributes = 0;
        if (
            ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(byteStream, QueryInterface))(
                byteStream,
                &iid,
                &attributes
            ) < 0
        )
            return;
        try
        {
            Guid key = ContentType;
            fixed (char* type = "audio/mpeg")
                ((delegate* unmanaged[Stdcall]<nint, Guid*, char*, int>)Slot(attributes, AttributesSetString))(
                    attributes,
                    &key,
                    type
                );
        }
        finally
        {
            Marshal.Release(attributes);
        }
    }

    private static void SetFloatOutput(nint reader)
    {
        nint type = 0;
        Check(NativeMethods.MFCreateMediaType(&type), "create a media type");
        try
        {
            SetGuid(type, MajorType, AudioMajor);
            SetGuid(type, SubType, FloatSubtype);
            Check(
                ((delegate* unmanaged[Stdcall]<nint, uint, uint*, nint, int>)Slot(reader, ReaderSetCurrentMediaType))(
                    reader,
                    FirstAudioStream,
                    null,
                    type
                ),
                "decode to float"
            );
        }
        finally
        {
            Marshal.Release(type);
        }
    }

    private static (int Channels, int Rate) ReadFormat(nint reader)
    {
        nint type = 0;
        Check(
            ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(reader, ReaderGetCurrentMediaType))(
                reader,
                FirstAudioStream,
                &type
            ),
            "read the output format"
        );
        try
        {
            return ((int)GetUInt32(type, NumChannels), (int)GetUInt32(type, SamplesPerSecond));
        }
        finally
        {
            Marshal.Release(type);
        }
    }

    private static bool TryPresentationAttribute(nint reader, Guid key, out ulong value)
    {
        var variant = default(PropVariant);
        int hr = (
            (delegate* unmanaged[Stdcall]<nint, uint, Guid*, PropVariant*, int>)Slot(reader, ReaderGetPresentationAttribute)
        )(reader, MediaSource, &key, &variant);
        value = (ulong)variant.Value;
        if (variant.Type == VtUI4)
            value &= uint.MaxValue;
        return hr >= 0 && variant.Type is VtUI8 or VtUI4;
    }

    private static void SetGuid(nint attributes, Guid key, Guid value) =>
        Check(
            ((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)Slot(attributes, AttributesSetGuid))(
                attributes,
                &key,
                &value
            ),
            "set a media type"
        );

    private static uint GetUInt32(nint attributes, Guid key)
    {
        uint value;
        Check(
            ((delegate* unmanaged[Stdcall]<nint, Guid*, uint*, int>)Slot(attributes, AttributesGetUInt32))(
                attributes,
                &key,
                &value
            ),
            "read the output format"
        );
        return value;
    }

    private static int Call(nint reader, int slot, uint stream, int selected) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, int, int>)Slot(reader, slot))(reader, stream, selected);

    private static void* Slot(nint instance, int slot) => (*(void***)instance)[slot];

    private static void Check(int hr, string what)
    {
        if (hr < 0)
            throw new MalformedFileException($"Media Foundation cannot {what} (HRESULT 0x{hr:X8}).");
    }

    // PROPVARIANT holding a 64-bit integer: 24 bytes on 64-bit Windows, of which the value is bytes 8 to 15.
    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public long Value;
        public long Padding;
    }
}
