// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/ht_dec.c, src/lib/openjp2/t1_ht_luts.h
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The high throughput block coder of ITU-T T.814: the cleanup, significance propagation and magnitude refinement
// segments of one code-block. Ported from ht_dec.c and t1_ht_luts.h. One decode owns an instance.
internal sealed class HighThroughputBlockDecoder
{
    private const int MaxSamples = 4096;
    private const int MaxBandBitPlanes = 30;

    // The most samples (5 by 819) and quads of a block of MaxSamples, 1,024 a side, padded to whole pairs of quads.
    private const int MaxPaddedSamples = 6560;
    private const int MaxRowQuads = 512;

    // The most bits a pair of quads takes from the codeword stream: two codewords of 7, two u values of 8.
    private const int MaxPairBits = 30;

    // The quads of the row at hand: the table entry of each, its u value plus one from bit 16.
    private readonly uint[] _quads = new uint[MaxRowQuads];

    // For each quad of the row above, and one after them: the longest magnitude, in bits, of the bottom samples next to
    // the edge this quad shares with the one before it, with bit 7 set when one of the two is significant.
    private readonly byte[] _line = new byte[MaxRowQuads + 2];

    private readonly byte[] _codewordBits = new byte[HighThroughputBits.BufferLength(MaxPaddedSamples / 8 * MaxPairBits)];
    private readonly byte[] _magnitudeBits = new byte[HighThroughputBits.BufferLength(MaxSamples * (MaxBandBitPlanes + 1))];
    private readonly int[] _samples = new int[MaxPaddedSamples];
    private HighThroughputRefinement? _refinement;

    // Arguments as BlockDecoder.Decode, except: the segments are sets of two (ITU-T T.814 B.1 to B.3), the first of a set
    // with the cleanup pass, the second with the significance propagation pass and, with two passes, magnitude refinement;
    // bandBitPlanes is the band's Mb, without roiShift; and of style only VerticallyCausal counts. The very first segment
    // also counts the placeholder passes before the cleanup pass, a multiple of three without a bit, each three of them one
    // more zero bit-plane; of length 0 it holds nothing else. A set holds the whole block with one more bit-plane than the
    // set before it: the last with a byte is decoded, and the others are not looked at. A second segment of length 0, or
    // one bit-plane, leaves the refinement out.
    // False when that set or the data are not valid; coefficients are then zero, and the caller warns
    // Jpeg2000Warnings.Damaged.
    // OpenJPEG refuses blocks with a region of interest or placeholder passes, and takes the passes of a second set for
    // refinement.
    internal bool TryDecode(
        Span<byte> data,
        ReadOnlySpan<BlockSegment> segments,
        int bitPlanes,
        int roiShift,
        int bandBitPlanes,
        BlockStyle style,
        int width,
        int height,
        Span<int> coefficients
    )
    {
        coefficients = coefficients[..(width * height)];
        coefficients.Clear();
        if (bandBitPlanes == 0 || segments.IsEmpty)
            return true;

        (int skipped, int before) = Math.DivRem(segments[0].Passes - 1, 3);
        int last = segments.Length - 1;
        while (last > 0 && segments[last].Length == 0)
            last--;
        int sets = last / 2;
        foreach (BlockSegment segment in segments[..(2 * sets)])
        {
            if ((uint)segment.Length > (uint)data.Length)
                return false;
            data = data[segment.Length..];
        }
        segments = segments[(2 * sets)..];
        skipped += sets;

        int cleanupLength = segments[0].Length;
        int refinementLength = segments.Length > 1 ? segments[1].Length : 0;
        if (cleanupLength == 0 && refinementLength == 0)
            return true;
        int passes = refinementLength == 0 ? 1 : 1 + segments[1].Passes;
        bandBitPlanes += roiShift;
        bitPlanes += roiShift - skipped;
        int zeroPlanes = bandBitPlanes + 1 - bitPlanes;
        if (before != 0 || passes > 3)
            return false;
        if (bandBitPlanes > MaxBandBitPlanes || zeroPlanes < 0 || zeroPlanes > bandBitPlanes)
            return false;
        if (cleanupLength < 2 || refinementLength < 0 || cleanupLength > data.Length - refinementLength)
            return false;

        ReadOnlySpan<byte> cleanup = data[..cleanupLength];
        int suffixLength = (cleanup[^1] << 4) + (cleanup[^2] & 0xf);
        if (suffixLength is < 2 or > 4079 || suffixLength > cleanupLength)
            return false;

        HighThroughputRefinement? refinement = null;
        if (passes > 1 && bitPlanes > 1)
        {
            refinement = _refinement ??= new HighThroughputRefinement();
            refinement.Begin(width, height);
        }
        int stride = (width + 3) & ~3;
        if (!DecodeCleanup(cleanup, suffixLength, bitPlanes, zeroPlanes + 1, width, height, refinement))
            return false;
        refinement?.Decode(
            data.Slice(cleanupLength, refinementLength),
            passes > 2,
            (style & BlockStyle.VerticallyCausal) != 0,
            bitPlanes,
            _samples,
            stride
        );
        for (int y = 0; y < height; y++)
            _samples.AsSpan(y * stride, width).CopyTo(coefficients[(y * width)..]);
        return true;
    }

    // The cleanup segment holds the magnitude and sign bits from its start and, in its last suffixLength bytes, the
    // events from their start and the codewords from their end.
    private bool DecodeCleanup(
        ReadOnlySpan<byte> cleanup,
        int suffixLength,
        int bitPlanes,
        int maxLength,
        int width,
        int height,
        HighThroughputRefinement? refinement
    )
    {
        int prefixLength = cleanup.Length - suffixLength;
        ReadOnlySpan<byte> events = cleanup[prefixLength..^1];
        if (!HighThroughputEventDecoder.IsValid(events))
            return false;
        var eventDecoder = new HighThroughputEventDecoder(events);

        int pairs = (width + 3) >> 2;
        int rows = (height + 1) >> 1;
        Span<byte> codewordBits = _codewordBits.AsSpan(0, HighThroughputBits.BufferLength(pairs * rows * MaxPairBits));
        // The low half of the byte before the last belongs to the length of the suffix.
        int start = cleanup[^2];
        HighThroughputBits.CopyBackward(
            cleanup[prefixLength..^2],
            (ulong)start >> 4,
            (start & 0x70) == 0x70 ? 3 : 4,
            (start | 0xf) > 0x8f,
            codewordBits
        );
        Span<byte> magnitudeBits = _magnitudeBits.AsSpan(0, HighThroughputBits.BufferLength(width * height * maxLength));
        HighThroughputBits.CopyForward(cleanup[..prefixLength], 0xff, magnitudeBits);

        Span<uint> quads = _quads.AsSpan(0, pairs * 2);
        Span<byte> line = _line.AsSpan(0, (pairs * 2) + 1);
        int stride = pairs * 4;
        int count = (width + 1) >> 1;
        line.Clear();
        int codewordPosition = 0;
        int magnitudePosition = 0;
        for (int y = 0; y < height; y += 2)
        {
            codewordPosition =
                y == 0
                    ? DecodeFirstQuads(codewordBits, codewordPosition, ref eventDecoder, count, quads)
                    : DecodeQuads(codewordBits, codewordPosition, ref eventDecoder, count, line, quads);
            if (!AreInside(quads, width, height - y) || !AddLengths(line, (uint)maxLength, quads))
                return false;
            refinement?.AddQuads(y, quads);
            magnitudePosition = DecodeSamples(
                magnitudeBits,
                magnitudePosition,
                quads,
                bitPlanes - 1,
                line,
                _samples.AsSpan(y * stride, 2 * stride)
            );
        }
        return true;
    }

    // Whether no quad has a significant sample to the right of the block, or below it when height, the rows left, is 1.
    private static bool AreInside(ReadOnlySpan<uint> quads, int width, int height)
    {
        uint outside = 0;
        if (height == 1)
        {
            foreach (uint quad in quads)
                outside |= quad & 0xa0;
        }
        if ((width & 1) != 0)
            outside |= quads[width >> 1] & 0xc0;
        return outside == 0;
    }

    // The quads of the first row; returns the position after the bits read. count: the quads of the block; one after an
    // odd count is set to an empty quad.
    private static int DecodeFirstQuads(
        ReadOnlySpan<byte> bits,
        int position,
        ref HighThroughputEventDecoder events,
        int count,
        Span<uint> quads
    )
    {
        ReadOnlySpan<ushort> table = HighThroughputTables.FirstRowQuads;
        uint context = 0;
        for (int i = 0; i + 1 < quads.Length; i += 2)
        {
            ulong window = HighThroughputBits.Peek(bits, position);
            uint first = table[(int)((context << 7) | ((uint)window & 0x7f))];
            if (context == 0 && !events.Next())
                first = 0;
            Skip(ref window, ref position, first & 7);
            context = ((first >> 4) & 1) | ((first >> 5) & 7);

            uint second = 0;
            if (i + 1 < count)
            {
                second = table[(int)((context << 7) | ((uint)window & 0x7f))];
                if (context == 0 && !events.Next())
                    second = 0;
                Skip(ref window, ref position, second & 7);
                context = ((second >> 4) & 1) | ((second >> 5) & 7);
            }

            // Two u values: an event tells whether both are over 2, and if not, a first one over 2 leaves one bit for
            // the second.
            uint least = 1;
            bool paired = (first & second & 8) != 0;
            if (paired && events.Next())
            {
                least = 3;
                paired = false;
            }
            DecodeLengths(window, ref position, first, second, least, paired, out quads[i], out quads[i + 1]);
        }
        return position;
    }

    // The quads of any other row, whose contexts take the row above from line as well.
    private static int DecodeQuads(
        ReadOnlySpan<byte> bits,
        int position,
        ref HighThroughputEventDecoder events,
        int count,
        ReadOnlySpan<byte> line,
        Span<uint> quads
    )
    {
        ReadOnlySpan<ushort> table = HighThroughputTables.OtherRowQuads;
        uint context = 0;
        for (int i = 0; i + 1 < quads.Length; i += 2)
        {
            ulong window = HighThroughputBits.Peek(bits, position);
            context |= ((uint)line[i] >> 7) | (((uint)line[i + 1] >> 5) & 4);
            uint first = table[(int)((context << 7) | ((uint)window & 0x7f))];
            if (context == 0 && !events.Next())
                first = 0;
            Skip(ref window, ref position, first & 7);
            context = ((first >> 5) & 2) | ((first >> 6) & 2);

            uint second = 0;
            if (i + 1 < count)
            {
                context |= ((uint)line[i + 1] >> 7) | (((uint)line[i + 2] >> 5) & 4);
                second = table[(int)((context << 7) | ((uint)window & 0x7f))];
                if (context == 0 && !events.Next())
                    second = 0;
                Skip(ref window, ref position, second & 7);
                context = ((second >> 5) & 2) | ((second >> 6) & 2);
            }
            DecodeLengths(window, ref position, first, second, 1, false, out quads[i], out quads[i + 1]);
        }
        return position;
    }

    // Puts the u values of a pair of quads, 0 for one that codes none, plus least above their entries; least is over 1 only
    // when both code one. shortSecond: a first prefix of three bits leaves the second value one bit.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void DecodeLengths(
        ulong window,
        ref int position,
        uint first,
        uint second,
        uint least,
        bool shortSecond,
        out uint firstQuad,
        out uint secondQuad
    )
    {
        ReadOnlySpan<byte> prefixes = HighThroughputTables.ValuePrefixes;
        uint firstPrefix = prefixes[(int)((first & 8) | ((uint)window & 7))];
        Skip(ref window, ref position, firstPrefix & 3);
        uint secondPrefix =
            shortSecond && (firstPrefix & 3) == 3
                ? 1 | ((((uint)window & 1) + 1) << 5)
                : prefixes[(int)((second & 8) | ((uint)window & 7))];
        Skip(ref window, ref position, secondPrefix & 3);

        uint suffix = (firstPrefix >> 2) & 7;
        firstQuad = first | ((least + (firstPrefix >> 5) + ((uint)window & ((1u << (int)suffix) - 1))) << 16);
        Skip(ref window, ref position, suffix);
        suffix = (secondPrefix >> 2) & 7;
        secondQuad = second | ((least + (secondPrefix >> 5) + ((uint)window & ((1u << (int)suffix) - 1))) << 16);
        position += (int)suffix;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Skip(ref ulong window, ref int position, uint count)
    {
        window >>= (int)count;
        position += (int)count;
    }

    // Adds to the length of each quad with more than one significant sample what the longest magnitude above it makes
    // known. False when a sample would then take more than maxLength bits.
    private static bool AddLengths(ReadOnlySpan<byte> line, uint maxLength, Span<uint> quads)
    {
        uint longest = 0;
        uint left = line[0];
        for (int i = 0; i < quads.Length; i++)
        {
            uint quad = quads[i];
            uint right = line[i + 1];
            uint pattern = quad & 0xf0;
            if ((pattern & (pattern - 1)) != 0)
            {
                uint above = Math.Max(left & 0x7f, right & 0x7f);
                quad += (above > 2 ? above - 2 : 0) << 16;
                quads[i] = quad;
            }
            left = right;
            longest = Math.Max(longest, quad >> 16);
        }
        return longest <= maxLength;
    }

    // The samples of a row of quads, two rows of the block; line becomes that of this row. Returns the position after
    // the bits read.
    private static int DecodeSamples(
        ReadOnlySpan<byte> bits,
        int position,
        ReadOnlySpan<uint> quads,
        int shift,
        Span<byte> line,
        Span<int> samples
    )
    {
        Span<int> bottom = samples[(samples.Length >> 1)..];
        Span<int> top = samples[..bottom.Length];
        uint state = 0;
        int x = 0;
        for (int i = 0; i < quads.Length; i++, x += 2)
        {
            uint quad = quads[i];
            uint leftState = state;
            state = 0;
            int topLeft = 0;
            int topRight = 0;
            int bottomLeft = 0;
            int bottomRight = 0;
            if ((quad & 0xf0) != 0)
            {
                int length = (int)(quad >> 16);
                if ((quad & 0x10) != 0)
                {
                    uint window = (uint)HighThroughputBits.Peek(bits, position);
                    topLeft = Coefficient(window, Magnitude(window, quad >> 8, length), shift);
                    position += length - (int)((quad >> 12) & 1);
                }
                if ((quad & 0x20) != 0)
                {
                    uint window = (uint)HighThroughputBits.Peek(bits, position);
                    uint magnitude = Magnitude(window, quad >> 9, length);
                    bottomLeft = Coefficient(window, magnitude, shift);
                    position += length - (int)((quad >> 13) & 1);
                    leftState = Math.Max(leftState, State(magnitude));
                }
                if ((quad & 0x40) != 0)
                {
                    uint window = (uint)HighThroughputBits.Peek(bits, position);
                    topRight = Coefficient(window, Magnitude(window, quad >> 10, length), shift);
                    position += length - (int)((quad >> 14) & 1);
                }
                if ((quad & 0x80) != 0)
                {
                    uint window = (uint)HighThroughputBits.Peek(bits, position);
                    uint magnitude = Magnitude(window, quad >> 11, length);
                    bottomRight = Coefficient(window, magnitude, shift);
                    position += length - (int)((quad >> 15) & 1);
                    state = State(magnitude);
                }
            }
            line[i] = (byte)leftState;
            top[x] = topLeft;
            top[x + 1] = topRight;
            bottom[x] = bottomLeft;
            bottom[x + 1] = bottomRight;
        }
        line[quads.Length] = (byte)state;
        return position;
    }

    // 2m - 1 for a magnitude of m, length bits long. Its lowest bit is the middle of the last bit-plane, in the place of
    // the sign, which is the first bit read. flags: bit 4 set when the top bit is not in the stream but in bit 0.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Magnitude(uint window, uint flags, int length)
    {
        uint top = 1u << (length - 1);
        uint read = ((top << 1) - 1) >> (int)((flags >> 4) & 1);
        return (window & read) | ((0 - (flags & 1)) & top) | 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Coefficient(uint window, uint magnitude, int shift)
    {
        // Damaged data can carry the magnitude into the sign bit, and the C then takes it for the sign.
        uint coded = (window << 31) | ((magnitude + 2) << shift);
        int sign = (int)coded >> 31;
        return ((int)(coded & 0x7fffffff) ^ sign) - sign;
    }

    private static uint State(uint magnitude) => 0x80 | (32 - (uint)BitOperations.LeadingZeroCount(magnitude));
}
