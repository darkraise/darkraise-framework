using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <summary>Decodes numbers that are coded by arithmetic (ITU-T H.264, 9.3).</summary>
internal sealed class H264Arithmetic
{
    internal const int CountOfContexts = 1024;

    // The state above the value that is more likely.
    private readonly byte[] _contexts = new byte[CountOfContexts];

    private readonly H264Bits _bits;
    private int _next;

    // What was read and not used up: 9 bits, and below them as many as _left says.
    private ulong _value;
    private int _left;
    private uint _range;

    internal H264Arithmetic(H264Bits bits) => _bits = bits;

    /// <summary>Sets the contexts for a slice; the table is 0 for intra slices.</summary>
    internal void Reset(int table, int quantizer) => Begin(_contexts, table, quantizer);

    /// <summary>Writes the states with which a slice begins.</summary>
    internal static void Begin(Span<byte> contexts, int table, int quantizer)
    {
        ReadOnlySpan<sbyte> begins = H264Tables.Contexts;
        quantizer = Math.Clamp(quantizer, 0, 51);
        for (int i = 0; i < contexts.Length; i++)
        {
            int at = i * 8 + table * 2,
                state = Math.Clamp((begins[at] * quantizer >> 4) + begins[at + 1], 1, 126);
            contexts[i] = (byte)(state <= 63 ? 63 - state << 1 : (state - 64 << 1) | 1);
        }
    }

    /// <summary>Begins at the place where the bits are.</summary>
    internal void Begin()
    {
        _bits.AlignToByte();
        _next = _bits.Position >> 3;
        _range = 510;
        (_value, _left) = (0, -9);
        Fill();
    }

    /// <summary>Puts the bits behind what was used up, after a value that ends the arithmetic.</summary>
    internal void End() => _bits.MoveTo(_next - (_left >> 3));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int Decode(int context)
    {
        ref byte state = ref _contexts[context];
        int now = state;
        uint low = LowOf(now, _range),
            range = _range - low;
        ulong limit = (ulong)range << _left;
        int value = now & 1,
            shift;
        if (_value < limit)
        {
            state = AfterUsual(now);
            if (range >= 256)
            {
                _range = range;
                return value;
            }

            shift = 1;
            _range = range << 1;
        }
        else
        {
            _value -= limit;
            shift = BitOperations.LeadingZeroCount(low) - 23;
            _range = low << shift;
            state = AfterOther(now);
            value ^= 1;
        }

        _left -= shift;
        if (_left < 0)
            Fill();
        return value;
    }

    /// <summary>The state after the value that was more likely.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte AfterUsual(int state) => (byte)(state < 124 ? state + 2 : state);

    /// <summary>The state after the other value.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static byte AfterOther(int state) =>
        (byte)(H264Tables.NextAfterLow[state >> 1] << 1 | (state < 2 ? state & 1 ^ 1 : state & 1));

    /// <summary>The part of the range that the less likely value has.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint LowOf(int state, uint range) => H264Tables.LowRanges[(state >> 1) * 4 + (int)(range >> 6 & 3)];

    /// <summary>Decodes a bit that is as often 0 as 1.</summary>
    internal int DecodeEven()
    {
        if (--_left < 0)
            Fill();
        ulong limit = (ulong)_range << _left;
        if (_value < limit)
            return 0;
        _value -= limit;
        return 1;
    }

    /// <summary>Tells whether the slice ends, or samples follow as they are.</summary>
    internal bool DecodeEnd()
    {
        _range -= 2;
        ulong limit = (ulong)_range << _left;
        if (_value >= limit)
            return true;
        if (_range < 256)
        {
            _range <<= 1;
            if (--_left < 0)
                Fill();
        }

        return false;
    }

    // The bits that are missing may be up to nine: those of the first value.
    private void Fill()
    {
        // Numbers of damaged slices may end far behind the unit.
        const int Behind = 8;
        if (_next > _bits.Length + Behind)
            throw new MalformedFileException("A slice of H.264 ends early.");
        // Four bytes at once; behind the unit there are zeros.
        _value = _value << 32 | (_next < _bits.Length ? BinaryPrimitives.ReadUInt32BigEndian(_bits.Data[_next..]) : 0);
        _next += 4;
        _left += 32;
    }
}
