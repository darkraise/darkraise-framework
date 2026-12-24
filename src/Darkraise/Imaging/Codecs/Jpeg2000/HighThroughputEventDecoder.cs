// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/ht_dec.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The adaptive run-length decoder (MEL) of a high throughput block: whether the next quad with an empty neighbourhood
// has a significant sample. It reads forward from the start of the bytes it shares with the codewords, which grow
// toward it from the end, and past them it reads ones.
internal ref struct HighThroughputEventDecoder
{
    // The bytes OpenJPEG looks at before it aligns its reads: one to four by the address of the data, here always four.
    private const int CheckedBytes = 4;

    private readonly ReadOnlySpan<byte> _data;
    private uint _window;
    private int _bits;
    private int _read;
    private int _state;
    private bool _stuffed;

    // The events left in the run, twice their number, odd when the last of them is a one.
    private int _run;

    internal HighThroughputEventDecoder(ReadOnlySpan<byte> data)
    {
        _data = data;
        _run = ReadRun();
    }

    // False when the data starts with a sequence no encoder writes: a byte over 0x8f after 0xff.
    internal static bool IsValid(ReadOnlySpan<byte> data)
    {
        for (int i = 1; i < Math.Min(data.Length, CheckedBytes); i++)
        {
            if (data[i - 1] == 0xff && data[i] > 0x8f)
                return false;
        }
        return true;
    }

    internal bool Next()
    {
        _run -= 2;
        if (_run >= 0)
            return false;
        bool one = _run == -1;
        _run = ReadRun();
        return one;
    }

    private int ReadRun()
    {
        while (_bits < 6)
            ReadByte();
        int exponent = HighThroughputTables.RunExponents[_state];
        if (((_window >> (_bits - 1)) & 1) != 0)
        {
            _bits--;
            _state = Math.Min(_state + 1, 12);
            return ((1 << exponent) - 1) << 1;
        }
        _bits -= exponent + 1;
        _state = Math.Max(_state - 1, 0);
        return ((int)((_window >> _bits) & ((1u << exponent) - 1)) << 1) + 1;
    }

    private void ReadByte()
    {
        uint value = 0xff;
        if (_read < _data.Length)
        {
            value = _data[_read++];
            // The low half of the last byte belongs to the length of the two streams.
            if (_read == _data.Length)
                value |= 0xf;
        }
        int length = _stuffed ? 7 : 8;
        _window = (_window << length) | (value & (0xffu >> (8 - length)));
        _bits += length;
        _stuffed = value == 0xff;
    }
}
