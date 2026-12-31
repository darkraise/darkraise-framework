// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/mqc_inl.h, src/lib/openjp2/mqc.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The registers of the arithmetic decoder of ITU-T T.800 Annex C, and of the raw bits of the selective bypass, over one
// terminated segment. The two bytes after the segment must hold 0xFF 0xFF, which no read passes. A coding pass works on
// a copy in a local and stores it back at its end: that is what lets the compiler keep the registers in processor
// registers.
internal unsafe struct MqDecoder
{
    // Arithmetic decoding: the byte read last. Raw bits: the byte to read next.
    private byte* _position;

    // The interval register A, held 16 bits higher than in the standard: a renormalised one has its top bit set.
    private uint _interval;

    // The code register C; the byte read last in raw mode.
    private uint _code;

    private int _bits;

    internal static MqDecoder StartArithmetic(byte* segment)
    {
        var decoder = new MqDecoder
        {
            _position = segment,
            _interval = 0x8000_0000,
            _code = (uint)*segment << 16,
        };
        decoder.ReadByte();
        decoder._code <<= 7;
        decoder._bits -= 7;
        return decoder;
    }

    internal static MqDecoder StartRaw(byte* segment) => new() { _position = segment };

    // The decoded symbol, 0 or 1. context: its entry of BlockTables.MqStates, replaced by the next one.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal uint Decode(uint* context)
    {
        uint state = *context;
        uint probability = state & 0x7FFF_0000;
        uint symbol = (state >> 14) & 1;
        _interval -= probability;
        if (_code < probability)
        {
            if (_interval < probability)
                *context = State(state >> 7);
            else
            {
                symbol ^= 1;
                *context = State(state);
            }
            _interval = probability;
        }
        else
        {
            _code -= probability;
            if ((int)_interval < 0)
                return symbol;
            if (_interval < probability)
            {
                symbol ^= 1;
                *context = State(state);
            }
            else
                *context = State(state >> 7);
        }
        int shift = BitOperations.LeadingZeroCount(_interval);
        _interval <<= shift;
        while (shift > _bits)
        {
            _code <<= _bits;
            shift -= _bits;
            ReadByte();
        }
        _code <<= shift;
        _bits -= shift;
        return symbol;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal uint ReadRawBit()
    {
        if (_bits == 0)
        {
            // Seven bits follow a byte of 0xFF; a byte above 0x8F after it is a marker, where the data ends.
            bool stuffed = _code == 0xFF;
            _bits = 8;
            if (!stuffed || *_position <= 0x8F)
            {
                _code = *_position++;
                if (stuffed)
                    _bits = 7;
            }
        }
        _bits--;
        return (_code >> _bits) & 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ReadByte()
    {
        uint next = _position[1];
        if (*_position != 0xFF)
        {
            _position++;
            _code += next << 8;
            _bits = 8;
        }
        else if (next <= 0x8F)
        {
            _position++;
            _code += next << 9;
            _bits = 7;
        }
        else
        {
            _code += 0xFF00;
            _bits = 8;
        }
    }

    // The indices in a state are entries of the table itself, so none passes its end.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint State(uint index) =>
        Unsafe.Add(ref MemoryMarshal.GetReference(BlockTables.MqStates), (nint)(index & 0x7F));
}
