// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/ht_dec.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The significance propagation and magnitude refinement passes of a high throughput block. They work on stripes of four
// rows; a word stands for eight columns of a stripe, four bits a column with the top row lowest. OpenJPEG runs them
// between the rows of the cleanup pass on two stripes it swaps; here they follow it, over the whole block.
internal sealed class HighThroughputRefinement
{
    private const uint TopRow = 0x11111111;
    private const uint BottomRow = 0x88888888;

    // The most words of a block of 4,096 samples, 1,024 a side, with a spare word a stripe and a spare stripe.
    private const int MaxWords = 514;

    private readonly uint[] _significant = new uint[MaxWords];

    // The samples not significant after the cleanup pass that a significant neighbour makes part of the propagation.
    private readonly uint[] _candidates = new uint[MaxWords];

    private readonly byte[] _propagationBits = new byte[HighThroughputBits.BufferLength(2 * 4096)];
    private readonly byte[] _refinementBits = new byte[HighThroughputBits.BufferLength(4096)];
    private int _width;
    private int _height;
    private int _words;
    private int _stripes;

    internal void Begin(int width, int height)
    {
        _width = width;
        _height = height;
        _words = (width + 7) >> 3;
        _stripes = (height + 3) >> 2;
        _significant.AsSpan(0, (_stripes + 1) * (_words + 1)).Clear();
    }

    // The significant samples of the quads of rows y and y + 1, whose table entries are in the low half of each value.
    internal void AddQuads(int y, ReadOnlySpan<uint> quads)
    {
        Span<uint> row = _significant.AsSpan((y >> 2) * (_words + 1), _words + 1);
        for (int i = 0; i + 1 < quads.Length; i += 2)
        {
            uint first = quads[i];
            uint second = quads[i + 1];
            uint pattern = ((first & 0x30) >> 4) | ((first & 0xc0) >> 2) | ((second & 0x30) << 4) | ((second & 0xc0) << 6);
            row[i >> 2] |= pattern << (((i & 2) << 3) + (y & 2));
        }
    }

    // segment: the propagation bits from its start, the refinement bits from its end. samples: the block after the
    // cleanup pass, signed; planes, at least 2, its magnitude bit-planes.
    internal void Decode(
        ReadOnlySpan<byte> segment,
        bool refineMagnitudes,
        bool causal,
        int planes,
        Span<int> samples,
        int stride
    )
    {
        int count = _width * _height;
        if (refineMagnitudes)
        {
            Span<byte> bits = _refinementBits.AsSpan(0, HighThroughputBits.BufferLength(count));
            HighThroughputBits.CopyBackward(segment, 0, 0, stuffed: true, bits);
            RefineMagnitudes(bits, 1 << (planes - 2), samples, stride);
        }
        Span<byte> propagationBits = _propagationBits.AsSpan(0, HighThroughputBits.BufferLength(2 * count));
        HighThroughputBits.CopyForward(segment, 0, propagationBits);
        FindCandidates(causal);
        Propagate(propagationBits, 3 << (planes - 2), samples, stride);
    }

    private void RefineMagnitudes(ReadOnlySpan<byte> bits, int half, Span<int> samples, int stride)
    {
        int position = 0;
        for (int stripe = 0; stripe < _stripes; stripe++)
        {
            ReadOnlySpan<uint> row = _significant.AsSpan(stripe * (_words + 1), _words);
            for (int i = 0; i < row.Length; i++)
            {
                uint significant = row[i];
                if (significant == 0)
                    continue;
                uint window = (uint)HighThroughputBits.Peek(bits, position);
                position += BitOperations.PopCount(significant);
                int origin = ((stripe << 2) * stride) + (i << 3);
                do
                {
                    int bit = BitOperations.TrailingZeroCount(significant);
                    ref int sample = ref samples[origin + ((bit & 3) * stride) + (bit >> 2)];
                    // The magnitude is an odd multiple of 2 * half: a one puts half on top, a zero takes it away.
                    int sign = (sample >> 31) ^ ((int)(window & 1) - 1);
                    sample += (half ^ sign) - sign;
                    significant &= significant - 1;
                    window >>= 1;
                } while (significant != 0);
            }
        }
    }

    private void FindCandidates(bool causal)
    {
        int rowLength = _words + 1;
        for (int stripe = 0; stripe < _stripes; stripe++)
        {
            ReadOnlySpan<uint> current = _significant.AsSpan(stripe * rowLength, rowLength);
            ReadOnlySpan<uint> below = _significant.AsSpan((stripe + 1) * rowLength, rowLength);
            Span<uint> candidates = _candidates.AsSpan(stripe * rowLength, _words);
            uint previous = 0;
            uint previousBelow = 0;
            for (int i = 0; i < candidates.Length; i++)
            {
                uint near = Widen(previous, current[i], current[i + 1]);
                near |= ((near & ~BottomRow) << 1) | ((near & ~TopRow) >> 1);
                if (!causal)
                    near |= (Widen(previousBelow, below[i], below[i + 1]) & TopRow) << 3;
                candidates[i] = near & ~current[i];
                previous = current[i];
                previousBelow = below[i];
            }
        }
    }

    // A word with the columns to the left and right of each of its samples.
    private static uint Widen(uint left, uint word, uint right) =>
        word | (left >> 28) | (word << 4) | (word >> 4) | (right << 28);

    private void Propagate(ReadOnlySpan<byte> bits, int magnitude, Span<int> samples, int stride)
    {
        // For the sample of each row: the ones below it, and right of it, that follow it in the scan.
        ReadOnlySpan<byte> followers = [0x32, 0x74, 0xe8, 0xc0];
        int rowLength = _words + 1;
        uint lastColumns = uint.MaxValue >> (((_words << 3) - _width) << 2);
        int position = 0;
        for (int stripe = 0; stripe < _stripes; stripe++)
        {
            ReadOnlySpan<uint> current = _significant.AsSpan(stripe * rowLength, rowLength);
            ReadOnlySpan<uint> below = _significant.AsSpan((stripe + 1) * rowLength, rowLength);
            Span<uint> candidates = _candidates.AsSpan(stripe * rowLength, rowLength);
            Span<uint> candidatesBelow = _candidates.AsSpan((stripe + 1) * rowLength, rowLength);
            int rows = Math.Min(4, _height - (stripe << 2));
            uint inside = (0xfu >> (4 - rows)) * TopRow;
            for (int i = 0; i < _words; i++)
            {
                if (i == _words - 1)
                    inside &= lastColumns;
                uint members = candidates[i] & inside;
                uint free = ~current[i] & inside;
                uint found = 0;
                int origin = ((stripe << 2) * stride) + (i << 3);
                for (uint half = 0xffff; half != 0 && members != 0; half <<= 16)
                {
                    uint window = (uint)HighThroughputBits.Peek(bits, position);
                    uint left = members & half;
                    while (left != 0)
                    {
                        uint sample = left & (0 - left);
                        if ((window & 1) != 0)
                        {
                            int bit = BitOperations.TrailingZeroCount(sample);
                            found |= sample;
                            members |= ((uint)followers[bit & 3] << (bit & ~3)) & free;
                        }
                        window >>= 1;
                        position++;
                        left = members & half & ~(sample | (sample - 1));
                    }
                    for (uint signs = found & half; signs != 0; signs &= signs - 1)
                    {
                        int bit = BitOperations.TrailingZeroCount(signs);
                        samples[origin + ((bit & 3) * stride) + (bit >> 2)] = (window & 1) != 0 ? -magnitude : magnitude;
                        window >>= 1;
                        position++;
                    }
                }
                uint right = found >> 28;
                right |= ((right & 0xe) >> 1) | ((right & 7) << 1);
                candidates[i + 1] |= right & ~current[i + 1];

                uint bottom = ((found | current[i]) & BottomRow) >> 3;
                if (i > 0)
                    candidatesBelow[i - 1] |= (bottom << 28) & ~below[i - 1];
                candidatesBelow[i] |= (bottom | (bottom << 4) | (bottom >> 4)) & ~below[i];
                candidatesBelow[i + 1] |= (bottom >> 28) & ~below[i + 1];
            }
        }
    }
}
