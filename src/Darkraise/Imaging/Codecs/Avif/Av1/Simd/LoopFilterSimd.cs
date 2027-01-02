// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 aom_dsp/loopfilter.c, aom_dsp/x86/highbd_loopfilter_sse2.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Simd;

// The deblocking filters (aom_highbd_lpf_{vertical,horizontal}_{4,6,8,14}, equal to the 8-bit filters at depth 8, and
// their _dual forms over 8 lines). One lane is one line across the edge; the vector paths compute every candidate
// output and select per lane by the line's mask and flatness, so each line gets the scalar path's samples.
internal static class LoopFilterSimd
{
    // Filters lines (4 or 8) lines of an edge: position is q0 of the first line, across steps from p0 to q0, along
    // steps to the next line.
    internal static void Filter(
        ushort[] s,
        int position,
        int across,
        int along,
        int lines,
        int length,
        int mblim,
        int lim,
        int hevThr,
        int bitDepth
    )
    {
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                FilterV256(s, position, across, along, lines, length, mblim, lim, hevThr, bitDepth);
                break;
            case SimdWidth.V128:
                FilterV128(s, position, across, along, lines, length, mblim, lim, hevThr, bitDepth);
                break;
            default:
                FilterScalar(s, position, across, along, lines, length, mblim, lim, hevThr, bitDepth);
                break;
        }
    }

    internal static void FilterScalar(
        ushort[] s,
        int position,
        int across,
        int along,
        int lines,
        int length,
        int mblim,
        int lim,
        int hevThr,
        int bitDepth
    )
    {
        int shift = bitDepth - 8;
        int limit = lim << shift;
        int blimit = mblim << shift;
        int thresh = hevThr << shift;
        int flatThresh = 1 << shift;
        for (int i = 0; i < lines; i++, position += along)
        {
            int p0 = s[position - across];
            int p1 = s[position - 2 * across];
            int q0 = s[position];
            int q1 = s[position + across];
            switch (length)
            {
                case 4:
                {
                    bool mask = Within(limit, p1, p0) && Within(limit, q1, q0) && EdgeWithin(blimit, p1, p0, q0, q1);
                    Filter4(s, position, across, mask, thresh, bitDepth);
                    break;
                }
                case 6:
                {
                    int p2 = s[position - 3 * across];
                    int q2 = s[position + 2 * across];
                    bool mask =
                        Within(limit, p2, p1)
                        && Within(limit, p1, p0)
                        && Within(limit, q1, q0)
                        && Within(limit, q2, q1)
                        && EdgeWithin(blimit, p1, p0, q0, q1);
                    bool flat =
                        Within(flatThresh, p1, p0)
                        && Within(flatThresh, q1, q0)
                        && Within(flatThresh, p2, p0)
                        && Within(flatThresh, q2, q0);
                    if (flat && mask)
                    {
                        s[position - 2 * across] = Round(p2 * 3 + p1 * 2 + p0 * 2 + q0, 3);
                        s[position - across] = Round(p2 + p1 * 2 + p0 * 2 + q0 * 2 + q1, 3);
                        s[position] = Round(p1 + p0 * 2 + q0 * 2 + q1 * 2 + q2, 3);
                        s[position + across] = Round(p0 + q0 * 2 + q1 * 2 + q2 * 3, 3);
                    }
                    else
                    {
                        Filter4(s, position, across, mask, thresh, bitDepth);
                    }

                    break;
                }
                default:
                {
                    int p2 = s[position - 3 * across];
                    int p3 = s[position - 4 * across];
                    int q2 = s[position + 2 * across];
                    int q3 = s[position + 3 * across];
                    bool mask =
                        Within(limit, p3, p2)
                        && Within(limit, p2, p1)
                        && Within(limit, p1, p0)
                        && Within(limit, q1, q0)
                        && Within(limit, q2, q1)
                        && Within(limit, q3, q2)
                        && EdgeWithin(blimit, p1, p0, q0, q1);
                    bool flat =
                        Within(flatThresh, p1, p0)
                        && Within(flatThresh, q1, q0)
                        && Within(flatThresh, p2, p0)
                        && Within(flatThresh, q2, q0)
                        && Within(flatThresh, p3, p0)
                        && Within(flatThresh, q3, q0);
                    bool flat2 =
                        length == 14
                        && Within(flatThresh, s[position - 7 * across], p0)
                        && Within(flatThresh, s[position + 6 * across], q0)
                        && Within(flatThresh, s[position - 6 * across], p0)
                        && Within(flatThresh, s[position + 5 * across], q0)
                        && Within(flatThresh, s[position - 5 * across], p0)
                        && Within(flatThresh, s[position + 4 * across], q0);
                    if (flat2 && flat && mask)
                        Filter14(s, position, across);
                    else if (flat && mask)
                        Filter8(s, position, across, p3, p2, p1, p0, q0, q1, q2, q3);
                    else
                        Filter4(s, position, across, mask, thresh, bitDepth);
                    break;
                }
            }
        }
    }

    private static bool Within(int limit, int a, int b) => Math.Abs(a - b) <= limit;

    private static bool EdgeWithin(int blimit, int p1, int p0, int q0, int q1) =>
        Math.Abs(p0 - q0) * 2 + Math.Abs(p1 - q1) / 2 <= blimit;

    private static ushort Round(int value, int bits) => (ushort)((value + (1 << (bits - 1))) >> bits);

    // signed_char_clamp_high.
    private static int SignedClamp(int value, int bitDepth)
    {
        int half = 128 << (bitDepth - 8);
        return Math.Clamp(value, -half, half - 1);
    }

    // highbd_filter4: the 4-tap filter, also the fallback of the longer ones.
    private static void Filter4(ushort[] s, int position, int across, bool mask, int thresh, int bitDepth)
    {
        int offset = 0x80 << (bitDepth - 8);
        int ps1 = s[position - 2 * across] - offset;
        int ps0 = s[position - across] - offset;
        int qs0 = s[position] - offset;
        int qs1 = s[position + across] - offset;
        bool hev = Math.Abs(ps1 - ps0) > thresh || Math.Abs(qs1 - qs0) > thresh;
        int filter = hev ? SignedClamp(ps1 - qs1, bitDepth) : 0;
        filter = mask ? SignedClamp(filter + 3 * (qs0 - ps0), bitDepth) : 0;
        int filter1 = SignedClamp(filter + 4, bitDepth) >> 3;
        int filter2 = SignedClamp(filter + 3, bitDepth) >> 3;
        s[position] = (ushort)(SignedClamp(qs0 - filter1, bitDepth) + offset);
        s[position - across] = (ushort)(SignedClamp(ps0 + filter2, bitDepth) + offset);
        filter = hev ? 0 : (filter1 + 1) >> 1;
        s[position + across] = (ushort)(SignedClamp(qs1 - filter, bitDepth) + offset);
        s[position - 2 * across] = (ushort)(SignedClamp(ps1 + filter, bitDepth) + offset);
    }

    private static void Filter8(
        ushort[] s,
        int position,
        int across,
        int p3,
        int p2,
        int p1,
        int p0,
        int q0,
        int q1,
        int q2,
        int q3
    )
    {
        s[position - 3 * across] = Round(p3 + p3 + p3 + 2 * p2 + p1 + p0 + q0, 3);
        s[position - 2 * across] = Round(p3 + p3 + p2 + 2 * p1 + p0 + q0 + q1, 3);
        s[position - across] = Round(p3 + p2 + p1 + 2 * p0 + q0 + q1 + q2, 3);
        s[position] = Round(p2 + p1 + p0 + 2 * q0 + q1 + q2 + q3, 3);
        s[position + across] = Round(p1 + p0 + q0 + 2 * q1 + q2 + q3 + q3, 3);
        s[position + 2 * across] = Round(p0 + q0 + q1 + 2 * q2 + q3 + q3 + q3, 3);
    }

    private static void Filter14(ushort[] s, int position, int across)
    {
        int p6 = s[position - 7 * across];
        int p5 = s[position - 6 * across];
        int p4 = s[position - 5 * across];
        int p3 = s[position - 4 * across];
        int p2 = s[position - 3 * across];
        int p1 = s[position - 2 * across];
        int p0 = s[position - across];
        int q0 = s[position];
        int q1 = s[position + across];
        int q2 = s[position + 2 * across];
        int q3 = s[position + 3 * across];
        int q4 = s[position + 4 * across];
        int q5 = s[position + 5 * across];
        int q6 = s[position + 6 * across];
        s[position - 6 * across] = Round(p6 * 7 + p5 * 2 + p4 * 2 + p3 + p2 + p1 + p0 + q0, 4);
        s[position - 5 * across] = Round(p6 * 5 + p5 * 2 + p4 * 2 + p3 * 2 + p2 + p1 + p0 + q0 + q1, 4);
        s[position - 4 * across] = Round(p6 * 4 + p5 + p4 * 2 + p3 * 2 + p2 * 2 + p1 + p0 + q0 + q1 + q2, 4);
        s[position - 3 * across] = Round(p6 * 3 + p5 + p4 + p3 * 2 + p2 * 2 + p1 * 2 + p0 + q0 + q1 + q2 + q3, 4);
        s[position - 2 * across] = Round(p6 * 2 + p5 + p4 + p3 + p2 * 2 + p1 * 2 + p0 * 2 + q0 + q1 + q2 + q3 + q4, 4);
        s[position - across] = Round(p6 + p5 + p4 + p3 + p2 + p1 * 2 + p0 * 2 + q0 * 2 + q1 + q2 + q3 + q4 + q5, 4);
        s[position] = Round(p5 + p4 + p3 + p2 + p1 + p0 * 2 + q0 * 2 + q1 * 2 + q2 + q3 + q4 + q5 + q6, 4);
        s[position + across] = Round(p4 + p3 + p2 + p1 + p0 + q0 * 2 + q1 * 2 + q2 * 2 + q3 + q4 + q5 + q6 * 2, 4);
        s[position + 2 * across] = Round(p3 + p2 + p1 + p0 + q0 + q1 * 2 + q2 * 2 + q3 * 2 + q4 + q5 + q6 * 3, 4);
        s[position + 3 * across] = Round(p2 + p1 + p0 + q0 + q1 + q2 * 2 + q3 * 2 + q4 * 2 + q5 + q6 * 4, 4);
        s[position + 4 * across] = Round(p1 + p0 + q0 + q1 + q2 + q3 * 2 + q4 * 2 + q5 * 2 + q6 * 5, 4);
        s[position + 5 * across] = Round(p0 + q0 + q1 + q2 + q3 + q4 * 2 + q5 * 2 + q6 * 7, 4);
    }

    // Four lines per step.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void FilterV128(
        ushort[] s,
        int position,
        int across,
        int along,
        int lines,
        int length,
        int mblim,
        int lim,
        int hevThr,
        int bitDepth
    )
    {
        int shift = bitDepth - 8;
        var limit = Vector128.Create(lim << shift);
        var blimit = Vector128.Create(mblim << shift);
        var thresh = Vector128.Create(hevThr << shift);
        var flat = Vector128.Create(1 << shift);
        var offset = Vector128.Create(0x80 << shift);
        var low = Vector128.Create(-(128 << shift));
        var high = Vector128.Create((128 << shift) - 1);
        for (int line = 0; line < lines; line += 4, position += 4 * along)
        {
            Vector128<int> p1 = Load(s, position - 2 * across, along);
            Vector128<int> p0 = Load(s, position - across, along);
            Vector128<int> q0 = Load(s, position, along);
            Vector128<int> q1 = Load(s, position + across, along);
            Vector128<int> mask = Within(limit, p1, p0) & Within(limit, q1, q0) & EdgeWithin(blimit, p1, p0, q0, q1);
            // Every filter needs the mask, and the samples stay where it is not set.
            if (mask == Vector128<int>.Zero)
                continue;
            if (length == 4)
            {
                Filter4(
                    p1,
                    p0,
                    q0,
                    q1,
                    mask,
                    thresh,
                    offset,
                    low,
                    high,
                    out Vector128<int> op1,
                    out Vector128<int> op0,
                    out Vector128<int> oq0,
                    out Vector128<int> oq1
                );
                Store(s, position - 2 * across, along, op1);
                Store(s, position - across, along, op0);
                Store(s, position, along, oq0);
                Store(s, position + across, along, oq1);
                continue;
            }

            Vector128<int> p2 = Load(s, position - 3 * across, along);
            Vector128<int> q2 = Load(s, position + 2 * across, along);
            if (length == 6)
            {
                mask &= Within(limit, p2, p1) & Within(limit, q2, q1);
                Vector128<int> six =
                    mask & Within(flat, p1, p0) & Within(flat, q1, q0) & Within(flat, p2, p0) & Within(flat, q2, q0);
                Filter4(
                    p1,
                    p0,
                    q0,
                    q1,
                    mask,
                    thresh,
                    offset,
                    low,
                    high,
                    out Vector128<int> op1,
                    out Vector128<int> op0,
                    out Vector128<int> oq0,
                    out Vector128<int> oq1
                );
                Store(
                    s,
                    position - 2 * across,
                    along,
                    Vector128.ConditionalSelect(six, Round(p2 * 3 + p1 * 2 + p0 * 2 + q0, 3), op1)
                );
                Store(
                    s,
                    position - across,
                    along,
                    Vector128.ConditionalSelect(six, Round(p2 + p1 * 2 + p0 * 2 + q0 * 2 + q1, 3), op0)
                );
                Store(s, position, along, Vector128.ConditionalSelect(six, Round(p1 + p0 * 2 + q0 * 2 + q1 * 2 + q2, 3), oq0));
                Store(
                    s,
                    position + across,
                    along,
                    Vector128.ConditionalSelect(six, Round(p0 + q0 * 2 + q1 * 2 + q2 * 3, 3), oq1)
                );
                continue;
            }

            Vector128<int> p3 = Load(s, position - 4 * across, along);
            Vector128<int> q3 = Load(s, position + 3 * across, along);
            mask &= Within(limit, p3, p2) & Within(limit, p2, p1) & Within(limit, q2, q1) & Within(limit, q3, q2);
            Vector128<int> eight =
                mask
                & Within(flat, p1, p0)
                & Within(flat, q1, q0)
                & Within(flat, p2, p0)
                & Within(flat, q2, q0)
                & Within(flat, p3, p0)
                & Within(flat, q3, q0);
            Filter4(
                p1,
                p0,
                q0,
                q1,
                mask,
                thresh,
                offset,
                low,
                high,
                out Vector128<int> f1,
                out Vector128<int> f0,
                out Vector128<int> g0,
                out Vector128<int> g1
            );
            Vector128<int> r2 = Vector128.ConditionalSelect(eight, Round(p3 * 3 + p2 * 2 + p1 + p0 + q0, 3), p2);
            Vector128<int> r1 = Vector128.ConditionalSelect(eight, Round(p3 * 2 + p2 + p1 * 2 + p0 + q0 + q1, 3), f1);
            Vector128<int> r0 = Vector128.ConditionalSelect(eight, Round(p3 + p2 + p1 + p0 * 2 + q0 + q1 + q2, 3), f0);
            Vector128<int> t0 = Vector128.ConditionalSelect(eight, Round(p2 + p1 + p0 + q0 * 2 + q1 + q2 + q3, 3), g0);
            Vector128<int> t1 = Vector128.ConditionalSelect(eight, Round(p1 + p0 + q0 + q1 * 2 + q2 + q3 * 2, 3), g1);
            Vector128<int> t2 = Vector128.ConditionalSelect(eight, Round(p0 + q0 + q1 + q2 * 2 + q3 * 3, 3), q2);
            if (length != 14)
            {
                Store(s, position - 3 * across, along, r2);
                Store(s, position - 2 * across, along, r1);
                Store(s, position - across, along, r0);
                Store(s, position, along, t0);
                Store(s, position + across, along, t1);
                Store(s, position + 2 * across, along, t2);
                continue;
            }

            Vector128<int> p4 = Load(s, position - 5 * across, along);
            Vector128<int> p5 = Load(s, position - 6 * across, along);
            Vector128<int> p6 = Load(s, position - 7 * across, along);
            Vector128<int> q4 = Load(s, position + 4 * across, along);
            Vector128<int> q5 = Load(s, position + 5 * across, along);
            Vector128<int> q6 = Load(s, position + 6 * across, along);
            Vector128<int> fourteen =
                eight
                & Within(flat, p6, p0)
                & Within(flat, q6, q0)
                & Within(flat, p5, p0)
                & Within(flat, q5, q0)
                & Within(flat, p4, p0)
                & Within(flat, q4, q0);
            Store(
                s,
                position - 6 * across,
                along,
                Vector128.ConditionalSelect(fourteen, Round(p6 * 7 + p5 * 2 + p4 * 2 + p3 + p2 + p1 + p0 + q0, 4), p5)
            );
            Store(
                s,
                position - 5 * across,
                along,
                Vector128.ConditionalSelect(fourteen, Round(p6 * 5 + p5 * 2 + p4 * 2 + p3 * 2 + p2 + p1 + p0 + q0 + q1, 4), p4)
            );
            Store(
                s,
                position - 4 * across,
                along,
                Vector128.ConditionalSelect(
                    fourteen,
                    Round(p6 * 4 + p5 + p4 * 2 + p3 * 2 + p2 * 2 + p1 + p0 + q0 + q1 + q2, 4),
                    p3
                )
            );
            Store(
                s,
                position - 3 * across,
                along,
                Vector128.ConditionalSelect(
                    fourteen,
                    Round(p6 * 3 + p5 + p4 + p3 * 2 + p2 * 2 + p1 * 2 + p0 + q0 + q1 + q2 + q3, 4),
                    r2
                )
            );
            Store(
                s,
                position - 2 * across,
                along,
                Vector128.ConditionalSelect(
                    fourteen,
                    Round(p6 * 2 + p5 + p4 + p3 + p2 * 2 + p1 * 2 + p0 * 2 + q0 + q1 + q2 + q3 + q4, 4),
                    r1
                )
            );
            Store(
                s,
                position - across,
                along,
                Vector128.ConditionalSelect(
                    fourteen,
                    Round(p6 + p5 + p4 + p3 + p2 + p1 * 2 + p0 * 2 + q0 * 2 + q1 + q2 + q3 + q4 + q5, 4),
                    r0
                )
            );
            Store(
                s,
                position,
                along,
                Vector128.ConditionalSelect(
                    fourteen,
                    Round(p5 + p4 + p3 + p2 + p1 + p0 * 2 + q0 * 2 + q1 * 2 + q2 + q3 + q4 + q5 + q6, 4),
                    t0
                )
            );
            Store(
                s,
                position + across,
                along,
                Vector128.ConditionalSelect(
                    fourteen,
                    Round(p4 + p3 + p2 + p1 + p0 + q0 * 2 + q1 * 2 + q2 * 2 + q3 + q4 + q5 + q6 * 2, 4),
                    t1
                )
            );
            Store(
                s,
                position + 2 * across,
                along,
                Vector128.ConditionalSelect(
                    fourteen,
                    Round(p3 + p2 + p1 + p0 + q0 + q1 * 2 + q2 * 2 + q3 * 2 + q4 + q5 + q6 * 3, 4),
                    t2
                )
            );
            Store(
                s,
                position + 3 * across,
                along,
                Vector128.ConditionalSelect(
                    fourteen,
                    Round(p2 + p1 + p0 + q0 + q1 + q2 * 2 + q3 * 2 + q4 * 2 + q5 + q6 * 4, 4),
                    q3
                )
            );
            Store(
                s,
                position + 4 * across,
                along,
                Vector128.ConditionalSelect(fourteen, Round(p1 + p0 + q0 + q1 + q2 + q3 * 2 + q4 * 2 + q5 * 2 + q6 * 5, 4), q4)
            );
            Store(
                s,
                position + 5 * across,
                along,
                Vector128.ConditionalSelect(fourteen, Round(p0 + q0 + q1 + q2 + q3 + q4 * 2 + q5 * 2 + q6 * 7, 4), q5)
            );
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<int> Load(ushort[] s, int at, int along) =>
            along == 1
                ? Vector128
                    .WidenLower(
                        Vector128.Create(MemoryMarshal.Read<ulong>(MemoryMarshal.AsBytes(s.AsSpan(at, 4))), 0UL).AsUInt16()
                    )
                    .AsInt32()
                : Vector128.Create(s[at], s[at + along], s[at + 2 * along], s[at + 3 * along]);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Store(ushort[] s, int at, int along, Vector128<int> values)
        {
            if (along == 1)
            {
                Vector128.Narrow(values.AsUInt32(), values.AsUInt32()).GetLower().CopyTo(s.AsSpan(at, 4));
                return;
            }

            for (int k = 0; k < 4; k++)
                s[at + k * along] = (ushort)values.GetElement(k);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<int> Within(Vector128<int> limit, Vector128<int> a, Vector128<int> b) =>
            Vector128.LessThanOrEqual(Vector128.Abs(a - b), limit);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<int> EdgeWithin(
            Vector128<int> blimit,
            Vector128<int> p1,
            Vector128<int> p0,
            Vector128<int> q0,
            Vector128<int> q1
        ) =>
            Vector128.LessThanOrEqual(
                Vector128.Abs(p0 - q0) * 2 + Vector128.ShiftRightArithmetic(Vector128.Abs(p1 - q1), 1),
                blimit
            );

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<int> Round(Vector128<int> value, int bits) =>
            Vector128.ShiftRightArithmetic(value + Vector128.Create(1 << (bits - 1)), bits);

        static void Filter4(
            Vector128<int> p1,
            Vector128<int> p0,
            Vector128<int> q0,
            Vector128<int> q1,
            Vector128<int> mask,
            Vector128<int> thresh,
            Vector128<int> offset,
            Vector128<int> low,
            Vector128<int> high,
            out Vector128<int> op1,
            out Vector128<int> op0,
            out Vector128<int> oq0,
            out Vector128<int> oq1
        )
        {
            Vector128<int> ps1 = p1 - offset;
            Vector128<int> ps0 = p0 - offset;
            Vector128<int> qs0 = q0 - offset;
            Vector128<int> qs1 = q1 - offset;
            Vector128<int> hev =
                Vector128.GreaterThan(Vector128.Abs(ps1 - ps0), thresh) | Vector128.GreaterThan(Vector128.Abs(qs1 - qs0), thresh);
            Vector128<int> filter = Vector128.Clamp(ps1 - qs1, low, high) & hev;
            filter = Vector128.Clamp(filter + (qs0 - ps0) * 3, low, high) & mask;
            Vector128<int> filter1 = Vector128.ShiftRightArithmetic(Vector128.Clamp(filter + Vector128.Create(4), low, high), 3);
            Vector128<int> filter2 = Vector128.ShiftRightArithmetic(Vector128.Clamp(filter + Vector128.Create(3), low, high), 3);
            oq0 = Vector128.Clamp(qs0 - filter1, low, high) + offset;
            op0 = Vector128.Clamp(ps0 + filter2, low, high) + offset;
            Vector128<int> outer = Vector128.AndNot(Vector128.ShiftRightArithmetic(filter1 + Vector128<int>.One, 1), hev);
            oq1 = Vector128.Clamp(qs1 - outer, low, high) + offset;
            op1 = Vector128.Clamp(ps1 + outer, low, high) + offset;
        }
    }

    // Eight lines per step (the _dual filters); a last 4 lines go to the 128-bit path.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void FilterV256(
        ushort[] s,
        int position,
        int across,
        int along,
        int lines,
        int length,
        int mblim,
        int lim,
        int hevThr,
        int bitDepth
    )
    {
        int shift = bitDepth - 8;
        var limit = Vector256.Create(lim << shift);
        var blimit = Vector256.Create(mblim << shift);
        var thresh = Vector256.Create(hevThr << shift);
        var flat = Vector256.Create(1 << shift);
        var offset = Vector256.Create(0x80 << shift);
        var low = Vector256.Create(-(128 << shift));
        var high = Vector256.Create((128 << shift) - 1);
        int line = 0;
        for (; line + 8 <= lines; line += 8, position += 8 * along)
        {
            Vector256<int> p1 = Load(s, position - 2 * across, along);
            Vector256<int> p0 = Load(s, position - across, along);
            Vector256<int> q0 = Load(s, position, along);
            Vector256<int> q1 = Load(s, position + across, along);
            Vector256<int> mask = Within(limit, p1, p0) & Within(limit, q1, q0) & EdgeWithin(blimit, p1, p0, q0, q1);
            // Every filter needs the mask, and the samples stay where it is not set.
            if (mask == Vector256<int>.Zero)
                continue;
            if (length == 4)
            {
                Filter4(
                    p1,
                    p0,
                    q0,
                    q1,
                    mask,
                    thresh,
                    offset,
                    low,
                    high,
                    out Vector256<int> op1,
                    out Vector256<int> op0,
                    out Vector256<int> oq0,
                    out Vector256<int> oq1
                );
                Store(s, position - 2 * across, along, op1);
                Store(s, position - across, along, op0);
                Store(s, position, along, oq0);
                Store(s, position + across, along, oq1);
                continue;
            }

            Vector256<int> p2 = Load(s, position - 3 * across, along);
            Vector256<int> q2 = Load(s, position + 2 * across, along);
            if (length == 6)
            {
                mask &= Within(limit, p2, p1) & Within(limit, q2, q1);
                Vector256<int> six =
                    mask & Within(flat, p1, p0) & Within(flat, q1, q0) & Within(flat, p2, p0) & Within(flat, q2, q0);
                Filter4(
                    p1,
                    p0,
                    q0,
                    q1,
                    mask,
                    thresh,
                    offset,
                    low,
                    high,
                    out Vector256<int> op1,
                    out Vector256<int> op0,
                    out Vector256<int> oq0,
                    out Vector256<int> oq1
                );
                Store(
                    s,
                    position - 2 * across,
                    along,
                    Vector256.ConditionalSelect(six, Round(p2 * 3 + p1 * 2 + p0 * 2 + q0, 3), op1)
                );
                Store(
                    s,
                    position - across,
                    along,
                    Vector256.ConditionalSelect(six, Round(p2 + p1 * 2 + p0 * 2 + q0 * 2 + q1, 3), op0)
                );
                Store(s, position, along, Vector256.ConditionalSelect(six, Round(p1 + p0 * 2 + q0 * 2 + q1 * 2 + q2, 3), oq0));
                Store(
                    s,
                    position + across,
                    along,
                    Vector256.ConditionalSelect(six, Round(p0 + q0 * 2 + q1 * 2 + q2 * 3, 3), oq1)
                );
                continue;
            }

            Vector256<int> p3 = Load(s, position - 4 * across, along);
            Vector256<int> q3 = Load(s, position + 3 * across, along);
            mask &= Within(limit, p3, p2) & Within(limit, p2, p1) & Within(limit, q2, q1) & Within(limit, q3, q2);
            Vector256<int> eight =
                mask
                & Within(flat, p1, p0)
                & Within(flat, q1, q0)
                & Within(flat, p2, p0)
                & Within(flat, q2, q0)
                & Within(flat, p3, p0)
                & Within(flat, q3, q0);
            Filter4(
                p1,
                p0,
                q0,
                q1,
                mask,
                thresh,
                offset,
                low,
                high,
                out Vector256<int> f1,
                out Vector256<int> f0,
                out Vector256<int> g0,
                out Vector256<int> g1
            );
            Vector256<int> r2 = Vector256.ConditionalSelect(eight, Round(p3 * 3 + p2 * 2 + p1 + p0 + q0, 3), p2);
            Vector256<int> r1 = Vector256.ConditionalSelect(eight, Round(p3 * 2 + p2 + p1 * 2 + p0 + q0 + q1, 3), f1);
            Vector256<int> r0 = Vector256.ConditionalSelect(eight, Round(p3 + p2 + p1 + p0 * 2 + q0 + q1 + q2, 3), f0);
            Vector256<int> t0 = Vector256.ConditionalSelect(eight, Round(p2 + p1 + p0 + q0 * 2 + q1 + q2 + q3, 3), g0);
            Vector256<int> t1 = Vector256.ConditionalSelect(eight, Round(p1 + p0 + q0 + q1 * 2 + q2 + q3 * 2, 3), g1);
            Vector256<int> t2 = Vector256.ConditionalSelect(eight, Round(p0 + q0 + q1 + q2 * 2 + q3 * 3, 3), q2);
            if (length != 14)
            {
                Store(s, position - 3 * across, along, r2);
                Store(s, position - 2 * across, along, r1);
                Store(s, position - across, along, r0);
                Store(s, position, along, t0);
                Store(s, position + across, along, t1);
                Store(s, position + 2 * across, along, t2);
                continue;
            }

            Vector256<int> p4 = Load(s, position - 5 * across, along);
            Vector256<int> p5 = Load(s, position - 6 * across, along);
            Vector256<int> p6 = Load(s, position - 7 * across, along);
            Vector256<int> q4 = Load(s, position + 4 * across, along);
            Vector256<int> q5 = Load(s, position + 5 * across, along);
            Vector256<int> q6 = Load(s, position + 6 * across, along);
            Vector256<int> fourteen =
                eight
                & Within(flat, p6, p0)
                & Within(flat, q6, q0)
                & Within(flat, p5, p0)
                & Within(flat, q5, q0)
                & Within(flat, p4, p0)
                & Within(flat, q4, q0);
            Store(
                s,
                position - 6 * across,
                along,
                Vector256.ConditionalSelect(fourteen, Round(p6 * 7 + p5 * 2 + p4 * 2 + p3 + p2 + p1 + p0 + q0, 4), p5)
            );
            Store(
                s,
                position - 5 * across,
                along,
                Vector256.ConditionalSelect(fourteen, Round(p6 * 5 + p5 * 2 + p4 * 2 + p3 * 2 + p2 + p1 + p0 + q0 + q1, 4), p4)
            );
            Store(
                s,
                position - 4 * across,
                along,
                Vector256.ConditionalSelect(
                    fourteen,
                    Round(p6 * 4 + p5 + p4 * 2 + p3 * 2 + p2 * 2 + p1 + p0 + q0 + q1 + q2, 4),
                    p3
                )
            );
            Store(
                s,
                position - 3 * across,
                along,
                Vector256.ConditionalSelect(
                    fourteen,
                    Round(p6 * 3 + p5 + p4 + p3 * 2 + p2 * 2 + p1 * 2 + p0 + q0 + q1 + q2 + q3, 4),
                    r2
                )
            );
            Store(
                s,
                position - 2 * across,
                along,
                Vector256.ConditionalSelect(
                    fourteen,
                    Round(p6 * 2 + p5 + p4 + p3 + p2 * 2 + p1 * 2 + p0 * 2 + q0 + q1 + q2 + q3 + q4, 4),
                    r1
                )
            );
            Store(
                s,
                position - across,
                along,
                Vector256.ConditionalSelect(
                    fourteen,
                    Round(p6 + p5 + p4 + p3 + p2 + p1 * 2 + p0 * 2 + q0 * 2 + q1 + q2 + q3 + q4 + q5, 4),
                    r0
                )
            );
            Store(
                s,
                position,
                along,
                Vector256.ConditionalSelect(
                    fourteen,
                    Round(p5 + p4 + p3 + p2 + p1 + p0 * 2 + q0 * 2 + q1 * 2 + q2 + q3 + q4 + q5 + q6, 4),
                    t0
                )
            );
            Store(
                s,
                position + across,
                along,
                Vector256.ConditionalSelect(
                    fourteen,
                    Round(p4 + p3 + p2 + p1 + p0 + q0 * 2 + q1 * 2 + q2 * 2 + q3 + q4 + q5 + q6 * 2, 4),
                    t1
                )
            );
            Store(
                s,
                position + 2 * across,
                along,
                Vector256.ConditionalSelect(
                    fourteen,
                    Round(p3 + p2 + p1 + p0 + q0 + q1 * 2 + q2 * 2 + q3 * 2 + q4 + q5 + q6 * 3, 4),
                    t2
                )
            );
            Store(
                s,
                position + 3 * across,
                along,
                Vector256.ConditionalSelect(
                    fourteen,
                    Round(p2 + p1 + p0 + q0 + q1 + q2 * 2 + q3 * 2 + q4 * 2 + q5 + q6 * 4, 4),
                    q3
                )
            );
            Store(
                s,
                position + 4 * across,
                along,
                Vector256.ConditionalSelect(fourteen, Round(p1 + p0 + q0 + q1 + q2 + q3 * 2 + q4 * 2 + q5 * 2 + q6 * 5, 4), q4)
            );
            Store(
                s,
                position + 5 * across,
                along,
                Vector256.ConditionalSelect(fourteen, Round(p0 + q0 + q1 + q2 + q3 + q4 * 2 + q5 * 2 + q6 * 7, 4), q5)
            );
        }

        if (line < lines)
            FilterV128(s, position, across, along, lines - line, length, mblim, lim, hevThr, bitDepth);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<int> Load(ushort[] s, int at, int along) =>
            along == 1
                ? Vector256.WidenLower(Vector256.Create(Vector128.Create(s.AsSpan(at, 8)), Vector128<ushort>.Zero)).AsInt32()
                : Vector256.Create(
                    s[at],
                    s[at + along],
                    s[at + 2 * along],
                    s[at + 3 * along],
                    s[at + 4 * along],
                    s[at + 5 * along],
                    s[at + 6 * along],
                    s[at + 7 * along]
                );

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Store(ushort[] s, int at, int along, Vector256<int> values)
        {
            if (along == 1)
            {
                Vector256.Narrow(values.AsUInt32(), values.AsUInt32()).GetLower().CopyTo(s.AsSpan(at, 8));
                return;
            }

            for (int k = 0; k < 8; k++)
                s[at + k * along] = (ushort)values.GetElement(k);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<int> Within(Vector256<int> limit, Vector256<int> a, Vector256<int> b) =>
            Vector256.LessThanOrEqual(Vector256.Abs(a - b), limit);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<int> EdgeWithin(
            Vector256<int> blimit,
            Vector256<int> p1,
            Vector256<int> p0,
            Vector256<int> q0,
            Vector256<int> q1
        ) =>
            Vector256.LessThanOrEqual(
                Vector256.Abs(p0 - q0) * 2 + Vector256.ShiftRightArithmetic(Vector256.Abs(p1 - q1), 1),
                blimit
            );

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<int> Round(Vector256<int> value, int bits) =>
            Vector256.ShiftRightArithmetic(value + Vector256.Create(1 << (bits - 1)), bits);

        static void Filter4(
            Vector256<int> p1,
            Vector256<int> p0,
            Vector256<int> q0,
            Vector256<int> q1,
            Vector256<int> mask,
            Vector256<int> thresh,
            Vector256<int> offset,
            Vector256<int> low,
            Vector256<int> high,
            out Vector256<int> op1,
            out Vector256<int> op0,
            out Vector256<int> oq0,
            out Vector256<int> oq1
        )
        {
            Vector256<int> ps1 = p1 - offset;
            Vector256<int> ps0 = p0 - offset;
            Vector256<int> qs0 = q0 - offset;
            Vector256<int> qs1 = q1 - offset;
            Vector256<int> hev =
                Vector256.GreaterThan(Vector256.Abs(ps1 - ps0), thresh) | Vector256.GreaterThan(Vector256.Abs(qs1 - qs0), thresh);
            Vector256<int> filter = Vector256.Clamp(ps1 - qs1, low, high) & hev;
            filter = Vector256.Clamp(filter + (qs0 - ps0) * 3, low, high) & mask;
            Vector256<int> filter1 = Vector256.ShiftRightArithmetic(Vector256.Clamp(filter + Vector256.Create(4), low, high), 3);
            Vector256<int> filter2 = Vector256.ShiftRightArithmetic(Vector256.Clamp(filter + Vector256.Create(3), low, high), 3);
            oq0 = Vector256.Clamp(qs0 - filter1, low, high) + offset;
            op0 = Vector256.Clamp(ps0 + filter2, low, high) + offset;
            Vector256<int> outer = Vector256.AndNot(Vector256.ShiftRightArithmetic(filter1 + Vector256<int>.One, 1), hev);
            oq1 = Vector256.Clamp(qs1 - outer, low, high) + offset;
            op1 = Vector256.Clamp(ps1 + outer, low, high) + offset;
        }
    }
}
