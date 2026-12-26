using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Darkraise.Win32UI.Imaging;

// The whole of IStream, for a stream that WIC writes into: every pointer a caller may leave null is an nint.
[GeneratedComInterface]
[Guid("0000000c-0000-0000-c000-000000000046")]
internal partial interface IWritableStream
{
    [PreserveSig]
    int Read(nint buffer, uint count, nint read); // slot 3

    [PreserveSig]
    int Write(nint buffer, uint count, nint written); // slot 4

    [PreserveSig]
    int Seek(long move, uint origin, nint newPosition); // slot 5

    [PreserveSig]
    int SetSize(ulong size); // slot 6

    [PreserveSig]
    int CopyTo(nint stream, ulong count, nint read, nint written); // slot 7

    [PreserveSig]
    int Commit(uint flags); // slot 8

    [PreserveSig]
    int Revert(); // slot 9

    [PreserveSig]
    int LockRegion(ulong offset, ulong count, uint type); // slot 10

    [PreserveSig]
    int UnlockRegion(ulong offset, ulong count, uint type); // slot 11

    [PreserveSig]
    int Stat(nint stat, uint flags); // slot 12

    [PreserveSig]
    int Clone(nint stream); // slot 13
}

[StructLayout(LayoutKind.Sequential)]
internal struct StreamStat
{
    public nint Name;
    public uint Type;
    public ulong Size;
    public ulong Modified;
    public ulong Created;
    public ulong Accessed;
    public uint Mode;
    public uint LocksSupported;
    public Guid ClassId;
    public uint StateBits;
    public uint Reserved;
}

// Memory that WIC writes one metadata block into. A few bytes of a file can name the same large value many times, so the
// block's size is known only once it is written: a write past the limit fails, and Overflowed says why.
[GeneratedComClass]
internal sealed unsafe partial class BoundedStream(long limit) : IWritableStream
{
    private const int Ok = 0;
    private const int ErrorNotImplemented = unchecked((int)0x80004001);
    private const int ErrorInvalidFunction = unchecked((int)0x80030001);
    private const int ErrorInvalidPointer = unchecked((int)0x80030009);
    private const int ErrorMediumFull = unchecked((int)0x80030070);
    private const uint TypeStream = 2;
    private const uint ModeReadWrite = 2;

    private readonly long _limit = Math.Clamp(limit, 0, Array.MaxLength);
    private byte[] _bytes = [];
    private int _length;
    private long _position;

    public bool Overflowed { get; private set; }

    public ReadOnlySpan<byte> Written => _bytes.AsSpan(0, _length);

    public int Read(nint buffer, uint count, nint read)
    {
        if (buffer == 0 && count > 0)
        {
            return ErrorInvalidPointer;
        }
        int taken = (int)Math.Min(count, Math.Max(0, _length - _position));
        if (taken > 0)
        {
            _bytes.AsSpan((int)_position, taken).CopyTo(new Span<byte>((void*)buffer, taken));
            _position += taken;
        }
        Set(read, (uint)taken);
        return Ok;
    }

    public int Write(nint buffer, uint count, nint written)
    {
        Set(written, 0u);
        if (count == 0)
        {
            return Ok;
        }
        if (buffer == 0)
        {
            return ErrorInvalidPointer;
        }
        if (_position > _limit - count)
        {
            Overflowed = true;
            return ErrorMediumFull;
        }
        int end = (int)(_position + count);
        Reserve(end);
        new ReadOnlySpan<byte>((void*)buffer, (int)count).CopyTo(_bytes.AsSpan((int)_position));
        _position = end;
        _length = Math.Max(_length, end);
        Set(written, count);
        return Ok;
    }

    public int Seek(long move, uint origin, nint newPosition)
    {
        long from = origin switch
        {
            0 => 0,
            1 => _position,
            2 => _length,
            _ => -1,
        };
        if (from < 0 || move < -from || move > long.MaxValue - from)
        {
            return ErrorInvalidFunction;
        }
        _position = from + move;
        Set(newPosition, (ulong)_position);
        return Ok;
    }

    public int SetSize(ulong size)
    {
        if (size > (ulong)_limit)
        {
            Overflowed = true;
            return ErrorMediumFull;
        }
        int length = (int)size;
        Reserve(length);
        if (length < _length)
        {
            _bytes.AsSpan(length, _length - length).Clear();
        }
        _length = length;
        return Ok;
    }

    public int Stat(nint stat, uint flags)
    {
        if (stat == 0)
        {
            return ErrorInvalidPointer;
        }
        Unsafe.WriteUnaligned(
            (void*)stat,
            new StreamStat
            {
                Type = TypeStream,
                Size = (ulong)_length,
                Mode = ModeReadWrite,
            }
        );
        return Ok;
    }

    public int Commit(uint flags) => Ok;

    public int Revert() => ErrorNotImplemented;

    public int CopyTo(nint stream, ulong count, nint read, nint written) => ErrorNotImplemented;

    public int LockRegion(ulong offset, ulong count, uint type) => ErrorNotImplemented;

    public int UnlockRegion(ulong offset, ulong count, uint type) => ErrorNotImplemented;

    public int Clone(nint stream) => ErrorNotImplemented;

    private void Reserve(int length)
    {
        if (length > _bytes.Length)
        {
            Array.Resize(ref _bytes, (int)Math.Min(_limit, Math.Max(length, Math.Max(256, 2L * _bytes.Length))));
        }
    }

    private static void Set<T>(nint target, T value)
        where T : unmanaged
    {
        if (target != 0)
        {
            Unsafe.WriteUnaligned((void*)target, value);
        }
    }
}
