using System.Buffers;
using System.Buffers.Binary;

namespace Darkraise.IO.Bits;

// Bits go out least significant first. Whole bytes are staged and reach the output on Flush (or when the stage fills);
// Flush requires the caller to pad to a byte boundary first.
internal sealed class LsbBitWriter(IBufferWriter<byte> output)
{
    private const int StageSize = 512;

    private readonly IBufferWriter<byte> _output = output ?? throw new ArgumentNullException(nameof(output));
    private readonly byte[] _stage = new byte[StageSize];
    private int _staged;
    private ulong _accumulator;
    private int _bits;

    public void Write(uint value, int n)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(n, 32);
        if (n == 0)
            return;
        _accumulator |= (ulong)(value & (uint)((1UL << n) - 1)) << _bits;
        _bits += n;
        int bytes = _bits >> 3;
        if (_staged + sizeof(ulong) > StageSize)
            Drain();
        BinaryPrimitives.WriteUInt64LittleEndian(_stage.AsSpan(_staged), _accumulator);
        _staged += bytes;
        _accumulator >>= bytes << 3;
        _bits &= 7;
    }

    public void PadToByte(bool ones)
    {
        if (_bits != 0)
        {
            int pad = 8 - _bits;
            Write(ones ? (1u << pad) - 1 : 0u, pad);
        }
    }

    public void Flush()
    {
        if (_bits != 0)
            throw new InvalidOperationException("Pad to a byte boundary before flushing the bit writer.");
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
