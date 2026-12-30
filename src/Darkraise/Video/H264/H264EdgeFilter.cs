using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Video.H264;

/// <summary>Smooths the samples across an edge (ITU-T H.264, 8.7.2.3 and 8.7.2.4).</summary>
internal static class H264EdgeFilter
{
    /// <summary>How strongly an edge between intra macroblocks is smoothed.</summary>
    internal const int Strongest = 4;

    private const int Lanes = 8;

    // Sums of deeper samples do not fit into 16 bits.
    private const int MostOfVectors = 4095;

    /// <summary>What holds for an edge.</summary>
    /// <param name="Index">Which row of the table of changes is taken.</param>
    /// <param name="Alpha">From which step between both sides an edge is one of the picture.</param>
    /// <param name="Beta">The same for steps on one side.</param>
    /// <param name="Scale">How many bits a sample has more than eight.</param>
    /// <param name="IsSmall">Whether it is one of a colour with fewer samples than the brightness.</param>
    internal readonly record struct Edge(int Index, int Alpha, int Beta, int Scale, bool IsSmall)
    {
        internal int Most => (1 << 8 + Scale) - 1;

        internal int ChangeOf(int strength) => H264Tables.MostChanges[Index * 4 + strength] << Scale;
    }

    /// <summary>Smooths across an edge.</summary>
    /// <param name="samples">The samples.</param>
    /// <param name="at">The first one behind the edge.</param>
    /// <param name="across">How far samples lie apart across the edge; 1 when it goes down.</param>
    /// <param name="along">How far they lie apart along it.</param>
    /// <param name="strengths">For each sample along the edge how strongly it is smoothed.</param>
    /// <param name="edge">What holds for all of them.</param>
    internal static void Smooth(ushort[] samples, int at, int across, int along, ReadOnlySpan<byte> strengths, in Edge edge)
    {
        int i = 0;
        if (edge.Most <= MostOfVectors)
        {
            for (; i + Lanes <= strengths.Length; i += Lanes, at += Lanes * along)
            {
                if (across == 1)
                    SmoothAcross(samples, at, along, strengths.Slice(i, Lanes), edge);
                else
                    SmoothDown(samples, at, across, strengths.Slice(i, Lanes), edge);
            }
        }

        for (; i < strengths.Length; i++, at += along)
        {
            if (strengths[i] != 0)
                SmoothOne(samples, at, across, strengths[i], edge);
        }
    }

    private static void SmoothOne(ushort[] samples, int at, int across, int strength, in Edge edge)
    {
        int p0 = samples[at - across],
            p1 = samples[at - 2 * across],
            q0 = samples[at],
            q1 = samples[at + across],
            alpha = edge.Alpha,
            beta = edge.Beta,
            most = edge.Most;
        if (Math.Abs(p0 - q0) >= alpha || Math.Abs(p1 - p0) >= beta || Math.Abs(q1 - q0) >= beta)
            return;
        if (edge.IsSmall)
        {
            if (strength == Strongest)
            {
                samples[at - across] = (ushort)(2 * p1 + p0 + q1 + 2 >> 2);
                samples[at] = (ushort)(2 * q1 + q0 + p1 + 2 >> 2);
                return;
            }

            int limit = edge.ChangeOf(strength) + 1,
                change = Math.Clamp((q0 - p0) * 4 + p1 - q1 + 4 >> 3, -limit, limit);
            samples[at - across] = (ushort)Math.Clamp(p0 + change, 0, most);
            samples[at] = (ushort)Math.Clamp(q0 - change, 0, most);
            return;
        }

        int p2 = samples[at - 3 * across],
            q2 = samples[at + 2 * across];
        bool isFlatBefore = Math.Abs(p2 - p0) < beta,
            isFlatBehind = Math.Abs(q2 - q0) < beta;
        if (strength == Strongest)
        {
            bool isSmallStep = Math.Abs(p0 - q0) < (alpha >> 2) + 2;
            if (isFlatBefore && isSmallStep)
            {
                int p3 = samples[at - 4 * across];
                samples[at - across] = (ushort)(p2 + 2 * p1 + 2 * p0 + 2 * q0 + q1 + 4 >> 3);
                samples[at - 2 * across] = (ushort)(p2 + p1 + p0 + q0 + 2 >> 2);
                samples[at - 3 * across] = (ushort)(2 * p3 + 3 * p2 + p1 + p0 + q0 + 4 >> 3);
            }
            else
                samples[at - across] = (ushort)(2 * p1 + p0 + q1 + 2 >> 2);
            if (isFlatBehind && isSmallStep)
            {
                int q3 = samples[at + 3 * across];
                samples[at] = (ushort)(p1 + 2 * p0 + 2 * q0 + 2 * q1 + q2 + 4 >> 3);
                samples[at + across] = (ushort)(p0 + q0 + q1 + q2 + 2 >> 2);
                samples[at + 2 * across] = (ushort)(2 * q3 + 3 * q2 + q1 + q0 + p0 + 4 >> 3);
            }
            else
                samples[at] = (ushort)(2 * q1 + q0 + p1 + 2 >> 2);
            return;
        }

        int inner = edge.ChangeOf(strength),
            outer = inner + (isFlatBefore ? 1 : 0) + (isFlatBehind ? 1 : 0),
            step = Math.Clamp((q0 - p0) * 4 + p1 - q1 + 4 >> 3, -outer, outer),
            middle = p0 + q0 + 1 >> 1;
        if (isFlatBefore)
            samples[at - 2 * across] = (ushort)(p1 + Math.Clamp(p2 + middle - 2 * p1 >> 1, -inner, inner));
        if (isFlatBehind)
            samples[at + across] = (ushort)(q1 + Math.Clamp(q2 + middle - 2 * q1 >> 1, -inner, inner));
        samples[at - across] = (ushort)Math.Clamp(p0 + step, 0, most);
        samples[at] = (ushort)Math.Clamp(q0 - step, 0, most);
    }

    // Eight samples along an edge that goes across the picture: four rows above it and four below.
    private static void SmoothDown(ushort[] samples, int at, int stride, ReadOnlySpan<byte> strengths, in Edge edge)
    {
        int side = edge.IsSmall ? 2 : 4;
        ref ushort first = ref MemoryMarshal.GetReference(samples.AsSpan(at - side * stride, (2 * side - 1) * stride + Lanes));
        ref ushort one = ref Unsafe.Add(ref first, side * stride);
        Vector128<ushort> p1 = Row(ref one, -2),
            p0 = Row(ref one, -1),
            q0 = Row(ref one, 0),
            q1 = Row(ref one, 1);
        Vector128<ushort> wanted = Choose(p1, p0, q0, q1, strengths, edge, out Vector128<short> changes);
        if (wanted == Vector128<ushort>.Zero)
            return;
        if (edge.IsSmall)
        {
            SmoothColors(p1, ref p0, ref q0, q1, wanted, changes, strengths[0] == Strongest, edge);
            Store(p0, ref one, -1);
            Store(q0, ref one, 0);
            return;
        }

        Vector128<ushort> p3 = Row(ref one, -4),
            p2 = Row(ref one, -3),
            q2 = Row(ref one, 2),
            q3 = Row(ref one, 3);
        SmoothBrightness(
            p3,
            ref p2,
            ref p1,
            ref p0,
            ref q0,
            ref q1,
            ref q2,
            q3,
            wanted,
            changes,
            strengths[0] == Strongest,
            edge
        );
        if (strengths[0] == Strongest)
        {
            Store(p2, ref one, -3);
            Store(q2, ref one, 2);
        }

        Store(p1, ref one, -2);
        Store(p0, ref one, -1);
        Store(q0, ref one, 0);
        Store(q1, ref one, 1);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        Vector128<ushort> Row(ref ushort begin, int row) => Vector128.LoadUnsafe(ref Unsafe.Add(ref begin, row * stride));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void Store(Vector128<ushort> value, ref ushort begin, int row) =>
            value.StoreUnsafe(ref Unsafe.Add(ref begin, row * stride));
    }

    // The same for an edge that goes down: eight rows, each with four samples on both sides.
    private static void SmoothAcross(ushort[] samples, int at, int stride, ReadOnlySpan<byte> strengths, in Edge edge)
    {
        const int Side = 4;
        ref ushort first = ref MemoryMarshal.GetReference(samples.AsSpan(at - Side, (Lanes - 1) * stride + Lanes));
        Span<Vector128<ushort>> rows = stackalloc Vector128<ushort>[Lanes];
        for (int i = 0; i < Lanes; i++)
            rows[i] = Vector128.LoadUnsafe(ref Unsafe.Add(ref first, i * stride));
        SampleVectors.Transpose(rows);
        Vector128<ushort> wanted = Choose(rows[2], rows[3], rows[4], rows[5], strengths, edge, out Vector128<short> changes);
        if (wanted == Vector128<ushort>.Zero)
            return;
        if (edge.IsSmall)
            SmoothColors(rows[2], ref rows[3], ref rows[4], rows[5], wanted, changes, strengths[0] == Strongest, edge);
        else
            SmoothBrightness(
                rows[0],
                ref rows[1],
                ref rows[2],
                ref rows[3],
                ref rows[4],
                ref rows[5],
                ref rows[6],
                rows[7],
                wanted,
                changes,
                strengths[0] == Strongest,
                edge
            );
        SampleVectors.Transpose(rows);
        for (int i = 0; i < Lanes; i++)
            rows[i].StoreUnsafe(ref Unsafe.Add(ref first, i * stride));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> IsNear(Vector128<ushort> a, Vector128<ushort> b, int limit) =>
        Vector128.LessThan(Vector128.Max(a, b) - Vector128.Min(a, b), Vector128.Create((ushort)limit));

    // Which samples are smoothed at all, and by how much each may change.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> Choose(
        Vector128<ushort> p1,
        Vector128<ushort> p0,
        Vector128<ushort> q0,
        Vector128<ushort> q1,
        ReadOnlySpan<byte> strengths,
        in Edge edge,
        out Vector128<short> changes
    )
    {
        Vector128<ushort> wanted = IsNear(p0, q0, edge.Alpha) & IsNear(p1, p0, edge.Beta) & IsNear(q1, q0, edge.Beta);
        changes = default;
        if (wanted == Vector128<ushort>.Zero || strengths[0] == Strongest)
            return wanted;
        Span<short> each = stackalloc short[Lanes];
        for (int i = 0; i < Lanes; i++)
            each[i] = strengths[i] == 0 ? (short)-1 : (short)edge.ChangeOf(strengths[i]);
        changes = Vector128.Create<short>(each);
        return wanted & Vector128.GreaterThanOrEqual(changes, Vector128<short>.Zero).AsUInt16();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Limit(Vector128<short> value, Vector128<short> limit) =>
        Vector128.Min(Vector128.Max(value, -limit), limit);

    // How much both samples at the edge come closer, before that is limited.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> StepOf(
        Vector128<ushort> p1,
        Vector128<ushort> p0,
        Vector128<ushort> q0,
        Vector128<ushort> q1
    ) => ((q0 - p0).AsInt16() << 2) + (p1 - q1).AsInt16() + Vector128.Create((short)4) >> 3;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> Move(Vector128<ushort> sample, Vector128<short> by, int most) =>
        Vector128.Min(Vector128.Max(sample.AsInt16() + by, Vector128<short>.Zero), Vector128.Create((short)most)).AsUInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SmoothColors(
        Vector128<ushort> p1,
        ref Vector128<ushort> p0,
        ref Vector128<ushort> q0,
        Vector128<ushort> q1,
        Vector128<ushort> wanted,
        Vector128<short> changes,
        bool isStrongest,
        in Edge edge
    )
    {
        if (isStrongest)
        {
            Vector128<ushort> two = Vector128.Create((ushort)2),
                before = p1 + p1 + p0 + q1 + two >>> 2,
                behind = q1 + q1 + q0 + p1 + two >>> 2;
            (p0, q0) = (Vector128.ConditionalSelect(wanted, before, p0), Vector128.ConditionalSelect(wanted, behind, q0));
            return;
        }

        Vector128<short> step = Limit(StepOf(p1, p0, q0, q1), changes + Vector128<short>.One) & wanted.AsInt16();
        (p0, q0) = (Move(p0, step, edge.Most), Move(q0, -step, edge.Most));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SmoothBrightness(
        Vector128<ushort> p3,
        ref Vector128<ushort> p2,
        ref Vector128<ushort> p1,
        ref Vector128<ushort> p0,
        ref Vector128<ushort> q0,
        ref Vector128<ushort> q1,
        ref Vector128<ushort> q2,
        Vector128<ushort> q3,
        Vector128<ushort> wanted,
        Vector128<short> changes,
        bool isStrongest,
        in Edge edge
    )
    {
        Vector128<ushort> isFlatBefore = IsNear(p2, p0, edge.Beta) & wanted,
            isFlatBehind = IsNear(q2, q0, edge.Beta) & wanted;
        if (isStrongest)
        {
            Vector128<ushort> isSmallStep = IsNear(p0, q0, (edge.Alpha >> 2) + 2);
            (Vector128<ushort> a0, Vector128<ushort> a1, Vector128<ushort> a2) = SmoothSide(p3, p2, p1, p0, q0, q1);
            (Vector128<ushort> b0, Vector128<ushort> b1, Vector128<ushort> b2) = SmoothSide(q3, q2, q1, q0, p0, p1);
            Vector128<ushort> two = Vector128.Create((ushort)2),
                before = p1 + p1 + p0 + q1 + two >>> 2,
                behind = q1 + q1 + q0 + p1 + two >>> 2;
            (isFlatBefore, isFlatBehind) = (isFlatBefore & isSmallStep, isFlatBehind & isSmallStep);
            p0 = Vector128.ConditionalSelect(isFlatBefore, a0, Vector128.ConditionalSelect(wanted, before, p0));
            q0 = Vector128.ConditionalSelect(isFlatBehind, b0, Vector128.ConditionalSelect(wanted, behind, q0));
            (p1, p2) = (Vector128.ConditionalSelect(isFlatBefore, a1, p1), Vector128.ConditionalSelect(isFlatBefore, a2, p2));
            (q1, q2) = (Vector128.ConditionalSelect(isFlatBehind, b1, q1), Vector128.ConditionalSelect(isFlatBehind, b2, q2));
            return;
        }

        // What is chosen is -1 as a number.
        Vector128<short> outer = changes - isFlatBefore.AsInt16() - isFlatBehind.AsInt16(),
            step = Limit(StepOf(p1, p0, q0, q1), outer) & wanted.AsInt16();
        Vector128<ushort> middle = p0 + q0 + Vector128<ushort>.One >>> 1;
        Vector128<short> ofBefore = Limit((p2 + middle - p1 - p1).AsInt16() >> 1, changes) & isFlatBefore.AsInt16(),
            ofBehind = Limit((q2 + middle - q1 - q1).AsInt16() >> 1, changes) & isFlatBehind.AsInt16();
        (p1, q1) = ((p1.AsInt16() + ofBefore).AsUInt16(), (q1.AsInt16() + ofBehind).AsUInt16());
        (p0, q0) = (Move(p0, step, edge.Most), Move(q0, -step, edge.Most));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector128<ushort>, Vector128<ushort>, Vector128<ushort>) SmoothSide(
        Vector128<ushort> p3,
        Vector128<ushort> p2,
        Vector128<ushort> p1,
        Vector128<ushort> p0,
        Vector128<ushort> q0,
        Vector128<ushort> q1
    )
    {
        Vector128<ushort> sum = p2 + p1 + p0 + q0,
            four = Vector128.Create((ushort)4);
        return (sum + sum - p2 + q1 + four >>> 3, sum + Vector128.Create((ushort)2) >>> 2, sum + p2 + p2 + p3 + p3 + four >>> 3);
    }
}
