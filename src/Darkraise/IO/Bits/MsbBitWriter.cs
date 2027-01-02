using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Darkraise.IO.Bits;

// Bits go out most significant first. Whole bytes are staged and reach the output on Flush (or when the stage fills);
// Flush requires the caller to pad to a byte boundary first.
internal sealed class MsbBitWriter(IBufferWriter<byte> output, ByteStuffing stuffing = ByteStuffing.None)
{
    private const int StageSize = 512;

    private readonly IBufferWriter<byte> _output = output ?? throw new ArgumentNullException(nameof(output));
    private readonly ByteStuffing _stuffing = stuffing;

    // Without the stuffing, which goes in when the stage is drained. Headroom for a write of eight bytes at its end.
    private readonly byte[] _stage = new byte[StageSize + 8];
    private int _staged;
    private ulong _accumulator;
    private int _bits;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(uint value, int n)
    {
        if ((uint)n > 32)
            ThrowBadCount(n);
        _accumulator = (_accumulator << n) | (value & (uint)((1UL << n) - 1));
        _bits += n;
        if (_bits >= 32)
            EmitFour();
    }

    /// <summary>
    /// Room for <paramref name="bytes"/> bytes and the seven behind them, for a caller that writes many short codes with
    /// <see cref="Put"/>, and the bits not written yet. It ends with <see cref="PutBack"/>, before any other call.
    /// </summary>
    public ref byte Take(int bytes, out ulong accumulator, out int count)
    {
        if (_bits >= 8)
            EmitBytes();
        if (_staged + bytes > StageSize)
            Drain();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bytes, StageSize);
        accumulator = _accumulator;
        count = _bits;
        return ref _stage[_staged];
    }

    /// <summary>Writes up to 57 bits whose upper ones are zero, and moves past the whole bytes that are now there.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Put(ref byte stage, ref int at, ref ulong accumulator, ref int count, ulong value, int n)
    {
        accumulator = (accumulator << n) | value;
        count += n;
        ulong next = accumulator << (64 - count);
        Unsafe.WriteUnaligned(
            ref Unsafe.Add(ref stage, at),
            BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(next) : next
        );
        at += count >> 3;
        count &= 7;
    }

    public void PutBack(int bytes, ulong accumulator, int count)
    {
        _staged += bytes;
        _accumulator = accumulator;
        _bits = count;
    }

    public void PadToByte(bool ones)
    {
        if ((_bits & 7) != 0)
        {
            int pad = 8 - (_bits & 7);
            Write(ones ? (1u << pad) - 1 : 0u, pad);
        }
    }

    public void Flush()
    {
        if ((_bits & 7) != 0)
            throw new InvalidOperationException("Pad to a byte boundary before flushing the bit writer.");
        EmitBytes();
        Drain();
    }

    // Under 32 bits stay behind, so that the next write of up to 32 fits.
    private void EmitFour()
    {
        _bits -= 32;
        BinaryPrimitives.WriteUInt32BigEndian(_stage.AsSpan(_staged, 4), (uint)(_accumulator >> _bits));
        _staged += 4;
        if (_staged >= StageSize)
            Drain();
    }

    // The whole bytes, three at most.
    private void EmitBytes()
    {
        while (_bits >= 8)
        {
            _bits -= 8;
            _stage[_staged++] = (byte)(_accumulator >> _bits);
        }
    }

    private static void ThrowBadCount(int n)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(n, 32);
    }

    private void Drain()
    {
        ReadOnlySpan<byte> staged = _stage.AsSpan(0, _staged);
        _staged = 0;
        while (_stuffing == ByteStuffing.Jpeg)
        {
            int full = staged.IndexOf((byte)0xFF);
            if (full < 0)
                break;
            Span<byte> stuffed = _output.GetSpan(full + 2);
            staged[..(full + 1)].CopyTo(stuffed);
            stuffed[full + 1] = 0;
            _output.Advance(full + 2);
            staged = staged[(full + 1)..];
        }
        if (staged.IsEmpty)
            return;
        staged.CopyTo(_output.GetSpan(staged.Length));
        _output.Advance(staged.Length);
    }
}
