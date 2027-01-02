// Origin: https://www.rfc-editor.org/rfc/rfc6386 section 7.3 (bool_encoder, add_one_to_output, write_bool, flush_bool_encoder)
// Version: RFC 6386 (November 2011), ported to C#.
// Licence: IETF Trust Legal Provisions; the RFC's reference code is under Google's BSD licence (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.Numerics;

namespace Darkraise.IO.Compression;

// VP8's boolean entropy encoder. A carry can reach bytes already produced, so the partition is held here and reaches
// the output on Flush, which is called once after the last bool.
internal sealed partial class BoolEncoder(IBufferWriter<byte> output)
{
    private readonly IBufferWriter<byte> _output = output ?? throw new ArgumentNullException(nameof(output));
    private readonly List<byte> _partition = [];
    private uint _range = 255;
    private uint _bottom;
    private int _bitCount = 24;
    private bool _flushed;

    // probability is the chance of a zero scaled to 256.
    public void WriteBool(bool value, int probability)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)probability, 255u, nameof(probability));
        if (_flushed)
            throw new InvalidOperationException("The boolean encoder has been flushed.");
        uint split = 1 + (((_range - 1) * (uint)probability) >> 8);
        if (value)
        {
            _bottom += split;
            _range -= split;
        }
        else
        {
            _range = split;
        }
        int shift = BitOperations.LeadingZeroCount(_range) - 24;
        if (shift == 0)
            return;
        if (shift < _bitCount && _bottom >> (32 - shift) == 0)
        {
            _range <<= shift;
            _bottom <<= shift;
            _bitCount -= shift;
            return;
        }
        while (_range < 128)
        {
            _range <<= 1;
            if ((_bottom & (1u << 31)) != 0)
                AddOneToOutput();
            _bottom <<= 1;
            if (--_bitCount == 0)
            {
                _partition.Add((byte)(_bottom >> 24));
                _bottom &= (1u << 24) - 1;
                _bitCount = 8;
            }
        }
    }

    // An n-bit unsigned value, high bit first, each bit at probability 128.
    public void WriteLiteral(uint value, int n)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(n, 32);
        while (n-- > 0)
            WriteBool(((value >> n) & 1) != 0, 128);
    }

    public void Flush()
    {
        if (_flushed)
            throw new InvalidOperationException("The boolean encoder has been flushed.");
        _flushed = true;
        int c = _bitCount;
        uint v = _bottom;
        if ((v & (1u << (32 - c))) != 0)
            AddOneToOutput();
        v <<= c & 7;
        c >>= 3;
        while (--c >= 0)
            v <<= 8;
        for (int i = 0; i < 4; i++)
        {
            _partition.Add((byte)(v >> 24));
            v <<= 8;
        }

        Span<byte> destination = _output.GetSpan(_partition.Count);
        for (int i = 0; i < _partition.Count; i++)
            destination[i] = _partition[i];
        _output.Advance(_partition.Count);
    }

    // The arithmetic keeps the encoded value below one, so the carry never passes the first byte.
    private void AddOneToOutput()
    {
        int i = _partition.Count - 1;
        while (_partition[i] == 255)
            _partition[i--] = 0;
        _partition[i]++;
    }
}
