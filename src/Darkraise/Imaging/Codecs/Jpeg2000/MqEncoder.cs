// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/mqc.c, src/lib/openjp2/mqc_inl.h
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The MQ encoder of ITU-T T.800 Annex C and the bit writer of its selective bypass, over one block's buffer. The data
// starts at buffer[1]: the coder looks at the byte before the first one it writes, and buffer[0] has to be 0 for that.
// Whoever codes a pass has made room for it: nothing here checks the buffer's end.
internal unsafe struct MqEncoder
{
    // Any count above 8: no bit was written since StartBypass.
    private const int BypassStart = 16;

    private uint* states;
    private byte* buffer;

    // The byte written last while arithmetic coding, the byte to write next while bypassing and after a flush.
    private int position;

    // The registers A, C and CT of figure C.1.
    private uint interval;
    private uint code;
    private int count;

    public MqEncoder() => position = 1;

    // The bytes finished so far; -1 before the first.
    internal readonly int Length => position - 1;

    // states: BlockTables.MqStates. Both stay pinned while the coder works; it goes on in a buffer that has moved.
    internal void Attach(uint* states, byte* buffer)
    {
        this.states = states;
        this.buffer = buffer;
    }

    // Begins an arithmetic segment at position, the first one or the one after a flush (INITENC).
    internal void Start()
    {
        position--;
        interval = 0x8000;
        code = 0;
        count = buffer[position] == 0xff ? 13 : 12;
    }

    // context: a value of the states, which this replaces with the next one.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Encode(uint bit, uint* context)
    {
        uint state = *context;
        uint probability = state >> 16;
        interval -= probability;
        if (((state >> 14) & 1) == bit)
        {
            if ((interval & 0x8000) != 0)
            {
                code += probability;
                return;
            }
            if (interval < probability)
                interval = probability;
            else
                code += probability;
            *context = states[(state >> 7) & 0x7f];
        }
        else
        {
            if (interval < probability)
                code += probability;
            else
                interval = probability;
            *context = states[state & 0x7f];
        }

        int shift = BitOperations.LeadingZeroCount(interval) - 16;
        interval <<= shift;
        while (shift >= count)
        {
            shift -= count;
            code = WriteByte(buffer + position, code << count);
            position++;
            count = (int)(code >> 28);
            code &= 0xfffffff;
        }
        code <<= shift;
        count -= shift;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void EncodeBypass(uint bit)
    {
        if (count == BypassStart)
            count = 8;
        count--;
        code += bit << count;
        if (count == 0)
        {
            buffer[position] = (byte)code;
            count = buffer[position] == 0xff ? 7 : 8;
            position++;
            code = 0;
        }
    }

    // The symbol 1010 that ends a cleanup pass on request; context: the uniform one.
    internal void EncodeSegmentationSymbol(uint* context)
    {
        for (uint i = 0; i < 4; i++)
            Encode((i & 1) ^ 1, context);
    }

    internal void Flush()
    {
        uint top = code + interval;
        code |= 0xffff;
        if (code >= top)
            code -= 0x8000;
        ShiftOut();
        ShiftOut();
        if (buffer[position] != 0xff)
            position++;
    }

    // The flush of the predictable termination, which lets a decoder see an error in the segment.
    internal void FlushPredictable()
    {
        for (int left = 12 - count; left > 0; left -= count)
            ShiftOut();
        if (buffer[position] != 0xff)
        {
            count = 0;
            ShiftOut();
        }
    }

    // Begins a bypass segment after a flush.
    internal void StartBypass()
    {
        code = 0;
        count = BypassStart;
    }

    // The bytes FlushBypass would add now.
    internal readonly int GetBypassExtraBytes(bool predictable) => HasOpenByte(predictable) ? 1 : 0;

    internal void FlushBypass(bool predictable)
    {
        if (HasOpenByte(predictable))
        {
            for (uint bit = 0; count > 0; bit ^= 1)
                code += bit << --count;
            buffer[position++] = (byte)code;
        }
        else if (count == 7)
        {
            position--;
        }
        else if (count == 8 && !predictable && buffer[position - 1] == 0x7f && buffer[position - 2] == 0xff)
        {
            // A decoder reads ones past the end, and after 0xff the bit it skips: the same bits without these bytes.
            position -= 2;
        }
    }

    // A byte after 0xff holds 7 bits; an empty one is written only for the predictable termination.
    private readonly bool HasOpenByte(bool predictable) =>
        count < 7 || (count == 7 && (predictable || buffer[position - 1] != 0xff));

    private void ShiftOut()
    {
        code = WriteByte(buffer + position, code << count);
        position++;
        count = (int)(code >> 28);
        code &= 0xfffffff;
    }

    // Writes the byte after last, carrying into last (BYTEOUT, figure C.8). Returns C, and CT from bit 28.
    private static uint WriteByte(byte* last, uint code)
    {
        if (*last != 0xff)
        {
            if ((code & 0x8000000) == 0 || ++*last != 0xff)
            {
                last[1] = (byte)(code >> 19);
                return (code & 0x7ffff) | (8u << 28);
            }
            code &= 0x7ffffff;
        }
        last[1] = (byte)(code >> 20);
        return (code & 0xfffff) | (7u << 28);
    }
}
