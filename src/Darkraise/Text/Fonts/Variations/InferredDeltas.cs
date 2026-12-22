// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/gvar.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Fonts.TrueType;

namespace Darkraise.Text.Fonts.Variations;

// The deltas of the points a variation leaves out: each follows its neighbours in the contour that have one.
internal static class InferredDeltas
{
    // A contour without any delta stays where it is.
    public static void Fill(
        ReadOnlySpan<TrueTypePoint> points,
        ReadOnlySpan<ushort> contourEnds,
        ReadOnlySpan<bool> isGiven,
        Span<PointDelta> deltas
    )
    {
        int start = 0;
        foreach (ushort end in contourEnds)
        {
            int length = end + 1 - start;
            FillContour(points.Slice(start, length), isGiven.Slice(start, length), deltas.Slice(start, length));
            start = end + 1;
        }
    }

    private static void FillContour(ReadOnlySpan<TrueTypePoint> points, ReadOnlySpan<bool> isGiven, Span<PointDelta> deltas)
    {
        int first = isGiven.IndexOf(true);
        if (first < 0)
        {
            return;
        }

        int before = first;
        for (int i = first + 1; i < points.Length; i++)
        {
            if (isGiven[i])
            {
                FillBetween(points, deltas, (before + 1)..i, before, i);
                before = i;
            }
        }

        FillBetween(points, deltas, (before + 1)..points.Length, before, first);
        FillBetween(points, deltas, 0..first, before, first);
    }

    private static void FillBetween(
        ReadOnlySpan<TrueTypePoint> points,
        Span<PointDelta> deltas,
        Range range,
        int before,
        int after
    )
    {
        (TrueTypePoint a, TrueTypePoint b) = (points[before], points[after]);
        (PointDelta moveA, PointDelta moveB) = (deltas[before], deltas[after]);
        for (int i = range.Start.Value; i < range.End.Value; i++)
        {
            deltas[i] = new PointDelta(
                Infer(points[i].X, a.X, moveA.X, b.X, moveB.X),
                Infer(points[i].Y, a.Y, moveA.Y, b.Y, moveB.Y)
            );
        }
    }

    // Between the neighbours the delta changes evenly; outside, it is the nearer one's. Neighbours in one place that move
    // apart leave the point where it is.
    private static float Infer(float value, float a, float moveA, float b, float moveB)
    {
        if (a == b)
        {
            return moveA == moveB ? moveA : 0;
        }

        if (a > b)
        {
            (a, moveA, b, moveB) = (b, moveB, a, moveA);
        }

        return value <= a ? moveA
            : value >= b ? moveB
            : moveA + ((value - a) * (moveB - moveA) / (b - a));
    }
}
