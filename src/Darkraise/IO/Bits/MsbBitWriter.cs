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

    // Headroom, so that neither a stuffed FF 00 pair nor four bytes split across a stage drain.
    private readonly byte[] _stage = new byte[StageSize + 3];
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
    /// The bits not written yet, fewer than 32, for a caller that keeps them in locals over many short writes. It gives
    /// them back with <see cref="PutBack"/> as soon as they are 32 or more, and before any other call.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Take(out ulong accumulator, out int count)
    {
        accumulator = _accumulator;
        count = _bits;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PutBack(ulong accumulator, int count)
    {
        _accumulator = accumulator;
        _bits = count;
        if (count >= 32)
            EmitFour();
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
        while (_bits != 0)
        {
            _bits -= 8;
            Emit((byte)(_accumulator >> _bits));
        }
        Drain();
    }

    // Under 32 bits stay behind, so that the next write of up to 32 fits.
    private void EmitFour()
    {
        _bits -= 32;
        uint four = (uint)(_accumulator >> _bits);
        if (_stuffing == ByteStuffing.Jpeg && HasFullByte(four))
        {
            for (int shift = 24; shift >= 0; shift -= 8)
                Emit((byte)(four >> shift));
            return;
        }
        BinaryPrimitives.WriteUInt32BigEndian(_stage.AsSpan(_staged, 4), four);
        _staged += 4;
        if (_staged >= StageSize)
            Drain();
    }

    private static bool HasFullByte(uint four) => ((~four - 0x01010101u) & four & 0x80808080u) != 0;

    private static void ThrowBadCount(int n)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(n, 32);
    }

    private void Emit(byte value)
    {
        _stage[_staged++] = value;
        if (value == 0xFF && _stuffing == ByteStuffing.Jpeg)
            _stage[_staged++] = 0x00;
        if (_staged >= StageSize)
            Drain();
    }

    private void Drain()
    {
        if (_staged == 0)
            return;
        _stage.AsSpan(0, _staged).CopyTo(_output.GetSpan(_staged));
        _output.Advance(_staged);
        _staged = 0;
    }
}
