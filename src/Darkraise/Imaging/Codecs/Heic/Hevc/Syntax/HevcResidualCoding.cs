// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibDecoder/TDecSbac.cpp, source/Lib/TLibCommon/TComTrQuant.cpp, source/Lib/TLibCommon/TComChromaFormat.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

// residual_coding() of 7.3.8.11 after transform_skip_flag, as HM's parseCoeffNxN reads it for a square block without
// the range extensions (no persistent Rice adaptation, no bypass alignment, no single significance context, no RDPCM):
// the last position, the coded sub-block flags, the significance map, the greater-than-one and greater-than-two flags,
// the signs with sign data hiding, and the escapes.
internal static class HevcResidualCoding
{
    private const int GroupLog2 = 2;
    private const int GreaterOneFlags = 8;
    private const int SignHidingDistance = 4;

    // 7.4.9.11 keeps every TransCoeffLevel within 16 bits.
    private const int MinLevel = short.MinValue;
    private const int MaxLevel = short.MaxValue;

    // HM's significanceMapContextSetStart for 4x4, 8x8 and larger blocks, luma then chroma, and the chroma block's
    // offset within the SigFlag contexts (FIRST_SIG_FLAG_CTX_CHROMA).
    private const int ChromaSigOffset = 28;

    // ctxIndMap4x4.
    private static ReadOnlySpan<byte> ContextMap4x4 => [0, 1, 4, 5, 2, 3, 4, 5, 6, 6, 8, 8, 7, 7, 8, 8];

    // The block's raster positions in scan order, sub-block by sub-block (HM's SCAN_GROUPED_4x4 orders), by scanIdx
    // and log2 size 2 to 5.
    private static readonly ushort[][] s_grouped = BuildGrouped();

    // levels receives the block's TransCoeffLevel values in raster order; returns the last significant position.
    internal static (int X, int Y) Read(
        HevcCabacDecoder decoder,
        Span<byte> contexts,
        Span<int> levels,
        int log2Size,
        bool chroma,
        int scanIdx,
        bool signHiding
    )
    {
        int size = 1 << log2Size;
        int count = size * size;
        levels[..count].Clear();

        (int lastX, int lastY) = HevcBinarization.ReadLastSignificantPosition(
            decoder,
            contexts.Slice(HevcContexts.LastX, 30),
            contexts.Slice(HevcContexts.LastY, 30),
            log2Size,
            chroma,
            scanIdx
        );

        ReadOnlySpan<ushort> scan = s_grouped[(scanIdx * 4) + log2Size - 2];
        int groups = size >> GroupLog2;
        ReadOnlySpan<byte> groupScan = HevcScan.Order(scanIdx, groups);

        int blkPosLast = lastX + (lastY << log2Size);
        int scanPosLast = 0;
        while (scanPosLast < count - 1 && scan[scanPosLast] != blkPosLast)
            scanPosLast++;

        Span<byte> groupContexts = contexts.Slice(HevcContexts.SigCoeffGroupFlag + (chroma ? 2 : 0), 2);
        Span<byte> sigContexts = contexts.Slice(HevcContexts.SigFlag + (chroma ? ChromaSigOffset : 0));
        int firstSigContext = log2Size switch
        {
            2 => 0,
            3 => chroma ? 9 : 9 + (scanIdx != HevcScan.DiagonalIndex ? 6 : 0),
            _ => chroma ? 12 : 21,
        };

        Span<bool> groupFlags = stackalloc bool[64];
        groupFlags.Clear();
        Span<int> positions = stackalloc int[16];
        Span<int> absolute = stackalloc int[16];

        int lastSubSet = scanPosLast >> 4;
        int c1 = 1;
        int scanPosSig = scanPosLast;
        for (int subSet = lastSubSet; subSet >= 0; subSet--)
        {
            int subPos = subSet << 4;
            int riceParam = 0;
            int numNonZero = 0;
            int lastNzPosInGroup = -1;
            int firstNzPosInGroup = 16;
            bool escapeDataPresent = false;

            if (scanPosSig == scanPosLast)
            {
                lastNzPosInGroup = scanPosSig;
                firstNzPosInGroup = scanPosSig;
                scanPosSig--;
                positions[numNonZero++] = blkPosLast;
            }

            int groupPos = groupScan[subSet];
            int groupY = groupPos / groups;
            int groupX = groupPos - (groupY * groups);
            if (subSet == lastSubSet || subSet == 0)
            {
                groupFlags[groupPos] = true;
            }
            else
            {
                bool right = groupX < groups - 1 && groupFlags[groupPos + 1];
                bool below = groupY < groups - 1 && groupFlags[groupPos + groups];
                groupFlags[groupPos] = decoder.DecodeBin(ref groupContexts[right || below ? 1 : 0]) != 0;
            }

            int patternSigCtx = 0;
            if (groups > 1)
            {
                int right = groupX < groups - 1 && groupFlags[groupPos + 1] ? 1 : 0;
                int below = groupY < groups - 1 && groupFlags[groupPos + groups] ? 1 : 0;
                patternSigCtx = right + (below << 1);
            }

            for (; scanPosSig >= subPos; scanPosSig--)
            {
                int blkPos = scan[scanPosSig];
                int sig = 0;
                if (groupFlags[groupPos])
                {
                    if (scanPosSig > subPos || subSet == 0 || numNonZero > 0)
                    {
                        int context = SigContext(blkPos, log2Size, patternSigCtx, firstSigContext, chroma);
                        sig = decoder.DecodeBin(ref sigContexts[context]);
                    }
                    else
                    {
                        sig = 1;
                    }
                }

                if (sig != 0)
                {
                    positions[numNonZero++] = blkPos;
                    if (lastNzPosInGroup == -1)
                        lastNzPosInGroup = scanPosSig;
                    firstNzPosInGroup = scanPosSig;
                }
            }

            if (numNonZero == 0)
                continue;

            bool signHidden = lastNzPosInGroup - firstNzPosInGroup >= SignHidingDistance;
            int contextSet = (chroma ? 4 : 0) + (!chroma && subSet > 0 ? 2 : 0) + (c1 == 0 ? 1 : 0);
            c1 = 1;
            Span<byte> oneContexts = contexts.Slice(HevcContexts.OneFlag + (4 * contextSet), 4);
            for (int i = 0; i < numNonZero; i++)
                absolute[i] = 1;

            int greaterOneCount = Math.Min(numNonZero, GreaterOneFlags);
            int firstGreaterTwoIndex = -1;
            for (int idx = 0; idx < greaterOneCount; idx++)
            {
                int bin = decoder.DecodeBin(ref oneContexts[c1]);
                if (bin == 1)
                {
                    c1 = 0;
                    if (firstGreaterTwoIndex == -1)
                        firstGreaterTwoIndex = idx;
                    else
                        escapeDataPresent = true;
                }
                else if (c1 is > 0 and < 3)
                {
                    c1++;
                }

                absolute[idx] = bin + 1;
            }

            if (c1 == 0 && firstGreaterTwoIndex != -1)
            {
                int bin = decoder.DecodeBin(ref contexts[HevcContexts.AbsFlag + contextSet]);
                absolute[firstGreaterTwoIndex] = bin + 2;
                if (bin != 0)
                    escapeDataPresent = true;
            }

            escapeDataPresent |= numNonZero > GreaterOneFlags;

            bool hideSign = signHidden && signHiding;
            int signCount = hideSign ? numNonZero - 1 : numNonZero;
            uint signs = decoder.DecodeBypassBins(signCount) << (32 - signCount);

            if (escapeDataPresent)
            {
                int firstCoeff2 = 1;
                for (int idx = 0; idx < numNonZero; idx++)
                {
                    int baseLevel = idx < GreaterOneFlags ? 2 + firstCoeff2 : 1;
                    if (absolute[idx] == baseLevel)
                    {
                        int remaining = HevcBinarization.ReadCoeffAbsLevelRemaining(decoder, riceParam);
                        absolute[idx] = remaining + baseLevel;
                        if (absolute[idx] > 3 << riceParam)
                            riceParam = Math.Min(riceParam + 1, 4);
                    }

                    if (absolute[idx] >= 2)
                        firstCoeff2 = 0;
                }
            }

            int absSum = 0;
            for (int idx = 0; idx < numNonZero; idx++)
            {
                int value = absolute[idx];
                absSum += value;
                if (idx == numNonZero - 1 && hideSign)
                {
                    if ((absSum & 1) != 0)
                        value = -value;
                }
                else
                {
                    if ((int)signs < 0)
                        value = -value;
                    signs <<= 1;
                }

                if (value is < MinLevel or > MaxLevel)
                    throw new MalformedFileException("An HEVC coefficient level is outside the 16-bit range.");
                levels[positions[idx]] = value;
            }
        }

        return (lastX, lastY);
    }

    // TComTrQuant::getSigCtxInc, relative to the component's first significance context.
    private static int SigContext(int blkPos, int log2Size, int patternSigCtx, int firstSigContext, bool chroma)
    {
        int posY = blkPos >> log2Size;
        int posX = blkPos - (posY << log2Size);
        if (posX + posY == 0)
            return 0;
        if (log2Size == 2)
            return firstSigContext + ContextMap4x4[(4 * posY) + posX];

        int inX = posX & 3;
        int inY = posY & 3;
        int count = patternSigCtx switch
        {
            0 => inX + inY >= 3 ? 0
            : inX + inY >= 1 ? 1
            : 2,
            1 => inY >= 2 ? 0
            : inY >= 1 ? 1
            : 2,
            2 => inX >= 2 ? 0
            : inX >= 1 ? 1
            : 2,
            _ => 2,
        };
        bool notFirstGroup = (posX >> 2) + (posY >> 2) > 0;
        return firstSigContext + (notFirstGroup && !chroma ? 3 : 0) + count;
    }

    private static ushort[][] BuildGrouped()
    {
        var tables = new ushort[12][];
        for (int scanIdx = 0; scanIdx < 3; scanIdx++)
        {
            for (int log2Size = 2; log2Size <= 5; log2Size++)
            {
                int size = 1 << log2Size;
                int groups = size >> GroupLog2;
                ReadOnlySpan<byte> groupScan = HevcScan.Order(scanIdx, groups);
                ReadOnlySpan<byte> inner = HevcScan.Order(scanIdx, 4);
                var table = new ushort[size * size];
                for (int n = 0; n < table.Length; n++)
                {
                    int group = groupScan[n >> 4];
                    int inside = inner[n & 15];
                    int x = ((group % groups) << 2) + (inside & 3);
                    int y = ((group / groups) << 2) + (inside >> 2);
                    table[n] = (ushort)((y << log2Size) + x);
                }

                tables[(scanIdx * 4) + log2Size - 2] = table;
            }
        }

        return tables;
    }
}
