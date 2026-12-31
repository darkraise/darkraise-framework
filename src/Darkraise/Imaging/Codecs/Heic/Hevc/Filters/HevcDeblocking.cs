// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/TComLoopFilter.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Filters;

// One luma edge segment's decisions: Decision 0 (not filtered), 1 (normal) or 2 (strong), and for the normal filter
// whether it changes a second sample on each side (dE, dEp and dEq of 8.7.2.5.3).
internal readonly record struct HevcLumaEdge(int Decision, bool FilterP, bool FilterQ);

// The deblocking filter of 8.7.2, as HM's TComLoopFilter runs it: every vertical edge of the picture, then every
// horizontal edge, on the 8x8 luma grid (chroma 4:2:0 on its own 8x8 grid). Every edge of an intra picture has boundary
// strength 2; that of other pictures comes from their motion.
internal static class HevcDeblocking
{
    private const int IntraBs = 2;

    private static ReadOnlySpan<byte> TcTable =>
        [
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            1,
            2,
            2,
            2,
            2,
            3,
            3,
            3,
            3,
            4,
            4,
            4,
            5,
            5,
            6,
            6,
            7,
            8,
            9,
            10,
            11,
            13,
            14,
            16,
            18,
            20,
            22,
            24,
        ];

    private static ReadOnlySpan<byte> BetaTable =>
        [
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            6,
            7,
            8,
            9,
            10,
            11,
            12,
            13,
            14,
            15,
            16,
            17,
            18,
            20,
            22,
            24,
            26,
            28,
            30,
            32,
            34,
            36,
            38,
            40,
            42,
            44,
            46,
            48,
            50,
            52,
            54,
            56,
            58,
            60,
            62,
            64,
        ];

    // Table 8-10 for 4:2:0, qPi from 30 to 43.
    private static ReadOnlySpan<byte> ChromaQpTable => [29, 30, 31, 32, 33, 33, 34, 34, 35, 35, 36, 36, 37, 37];

    // beta of 8.7.2.5.3 for qPL, the mean of the two sides' QpY.
    internal static int Beta(int qp, int betaOffsetDiv2, int bitDepth) =>
        BetaTable[Math.Clamp(qp + (betaOffsetDiv2 << 1), 0, 51)] << (bitDepth - 8);

    // tC of 8.7.2.5.3 (luma) and 8.7.2.5.5 (chroma, bS 2).
    internal static int Tc(int qp, int bs, int tcOffsetDiv2, int bitDepth) =>
        TcTable[Math.Clamp(qp + (2 * (bs - 1)) + (tcOffsetDiv2 << 1), 0, 53)] << (bitDepth - 8);

    // QpC of table 8-10 for 4:2:0; qPi below 0 maps to itself, as HM leaves it.
    internal static int ChromaQp(int qPi) =>
        qPi < 30 ? qPi
        : qPi > 43 ? qPi - 6
        : ChromaQpTable[qPi - 30];

    // One luma edge segment of four lines (xEdgeFilterLuma's decisions, then xPelFilterLuma per line): q0 is the index
    // of the first line's q0, across the step from p0 to q0, along the step from one line to the next. noP and noQ
    // leave a side unchanged (pcm_loop_filter_disabled_flag with pcm_flag, or cu_transquant_bypass_flag).
    internal static HevcLumaEdge FilterLuma(
        Span<ushort> samples,
        int q0,
        int across,
        int along,
        int beta,
        int tc,
        bool noP,
        bool noQ,
        int bitDepth
    )
    {
        int line3 = q0 + (3 * along);
        int dp0 = DeltaP(samples, q0, across);
        int dq0 = DeltaQ(samples, q0, across);
        int dp3 = DeltaP(samples, line3, across);
        int dq3 = DeltaQ(samples, line3, across);
        int d0 = dp0 + dq0;
        int d3 = dp3 + dq3;
        if (d0 + d3 >= beta)
            return default;

        int sideThreshold = (beta + (beta >> 1)) >> 3;
        bool filterP = dp0 + dp3 < sideThreshold;
        bool filterQ = dq0 + dq3 < sideThreshold;
        bool strong =
            UseStrongFiltering(samples, q0, across, 2 * d0, beta, tc)
            && UseStrongFiltering(samples, line3, across, 2 * d3, beta, tc);
        for (int i = 0; i < 4; i++)
            FilterLumaLine(samples, q0 + (i * along), across, tc, strong, noP, noQ, tc * 10, filterP, filterQ, bitDepth);
        return new HevcLumaEdge(strong ? 2 : 1, filterP, filterQ);
    }

    // One chroma edge segment of the given number of lines (xPelFilterChroma per line).
    internal static void FilterChroma(
        Span<ushort> samples,
        int q0,
        int across,
        int along,
        int lines,
        int tc,
        bool noP,
        bool noQ,
        int bitDepth
    )
    {
        int maximum = (1 << bitDepth) - 1;
        for (int i = 0; i < lines; i++)
        {
            int q = q0 + (i * along);
            int m4 = samples[q];
            int m3 = samples[q - across];
            int m5 = samples[q + across];
            int m2 = samples[q - (2 * across)];
            int delta = Math.Clamp(((((m4 - m3) << 2) + m2 - m5 + 4) >> 3), -tc, tc);
            if (!noP)
                samples[q - across] = (ushort)Math.Clamp(m3 + delta, 0, maximum);
            if (!noQ)
                samples[q] = (ushort)Math.Clamp(m4 - delta, 0, maximum);
        }
    }

    // The whole picture, after its last slice segment is decoded (HM's loopFilterPic).
    internal static void Deblock(HevcPicture picture, HevcPictureMaps maps, CancellationToken cancellationToken) =>
        Deblock(picture, maps, 1, cancellationToken);

    // The edges of one direction do not touch each other's samples, so rows of CTBs can be filtered at the same time.
    internal static void Deblock(HevcPicture picture, HevcPictureMaps maps, int threads, CancellationToken cancellationToken)
    {
        int rows = maps.Sps.PicHeightInCtbs;
        HevcRows.ForEach(rows, threads, row => FilterRow(picture, maps, vertical: true, row, cancellationToken));
        HevcRows.ForEach(rows, threads, row => FilterRow(picture, maps, vertical: false, row, cancellationToken));
    }

    // Every edge of one direction in a row of CTBs: an edge lies along the left (vertical) or top (horizontal) side of a 4x4 unit on
    // the 8x8 grid that a coding or transform block starts at, and is filtered unless it is the picture's boundary,
    // the slice of q0 turns deblocking off, it is a slice boundary that slice does not filter across, or a tile
    // boundary the PPS does not filter across (HM's xSetLoopfilterParam and getPULeft/getPUAbove). Each 4x4 unit's side is one segment, with the QpY of its two units
    // and the offsets of q0's slice.
    private static void FilterRow(
        HevcPicture picture,
        HevcPictureMaps maps,
        bool vertical,
        int ctbY,
        CancellationToken cancellationToken
    )
    {
        HevcSps sps = maps.Sps;
        HevcPps pps = maps.Pps;
        ReadOnlySpan<byte> flags = maps.Flags;
        ReadOnlySpan<sbyte> qpY = maps.QpY;
        ReadOnlySpan<int> ctbSlice = maps.CtbSlice;
        ReadOnlySpan<int> ctbTile = maps.CtbTile;
        ReadOnlySpan<HevcSliceHeader> ctbHeader = maps.CtbHeader;
        int unitsWide = maps.UnitsWide;
        int log2Ctb = sps.Log2CtbSize;
        bool pcmExempt = sps.PcmEnabled && sps.PcmLoopFilterDisabled;
        byte transformEdge = vertical ? HevcPictureMaps.LeftEdgeFlag : HevcPictureMaps.TopEdgeFlag;
        byte edge = (byte)(transformEdge | (vertical ? HevcPictureMaps.LeftPartFlag : HevcPictureMaps.TopPartFlag));
        HevcMotionField? motion = picture.Motion;
        bool chroma = picture.ChromaFormatIdc != 0;
        int width = picture.Width;
        int chromaWidth = picture.ChromaWidth;
        int lumaAcross = vertical ? 1 : width;
        int lumaAlong = vertical ? width : 1;
        int chromaAcross = vertical ? 1 : chromaWidth;
        int chromaAlong = vertical ? chromaWidth : 1;

        HeicCheckpoints.Check(HeicCheckpoint.FilterRow, ctbY, cancellationToken);
        int yEnd = Math.Min((ctbY + 1) << log2Ctb, picture.Height);
        for (int y = ctbY << log2Ctb; y < yEnd; y += 4)
        {
            if (!vertical && (y == 0 || (y & 7) != 0))
                continue;
            for (int x = vertical ? 8 : 0; x < width; x += vertical ? 8 : 4)
            {
                int q = ((y >> 2) * unitsWide) + (x >> 2);
                if ((flags[q] & edge) == 0)
                    continue;
                int ctbQ = ((y >> log2Ctb) * sps.PicWidthInCtbs) + (x >> log2Ctb);
                HevcSliceHeader header = ctbHeader[ctbQ];
                if (header.DeblockingFilterDisabled)
                    continue;
                int xP = vertical ? x - 1 : x;
                int yP = vertical ? y : y - 1;
                int p = vertical ? q - 1 : q - unitsWide;
                int ctbP = ((yP >> log2Ctb) * sps.PicWidthInCtbs) + (xP >> log2Ctb);
                if (ctbSlice[ctbP] != ctbSlice[ctbQ] && !header.LoopFilterAcrossSlicesEnabled)
                    continue;
                if (ctbTile[ctbP] != ctbTile[ctbQ] && !pps.LoopFilterAcrossTilesEnabled)
                    continue;

                int strength = IntraBs;
                if (motion is not null)
                {
                    bool isTransform = (flags[q] & transformEdge) != 0;
                    bool isCoded = isTransform && ((flags[p] | flags[q]) & HevcPictureMaps.CodedFlag) != 0;
                    strength = Strength(motion, p, q, ctbP, ctbQ, isCoded);
                    if (strength == 0)
                        continue;
                }

                bool noP = Exempt(flags[p], pcmExempt);
                bool noQ = Exempt(flags[q], pcmExempt);
                int qp = (qpY[p] + qpY[q] + 1) >> 1;
                FilterLuma(
                    picture.Y,
                    (y * width) + x,
                    lumaAcross,
                    lumaAlong,
                    Beta(qp, header.BetaOffsetDiv2, sps.BitDepthLuma),
                    Tc(qp, strength, header.TcOffsetDiv2, sps.BitDepthLuma),
                    noP,
                    noQ,
                    sps.BitDepthLuma
                );

                // 4:2:0 chroma edges lie on the chroma 8x8 grid, every 16 luma samples.
                if (!chroma || strength != IntraBs || ((vertical ? x : y) & 15) != 0)
                    continue;
                int q0 = ((y >> 1) * chromaWidth) + (x >> 1);
                int tcCb = Tc(ChromaQp(qp + pps.CbQpOffset), IntraBs, header.TcOffsetDiv2, sps.BitDepthChroma);
                int tcCr = Tc(ChromaQp(qp + pps.CrQpOffset), IntraBs, header.TcOffsetDiv2, sps.BitDepthChroma);
                FilterChroma(picture.Cb, q0, chromaAcross, chromaAlong, 2, tcCb, noP, noQ, sps.BitDepthChroma);
                FilterChroma(picture.Cr, q0, chromaAcross, chromaAlong, 2, tcCr, noP, noQ, sps.BitDepthChroma);
            }
        }
    }

    // bS of 8.7.2.4, from the motion of the units on both sides: 2 beside an intra block, 1 where a transform block has
    // coefficients or the motion differs by a whole luma sample or in its pictures, else 0.
    private static int Strength(HevcMotionField field, int unitP, int unitQ, int ctbP, int ctbQ, bool isCoded)
    {
        HevcMotion p = field.Units[unitP];
        HevcMotion q = field.Units[unitQ];
        if (!p.IsInter || !q.IsInter)
            return IntraBs;
        if (isCoded)
            return 1;
        if (p == q && field.CtbOrders[ctbP] == field.CtbOrders[ctbQ])
            return 0;
        if (p.IsBi != q.IsBi)
            return 1;

        // A picture is known by its place in the order.
        int[][] ordersP = field.CtbOrders[ctbP]!.Orders;
        int[][] ordersQ = field.CtbOrders[ctbQ]!.Orders;
        if (!p.IsBi)
        {
            int listP = p.Index0 >= 0 ? 0 : 1;
            int listQ = q.Index0 >= 0 ? 0 : 1;
            return ordersP[listP][p.Index(listP)] != ordersQ[listQ][q.Index(listQ)] || IsFar(p.Vector(listP), q.Vector(listQ))
                ? 1
                : 0;
        }

        int p0 = ordersP[0][p.Index0];
        int p1 = ordersP[1][p.Index1];
        int q0 = ordersQ[0][q.Index0];
        int q1 = ordersQ[1][q.Index1];
        bool isStraight = p0 == q0 && p1 == q1;
        bool isCrossed = p0 == q1 && p1 == q0;
        if (!isStraight && !isCrossed)
            return 1;
        bool isStraightFar = IsFar(p.Vector0, q.Vector0) || IsFar(p.Vector1, q.Vector1);
        bool isCrossedFar = IsFar(p.Vector0, q.Vector1) || IsFar(p.Vector1, q.Vector0);
        bool isFar = (!isStraight || isStraightFar) && (!isCrossed || isCrossedFar);
        return isFar ? 1 : 0;

        static bool IsFar(HevcVector a, HevcVector b) => Math.Abs(a.X - b.X) >= 4 || Math.Abs(a.Y - b.Y) >= 4;
    }

    internal static bool Exempt(byte flags, bool pcmExempt) =>
        (flags & HevcPictureMaps.BypassFlag) != 0 || (pcmExempt && (flags & HevcPictureMaps.PcmFlag) != 0);

    private static int DeltaP(ReadOnlySpan<ushort> samples, int q0, int across) =>
        Math.Abs(samples[q0 - (3 * across)] - (2 * samples[q0 - (2 * across)]) + samples[q0 - across]);

    private static int DeltaQ(ReadOnlySpan<ushort> samples, int q0, int across) =>
        Math.Abs(samples[q0] - (2 * samples[q0 + across]) + samples[q0 + (2 * across)]);

    private static bool UseStrongFiltering(ReadOnlySpan<ushort> samples, int q0, int across, int d, int beta, int tc)
    {
        int m4 = samples[q0];
        int m3 = samples[q0 - across];
        int m7 = samples[q0 + (3 * across)];
        int m0 = samples[q0 - (4 * across)];
        int dStrong = Math.Abs(m0 - m3) + Math.Abs(m7 - m4);
        return dStrong < (beta >> 3) && d < (beta >> 2) && Math.Abs(m3 - m4) < (((tc * 5) + 1) >> 1);
    }

    private static void FilterLumaLine(
        Span<ushort> samples,
        int q0,
        int across,
        int tc,
        bool strong,
        bool noP,
        bool noQ,
        int thrCut,
        bool filterP,
        bool filterQ,
        int bitDepth
    )
    {
        int m4 = samples[q0];
        int m3 = samples[q0 - across];
        int m5 = samples[q0 + across];
        int m2 = samples[q0 - (2 * across)];
        int m6 = samples[q0 + (2 * across)];
        int m1 = samples[q0 - (3 * across)];
        int m7 = samples[q0 + (3 * across)];
        int m0 = samples[q0 - (4 * across)];
        int maximum = (1 << bitDepth) - 1;

        if (strong)
        {
            int tc2 = 2 * tc;
            if (!noP)
            {
                samples[q0 - across] = (ushort)
                    Math.Clamp((m1 + (2 * m2) + (2 * m3) + (2 * m4) + m5 + 4) >> 3, m3 - tc2, m3 + tc2);
                samples[q0 - (2 * across)] = (ushort)Math.Clamp((m1 + m2 + m3 + m4 + 2) >> 2, m2 - tc2, m2 + tc2);
                samples[q0 - (3 * across)] = (ushort)
                    Math.Clamp(((2 * m0) + (3 * m1) + m2 + m3 + m4 + 4) >> 3, m1 - tc2, m1 + tc2);
            }

            if (!noQ)
            {
                samples[q0] = (ushort)Math.Clamp((m2 + (2 * m3) + (2 * m4) + (2 * m5) + m6 + 4) >> 3, m4 - tc2, m4 + tc2);
                samples[q0 + across] = (ushort)Math.Clamp((m3 + m4 + m5 + m6 + 2) >> 2, m5 - tc2, m5 + tc2);
                samples[q0 + (2 * across)] = (ushort)
                    Math.Clamp((m3 + m4 + m5 + (3 * m6) + (2 * m7) + 4) >> 3, m6 - tc2, m6 + tc2);
            }

            return;
        }

        int delta = ((9 * (m4 - m3)) - (3 * (m5 - m2)) + 8) >> 4;
        if (Math.Abs(delta) >= thrCut)
            return;
        delta = Math.Clamp(delta, -tc, tc);
        int half = tc >> 1;
        if (!noP)
        {
            samples[q0 - across] = (ushort)Math.Clamp(m3 + delta, 0, maximum);
            if (filterP)
            {
                int deltaP = Math.Clamp((((m1 + m3 + 1) >> 1) - m2 + delta) >> 1, -half, half);
                samples[q0 - (2 * across)] = (ushort)Math.Clamp(m2 + deltaP, 0, maximum);
            }
        }

        if (!noQ)
        {
            samples[q0] = (ushort)Math.Clamp(m4 - delta, 0, maximum);
            if (filterQ)
            {
                int deltaQ = Math.Clamp((((m6 + m4 + 1) >> 1) - m5 - delta) >> 1, -half, half);
                samples[q0 + across] = (ushort)Math.Clamp(m5 + deltaQ, 0, maximum);
            }
        }
    }
}
