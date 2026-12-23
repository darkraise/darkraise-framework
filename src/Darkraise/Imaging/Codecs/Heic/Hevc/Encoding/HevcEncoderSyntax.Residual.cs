// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/strategies/generic/encode_coding_tree-generic.c, src/encode_coding_tree.c, src/context.c, src/cabac.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// residual_coding, 7.3.8.11.
internal static partial class HevcEncoderSyntax
{
    private const int GroupSamples = 16;
    private const int GreaterOneFlags = 8;
    private const int SignHidingDistance = 4;

    // Within HevcContexts' blocks, where the chroma contexts start.
    private const int ChromaLast = 15;
    private const int ChromaGroup = 2;
    private const int ChromaSignificance = 28;
    private const int ChromaGreaterOne = 16;
    private const int ChromaGreaterTwo = 4;

    // The pattern index of a 4x4 block, after the four of the neighbouring groups' flags.
    private const int Block4x4 = 4;

    private static readonly byte[] s_significance = BuildSignificance();

    // residual_coding of one TU with at least one non-zero level. levels holds size * size levels row by row, size being
    // 1 << log2Size, 4 to 32; scan is an index of HevcScan. Sign data hiding is always on.
    internal static void Residual<TSink>(ref TSink sink, scoped ReadOnlySpan<short> levels, int log2Size, bool isLuma, int scan)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        ReadOnlySpan<byte> groupOrder = HevcScan.Order(scan, 1 << (log2Size - 2));
        ReadOnlySpan<byte> order = HevcScan.Order(scan, 4);
        ulong coded = CodedGroups(levels, log2Size);

        int lastGroup = groupOrder.Length - 1;
        while ((coded >> GroupBit(groupOrder[lastGroup], log2Size) & 1) == 0)
            lastGroup--;
        int last = GroupSamples - 1;
        int lastAt = GroupStart(groupOrder[lastGroup], log2Size);
        while (levels[lastAt + Offset(order[last], log2Size)] == 0)
            last--;
        lastAt += Offset(order[last], log2Size);
        LastPosition(ref sink, lastAt & ((1 << log2Size) - 1), lastAt >> log2Size, log2Size, isLuma, scan);

        int significance = HevcContexts.SigFlag + (isLuma ? 0 : ChromaSignificance);
        int set = log2Size switch
        {
            2 => significance,
            3 => significance + (isLuma && scan != HevcScan.DiagonalIndex ? 15 : 9),
            _ => significance + (isLuma ? 21 : 12),
        };
        int groupFlag = HevcContexts.SigCoeffGroupFlag + (isLuma ? 0 : ChromaGroup);
        ulong right = (coded >> 1) & 0x7f7f7f7f7f7f7f7f;
        ulong below = coded >> 8;
        Span<int> magnitudes = stackalloc int[GroupSamples];
        bool hasGreaterOne = false;
        for (int group = lastGroup; group >= 0; group--)
        {
            int bit = GroupBit(groupOrder[group], log2Size);
            int pattern = (int)((right >> bit) & 1) | ((int)((below >> bit) & 1) << 1);
            if (group != lastGroup && group != 0)
            {
                int isCoded = (int)((coded >> bit) & 1);
                sink.Bin(groupFlag + (pattern != 0 ? 1 : 0), isCoded);
                if (isCoded == 0)
                    continue;
            }

            ReadOnlySpan<short> block = levels[GroupStart(groupOrder[group], log2Size)..];
            int patternIndex = log2Size == 2 ? Block4x4 : pattern;
            ReadOnlySpan<byte> increments = s_significance.AsSpan(((scan * 5) + patternIndex) * GroupSamples, GroupSamples);
            int contexts = set + (isLuma && group != 0 ? 3 : 0);
            int count = 0;
            uint signs = 0;
            int highest = 0;
            int lowest = 0;
            int position = GroupSamples - 1;
            if (group == lastGroup)
            {
                int level = block[Offset(order[last], log2Size)];
                magnitudes[0] = Math.Abs(level);
                signs = level < 0 ? 1u : 0u;
                count = 1;
                highest = last;
                lowest = last;
                position = last - 1;
            }

            for (; position >= 0; position--)
            {
                int level = block[Offset(order[position], log2Size)];
                int isSignificant = level != 0 ? 1 : 0;
                if (position > 0)
                    sink.Bin(contexts + increments[position], isSignificant);
                else if (group == 0)
                    sink.Bin(significance, isSignificant);
                else if (count > 0)
                    sink.Bin(contexts + increments[0], isSignificant);

                if (level == 0)
                    continue;
                if (count == 0)
                    highest = position;
                lowest = position;
                magnitudes[count++] = Math.Abs(level);
                signs = (signs << 1) | (level < 0 ? 1u : 0u);
            }

            if (count == 0)
                continue;

            int contextSet = (isLuma && group > 0 ? 2 : 0) + (hasGreaterOne ? 1 : 0);
            hasGreaterOne = GreaterFlags(ref sink, magnitudes[..count], contextSet, isLuma);

            // The sign of the last level of a group is the parity of its magnitudes' sum when the group spans enough.
            int hidden = highest - lowest >= SignHidingDistance ? 1 : 0;
            sink.Bypass(signs >> hidden, count - hidden);

            if (hasGreaterOne || count > GreaterOneFlags)
                Remainders(ref sink, magnitudes[..count]);
        }
    }

    // One bit for each 4x4 group with a level, eight groups a row.
    private static ulong CodedGroups(ReadOnlySpan<short> levels, int log2Size)
    {
        int size = 1 << log2Size;
        ulong coded = 0;
        for (int y = 0; y < size; y += 4)
        {
            ReadOnlySpan<ulong> rows = MemoryMarshal.Cast<short, ulong>(levels.Slice(y * size, 4 * size));
            int groups = size / 4;
            for (int x = 0; x < groups; x++)
            {
                if ((rows[x] | rows[x + groups] | rows[x + (2 * groups)] | rows[x + (3 * groups)]) != 0)
                    coded |= 1ul << ((2 * y) + x);
            }
        }

        return coded;
    }

    // A group's bit, and its first sample, from its raster index among the block's groups.
    private static int GroupBit(int group, int log2Size)
    {
        int log2Groups = log2Size - 2;
        return ((group >> log2Groups) << 3) + (group & ((1 << log2Groups) - 1));
    }

    private static int GroupStart(int group, int log2Size)
    {
        int log2Groups = log2Size - 2;
        return ((group >> log2Groups) << (log2Size + 2)) + ((group & ((1 << log2Groups) - 1)) << 2);
    }

    // A sample of a group, from its raster index in it.
    private static int Offset(int inside, int log2Size) => ((inside >> 2) << log2Size) + (inside & 3);

    // kvz_encode_last_significant_xy.
    private static void LastPosition<TSink>(ref TSink sink, int x, int y, int log2Size, bool isLuma, int scan)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        if (scan == HevcScan.VerticalIndex)
            (x, y) = (y, x);
        int index = log2Size - 2;
        int first = isLuma ? (index * 3) + ((index + 1) >> 2) : ChromaLast;
        int shift = isLuma ? (index + 3) >> 2 : index;
        int prefixX = LastPrefix(x);
        int prefixY = LastPrefix(y);
        LastPrefixBins(ref sink, HevcContexts.LastX + first, shift, prefixX, log2Size);
        LastPrefixBins(ref sink, HevcContexts.LastY + first, shift, prefixY, log2Size);
        if (prefixX > 3)
            sink.Bypass((uint)x, (prefixX - 2) >> 1);
        if (prefixY > 3)
            sink.Bypass((uint)y, (prefixY - 2) >> 1);
    }

    // Two prefixes for each power of two from 2 on, one for each half of the positions up to the next.
    private static int LastPrefix(int position)
    {
        if (position < 4)
            return position;
        int log2 = BitOperations.Log2((uint)position);
        return (2 * log2) + ((position >> (log2 - 1)) & 1);
    }

    private static void LastPrefixBins<TSink>(ref TSink sink, int contexts, int shift, int prefix, int log2Size)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        for (int i = 0; i < prefix; i++)
            sink.Bin(contexts + (i >> shift), 1);
        if (prefix < (2 * log2Size) - 1)
            sink.Bin(contexts + (prefix >> shift), 0);
    }

    // coeff_abs_level_greater1_flag and coeff_abs_level_greater2_flag; whether a flagged magnitude is above 1, which moves
    // the next group to another context set.
    private static bool GreaterFlags<TSink>(ref TSink sink, scoped ReadOnlySpan<int> magnitudes, int contextSet, bool isLuma)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        int contexts = HevcContexts.OneFlag + (isLuma ? 0 : ChromaGreaterOne) + (4 * contextSet);
        int increment = 1;
        int firstGreater = -1;
        for (int i = 0; i < Math.Min(magnitudes.Length, GreaterOneFlags); i++)
        {
            bool isGreater = magnitudes[i] > 1;
            sink.Bin(contexts + increment, isGreater ? 1 : 0);
            if (isGreater)
            {
                increment = 0;
                if (firstGreater < 0)
                    firstGreater = i;
            }
            else if (increment is 1 or 2)
            {
                increment++;
            }
        }

        if (firstGreater < 0)
            return false;
        int greaterTwo = HevcContexts.AbsFlag + (isLuma ? 0 : ChromaGreaterTwo) + contextSet;
        sink.Bin(greaterTwo, magnitudes[firstGreater] > 2 ? 1 : 0);
        return true;
    }

    private static void Remainders<TSink>(ref TSink sink, scoped ReadOnlySpan<int> magnitudes)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        int rice = 0;
        int firstGreater = 1;
        for (int i = 0; i < magnitudes.Length; i++)
        {
            int magnitude = magnitudes[i];
            int flagged = i < GreaterOneFlags ? 2 + firstGreater : 1;
            if (magnitude >= flagged)
            {
                Remainder(ref sink, magnitude - flagged, rice);
                if (magnitude > 3 << rice)
                    rice = Math.Min(rice + 1, 4);
            }

            if (magnitude >= 2)
                firstGreater = 0;
        }
    }

    // coeff_abs_level_remaining, kvz_cabac_write_coeff_remain.
    private static void Remainder<TSink>(ref TSink sink, int value, int rice)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        int prefix = value >> rice;
        int suffix = rice;
        if (prefix >= 3)
        {
            value -= 3 << rice;
            while (value >= 1 << suffix)
                value -= 1 << suffix++;
            prefix = 3 + suffix - rice;
        }

        sink.Bypass((1u << (prefix + 1)) - 2, prefix + 1);
        sink.Bypass((uint)value, suffix);
    }

    // sig_coeff_flag's context within its set, by scan and pattern, for the sixteen positions of a group in scan order.
    private static byte[] BuildSignificance()
    {
        ReadOnlySpan<byte> block4x4 = [0, 1, 4, 5, 2, 3, 4, 5, 6, 6, 8, 8, 7, 7, 8, 8];
        byte[] table = new byte[3 * 5 * GroupSamples];
        for (int scan = 0; scan < 3; scan++)
        {
            ReadOnlySpan<byte> order = HevcScan.Order(scan, 4);
            for (int position = 0; position < GroupSamples; position++)
            {
                int x = order[position] & 3;
                int y = order[position] >> 2;
                Span<byte> column = table.AsSpan((scan * 5 * GroupSamples) + position);
                column[0] = (byte)(
                    x + y == 0 ? 2
                    : x + y < 3 ? 1
                    : 0
                );
                column[GroupSamples] = (byte)(
                    y == 0 ? 2
                    : y == 1 ? 1
                    : 0
                );
                column[2 * GroupSamples] = (byte)(
                    x == 0 ? 2
                    : x == 1 ? 1
                    : 0
                );
                column[3 * GroupSamples] = 2;
                column[Block4x4 * GroupSamples] = block4x4[order[position]];
            }
        }

        return table;
    }
}
