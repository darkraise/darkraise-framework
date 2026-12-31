// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/t1.c, src/lib/openjp2/t1.h, src/lib/openjp2/mqc.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// A terminated run of a block's data. Length may be 0. Passes: the coding passes it holds, at least 1.
internal readonly record struct BlockSegment(int Length, int Passes);

// The embedded block coder of ITU-T T.800 Annex D: MQ and bypass decoding of one code-block. Ported from mqc.c and t1.c.
// One decode owns an instance and reuses it for all its blocks; it holds the flags of the largest block it met.
internal sealed unsafe class BlockDecoder
{
    private const int MaxSide = 1024;
    private const int MaxBitPlanes = 30;

    // A flag word holds a column of four samples and the significance around it, as t1.h lays it out: bits 0 to 17 are
    // six rows of three significances, the column in their middle; bits 18, 19, 22, 25, 28 and 31 are the signs of the
    // sample above the column, of its four samples and of the one below. A bit named here is the first sample's; the next
    // samples' are 3, 6 and 9 bits higher.
    private const uint Neighbours = 0x1EF;
    private const uint Significant = 1u << 4;
    private const uint Refined = 1u << 20;
    private const uint Visited = 1u << 21;
    private const uint VisitedColumn = Visited | (Visited << 3) | (Visited << 6) | (Visited << 9);

    // A row of border words above and below the block and one word beside each row, so that no neighbour lies outside.
    private uint[] _flags = [];

    // data: the block's segments one after another from index 0, followed by two bytes the decoder may overwrite and
    // restores. bitPlanes: the block's magnitude bit-planes, the zero ones of the packet header taken off; roiShift:
    // the planes a region of interest adds to them. Their sum is 0 to 30, and the selective bypass starts in the fifth
    // plane from the top of it (ITU-T T.800 D.6); OpenJPEG counts the four from bitPlanes, which leaves files with both
    // as noise. width, height: 1 to 1,024, at most 4,096 samples.
    // coefficients: width * height values, row by row, cleared by this call; each is the signed magnitude in half units
    // (twice the quantiser index, plus one at the last decoded bit-plane's midpoint), as t1->data holds it.
    // Never throws for damaged data: a segment's surplus bits read as ones, and passes past bit-plane 0 are not read, nor
    // those a bypass segment holds beyond its two. Segments longer than data are the caller's error, an
    // ArgumentOutOfRangeException.
    internal void Decode(
        Span<byte> data,
        ReadOnlySpan<BlockSegment> segments,
        int bitPlanes,
        int roiShift,
        BandOrientation orientation,
        BlockStyle style,
        int width,
        int height,
        Span<int> coefficients
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MaxSide);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MaxSide);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bitPlanes + roiShift, MaxBitPlanes);
        coefficients = coefficients[..(width * height)];
        coefficients.Clear();
        PrepareFlags(width, height);

        uint* contexts = stackalloc uint[BlockTables.ContextCount];
        ResetContexts(contexts);
        bool causal = (style & BlockStyle.VerticallyCausal) != 0;
        int plane = bitPlanes + roiShift;
        int bypassFrom = plane - 4;
        Pass pass = Pass.Cleanup;
        fixed (byte* start = data)
        fixed (int* values = coefficients)
        fixed (uint* flags = _flags)
        fixed (byte* zeroCoding = BlockTables.ZeroCoding.Slice((int)orientation << 9, 512))
        {
            var block = new Block(values, flags + width + 3, contexts, zeroCoding, width, height);
            int offset = 0;
            foreach (BlockSegment segment in segments)
            {
                if (segment.Length < 0 || segment.Length > data.Length - 2 - offset)
                    throw new ArgumentOutOfRangeException(nameof(segments));
                bool raw = pass != Pass.Cleanup && plane <= bypassFrom && (style & BlockStyle.SelectiveBypass) != 0;
                byte* end = start + offset + segment.Length;
                ushort following = Unsafe.ReadUnaligned<ushort>(end);
                Unsafe.WriteUnaligned<ushort>(end, 0xFFFF);
                MqDecoder decoder = raw ? MqDecoder.StartRaw(start + offset) : MqDecoder.StartArithmetic(start + offset);

                for (int i = 0; i < segment.Passes && plane >= 1; i++)
                {
                    // Arithmetic decoding from where raw bits ended would read past the marker.
                    if (raw && pass == Pass.Cleanup)
                        break;
                    if (pass == Pass.Significance)
                        DecodeSignificance(in block, ref decoder, plane, raw, causal);
                    else if (pass == Pass.Refinement)
                        DecodeRefinement(in block, ref decoder, plane, raw);
                    else
                        DecodeCleanup(in block, ref decoder, plane, causal, (style & BlockStyle.SegmentationSymbols) != 0);

                    if (!raw && (style & BlockStyle.ResetContexts) != 0)
                        ResetContexts(contexts);
                    if (pass == Pass.Cleanup)
                    {
                        pass = Pass.Significance;
                        plane--;
                    }
                    else
                        pass++;
                }

                Unsafe.WriteUnaligned(end, following);
                offset += segment.Length;
            }
        }
    }

    private static void ResetContexts(uint* contexts)
    {
        ReadOnlySpan<uint> states = BlockTables.MqStates;
        new Span<uint>(contexts, BlockTables.ContextCount).Fill(states[0]);
        contexts[0] = states[BlockTables.StartZeroCoding];
        contexts[BlockTables.ContextRunLength] = states[BlockTables.StartRunLength];
        contexts[BlockTables.ContextUniform] = states[BlockTables.StartUniform];
    }

    private void PrepareFlags(int width, int height)
    {
        int stride = width + 2;
        int stripes = (height + 3) / 4;
        int length = stride * (stripes + 2);
        if (_flags.Length < length)
            _flags = new uint[length];
        Span<uint> flags = _flags.AsSpan(0, length);
        flags.Clear();
        flags.Slice(stripes * stride, stride).Fill(MissingRows(height - (stripes - 1) * 4));
    }

    // The rows a stripe of fewer than four lacks are held as visited, so that every pass steps over them.
    private static uint MissingRows(int rows) => rows >= 4 ? 0 : VisitedColumn & ~((1u << (21 + 3 * rows)) - 1);

    private static void DecodeSignificance(in Block block, ref MqDecoder decoder, int plane, bool raw, bool causal)
    {
        if (raw && causal)
            DecodeSignificance<Yes, Yes>(in block, ref decoder, plane);
        else if (raw)
            DecodeSignificance<Yes, No>(in block, ref decoder, plane);
        else if (causal)
            DecodeSignificance<No, Yes>(in block, ref decoder, plane);
        else
            DecodeSignificance<No, No>(in block, ref decoder, plane);
    }

    private static void DecodeRefinement(in Block block, ref MqDecoder decoder, int plane, bool raw)
    {
        if (raw)
            DecodeRefinement<Yes>(in block, ref decoder, plane);
        else
            DecodeRefinement<No>(in block, ref decoder, plane);
    }

    private static void DecodeCleanup(in Block block, ref MqDecoder decoder, int plane, bool causal, bool segmentationSymbols)
    {
        if (causal)
            DecodeCleanup<Yes>(in block, ref decoder, plane);
        else
            DecodeCleanup<No>(in block, ref decoder, plane);
        // OpenJPEG reads the segmentation symbol and does not check it.
        for (int i = 0; segmentationSymbols && i < 4; i++)
            decoder.Decode(block.Contexts + BlockTables.ContextUniform);
    }

    // The passes are not inlined: in a caller they exhaust the compiler's inlining budget, and the decoder's calls stay in
    // their loops.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DecodeSignificance<TRaw, TCausal>(in Block block, ref MqDecoder decoder, int plane)
        where TRaw : struct, IFlag
        where TCausal : struct, IFlag
    {
        MqDecoder mq = decoder;
        int width = block.Width;
        int stride = width + 2;
        int magnitude = (1 << plane) | (1 << plane >> 1);
        int* values = block.Coefficients;
        uint* column = block.Flags;
        uint* contexts = block.Contexts;
        byte* zeroCoding = block.ZeroCoding;
        for (int row = 0; row < block.Height; row += 4, values += 3 * width, column += 2)
        {
            for (int x = 0; x < width; x++, values++, column++)
            {
                uint flags = *column;
                if (flags == 0)
                    continue;
                Significance<TRaw, TCausal>(ref mq, ref flags, column, values, 0, stride, magnitude, contexts, zeroCoding);
                Significance<TRaw, TCausal>(
                    ref mq,
                    ref flags,
                    column,
                    values + width,
                    3,
                    stride,
                    magnitude,
                    contexts,
                    zeroCoding
                );
                Significance<TRaw, TCausal>(
                    ref mq,
                    ref flags,
                    column,
                    values + 2 * width,
                    6,
                    stride,
                    magnitude,
                    contexts,
                    zeroCoding
                );
                Significance<TRaw, TCausal>(
                    ref mq,
                    ref flags,
                    column,
                    values + 3 * width,
                    9,
                    stride,
                    magnitude,
                    contexts,
                    zeroCoding
                );
                *column = flags;
            }
        }
        decoder = mq;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DecodeRefinement<TRaw>(in Block block, ref MqDecoder decoder, int plane)
        where TRaw : struct, IFlag
    {
        MqDecoder mq = decoder;
        int width = block.Width;
        int half = 1 << plane >> 1;
        int* values = block.Coefficients;
        uint* column = block.Flags;
        uint* contexts = block.Contexts;
        for (int row = 0; row < block.Height; row += 4, values += 3 * width, column += 2)
        {
            for (int x = 0; x < width; x++, values++, column++)
            {
                uint flags = *column;
                if (flags == 0)
                    continue;
                Refinement<TRaw>(ref mq, ref flags, values, 0, half, contexts);
                Refinement<TRaw>(ref mq, ref flags, values + width, 3, half, contexts);
                Refinement<TRaw>(ref mq, ref flags, values + 2 * width, 6, half, contexts);
                Refinement<TRaw>(ref mq, ref flags, values + 3 * width, 9, half, contexts);
                *column = flags;
            }
        }
        decoder = mq;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DecodeCleanup<TCausal>(in Block block, ref MqDecoder decoder, int plane)
        where TCausal : struct, IFlag
    {
        MqDecoder mq = decoder;
        int width = block.Width;
        int stride = width + 2;
        int magnitude = (1 << plane) | (1 << plane >> 1);
        int* values = block.Coefficients;
        uint* column = block.Flags;
        uint* contexts = block.Contexts;
        byte* zeroCoding = block.ZeroCoding;
        for (int row = 0; row < block.Height; row += 4, values += 3 * width, column += 2)
        {
            uint missing = MissingRows(block.Height - row);
            for (int x = 0; x < width; x++, values++, column++)
            {
                uint flags = *column;
                uint next = 0;
                if (flags == 0)
                {
                    if (mq.Decode(contexts + BlockTables.ContextRunLength) == 0)
                        continue;
                    uint first = mq.Decode(contexts + BlockTables.ContextUniform) << 1;
                    first |= mq.Decode(contexts + BlockTables.ContextUniform);
                    Sign<No, TCausal>(
                        ref mq,
                        ref flags,
                        column,
                        values + first * width,
                        (int)first * 3,
                        stride,
                        magnitude,
                        contexts
                    );
                    next = first + 1;
                }
                if (next == 0)
                    Cleanup<TCausal>(ref mq, ref flags, column, values, 0, stride, magnitude, contexts, zeroCoding);
                if (next <= 1)
                    Cleanup<TCausal>(ref mq, ref flags, column, values + width, 3, stride, magnitude, contexts, zeroCoding);
                if (next <= 2)
                    Cleanup<TCausal>(ref mq, ref flags, column, values + 2 * width, 6, stride, magnitude, contexts, zeroCoding);
                if (next <= 3)
                    Cleanup<TCausal>(ref mq, ref flags, column, values + 3 * width, 9, stride, magnitude, contexts, zeroCoding);
                *column = (flags & ~VisitedColumn) | missing;
            }
        }
        decoder = mq;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Significance<TRaw, TCausal>(
        ref MqDecoder mq,
        ref uint flags,
        uint* column,
        int* value,
        int shift,
        int stride,
        int magnitude,
        uint* contexts,
        byte* zeroCoding
    )
        where TRaw : struct, IFlag
        where TCausal : struct, IFlag
    {
        if ((flags & ((Significant | Visited) << shift)) != 0 || (flags & (Neighbours << shift)) == 0)
            return;
        uint significant = TRaw.Value ? mq.ReadRawBit() : mq.Decode(contexts + zeroCoding[(flags >> shift) & Neighbours]);
        if (significant != 0)
            Sign<TRaw, TCausal>(ref mq, ref flags, column, value, shift, stride, magnitude, contexts);
        flags |= Visited << shift;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Refinement<TRaw>(ref MqDecoder mq, ref uint flags, int* value, int shift, int half, uint* contexts)
        where TRaw : struct, IFlag
    {
        if ((flags & ((Significant | Visited) << shift)) != Significant << shift)
            return;
        uint bit;
        if (TRaw.Value)
            bit = mq.ReadRawBit();
        else
        {
            uint sample = flags >> shift;
            int context =
                (sample & Refined) != 0 ? 16
                : (sample & Neighbours) != 0 ? 15
                : 14;
            bit = mq.Decode(contexts + context);
        }
        // Half a step away from zero for a one, towards it for a zero.
        int old = *value;
        int towards = ((int)bit - 1) ^ (old >> 31);
        *value = old + ((half ^ towards) - towards);
        flags |= Refined << shift;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Cleanup<TCausal>(
        ref MqDecoder mq,
        ref uint flags,
        uint* column,
        int* value,
        int shift,
        int stride,
        int magnitude,
        uint* contexts,
        byte* zeroCoding
    )
        where TCausal : struct, IFlag
    {
        if (
            (flags & ((Significant | Visited) << shift)) == 0
            && mq.Decode(contexts + zeroCoding[(flags >> shift) & Neighbours]) != 0
        )
            Sign<No, TCausal>(ref mq, ref flags, column, value, shift, stride, magnitude, contexts);
    }

    // Reads the sign of a sample that becomes significant, stores its value and tells its neighbours.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Sign<TRaw, TCausal>(
        ref MqDecoder mq,
        ref uint flags,
        uint* column,
        int* value,
        int shift,
        int stride,
        int magnitude,
        uint* contexts
    )
        where TRaw : struct, IFlag
        where TCausal : struct, IFlag
    {
        uint negative;
        if (TRaw.Value)
            negative = mq.ReadRawBit();
        else
        {
            uint index = SignIndex(flags, column[-1], column[1], shift);
            negative = mq.Decode(contexts + Entry(BlockTables.SignCoding, index)) ^ Entry(BlockTables.SignFlip, index);
        }
        *value = negative != 0 ? -magnitude : magnitude;

        column[-1] |= (1u << 5) << shift;
        flags |= ((negative << 19) | Significant) << shift;
        column[1] |= (1u << 3) << shift;
        if (shift == 0 && !TCausal.Value)
        {
            uint* north = column - stride;
            *north |= (negative << 31) | (1u << 16);
            north[-1] |= 1u << 17;
            north[1] |= 1u << 15;
        }
        if (shift == 9)
        {
            uint* south = column + stride;
            *south |= (negative << 18) | (1u << 1);
            south[-1] |= 1u << 2;
            south[1] |= 1u;
        }
    }

    // The index of SignCoding and SignFlip: bits 1, 3, 5 and 7 the significances of the samples above, left, right and
    // below, bits 4, 0, 2 and 6 their signs.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint SignIndex(uint flags, uint left, uint right, int shift)
    {
        uint index = (flags >> shift) & 0xAA;
        index |= (left >> (19 + shift)) & 1;
        index |= (right >> (17 + shift)) & 4;
        index |= (shift == 0 ? flags >> 14 : flags >> (12 + shift)) & 16;
        index |= (flags >> (16 + shift)) & 64;
        return index;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Entry(ReadOnlySpan<byte> table, uint index) => Unsafe.Add(ref MemoryMarshal.GetReference(table), index);

    private enum Pass
    {
        Significance,
        Refinement,
        Cleanup,
    }

    // Type arguments, so that each pass is compiled once for every combination.
    private interface IFlag
    {
        static abstract bool Value { get; }
    }

    private readonly struct Yes : IFlag
    {
        public static bool Value => true;
    }

    private readonly struct No : IFlag
    {
        public static bool Value => false;
    }

    // Flags: the word of the block's first column. ZeroCoding: the band orientation's 512 entries.
    private readonly struct Block(int* coefficients, uint* flags, uint* contexts, byte* zeroCoding, int width, int height)
    {
        internal readonly int* Coefficients = coefficients;
        internal readonly uint* Flags = flags;
        internal readonly uint* Contexts = contexts;
        internal readonly byte* ZeroCoding = zeroCoding;
        internal readonly int Width = width;
        internal readonly int Height = height;
    }
}
