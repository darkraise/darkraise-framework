using System.Buffers;

namespace Darkraise.IO.Bits;

// Bits go out most significant first. Whole bytes are staged and reach the output on Flush (or when the stage fills);
// Flush requires the caller to pad to a byte boundary first.
internal sealed class MsbBitWriter(IBufferWriter<byte> output, ByteStuffing stuffing = ByteStuffing.None)
{
    private const int StageSize = 512;

    private readonly IBufferWriter<byte> _output = output ?? throw new ArgumentNullException(nameof(output));
    private readonly ByteStuffing _stuffing = stuffing;

    // One byte of headroom so a stuffed FF 00 pair never splits across a stage drain.
    private readonly byte[] _stage = new byte[StageSize + 1];
    private int _staged;
    private ulong _accumulator;
    private int _bits;

    public void Write(uint value, int n)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(n, 32);
        if (n == 0)
            return;
        _accumulator = (_accumulator << n) | (value & (uint)((1UL << n) - 1));
        _bits += n;
        while (_bits >= 8)
        {
            _bits -= 8;
            Emit((byte)(_accumulator >> _bits));
        }
        _accumulator &= (1UL << _bits) - 1;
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
