namespace Darkraise.Games.DontStarve.Anim;

using System.Globalization;

public enum AnimDiffKind
{
    Added,
    Removed,
    Changed,
    Events,
    Bounds,
}

/// <summary><paramref name="LeftElement"/> is the left frame's element index for Removed and Changed lines, else null.</summary>
public sealed record AnimDiffLine(AnimDiffKind Kind, int? LeftElement, string Text);

/// <summary>Lists the differences between two frames in the compare view's wording (spec UI-7).</summary>
public static class AnimCompare
{
    /// <summary>
    /// Element lines in left order, then elements only on the right, then events, then bounds; values within
    /// <paramref name="tolerance"/> (in their own unit) count as equal. An empty list means no differences.
    /// </summary>
    public static IReadOnlyList<AnimDiffLine> Diff(AnimFile names, AnimFrame left, AnimFrame right, float tolerance)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var pairs = AnimEditing.PairByOccurrence(left, right);
        var partnerOf = pairs.ToDictionary(p => p.Left, p => p.Right);
        var leftRank = new Dictionary<int, int>();
        for (int k = 0; k < pairs.Count; k++)
            leftRank[pairs[k].Left] = k;
        var rightRank = new Dictionary<int, int>();
        int rank = 0;
        foreach (var p in pairs.OrderBy(p => p.Right))
            rightRank[p.Right] = rank++;

        var lines = new List<AnimDiffLine>();
        for (int l = 0; l < left.Elements.Count; l++)
        {
            var el = left.Elements[l];
            if (!partnerOf.TryGetValue(l, out int r))
            {
                lines.Add(new(AnimDiffKind.Removed, l, $"{NameOf(names, el.SymbolHash)}: only on the left"));
                continue;
            }
            var parts = ElementChanges(el, right.Elements[r], tolerance);
            if (leftRank[l] != rightRank[r])
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"draw order {leftRank[l] + 1} to {rightRank[r] + 1}"));
            if (parts.Count > 0)
                lines.Add(new(AnimDiffKind.Changed, l, $"{NameOf(names, el.SymbolHash)}: {string.Join("; ", parts)}"));
        }

        var pairedRight = pairs.Select(p => p.Right).ToHashSet();
        for (int r = 0; r < right.Elements.Count; r++)
            if (!pairedRight.Contains(r))
                lines.Add(new(AnimDiffKind.Added, null, $"{NameOf(names, right.Elements[r].SymbolHash)}: only on the right"));

        AddEventLines(lines, names, left.Events, right.Events);

        if (BoundsChanges(left, right, tolerance) is { Count: > 0 } bounds)
            lines.Add(new(AnimDiffKind.Bounds, null, "Bounds: " + string.Join("; ", bounds)));
        return lines;
    }

    private static List<string> ElementChanges(AnimElement from, AnimElement to, float tolerance)
    {
        var parts = new List<string>();
        double dx = (double)to.Tx - from.Tx,
            dy = (double)to.Ty - from.Ty;
        if (Math.Abs(dx) > tolerance || Math.Abs(dy) > tolerance)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"moved {Shown(dx, 1):F1}, {Shown(dy, 1):F1}"));

        if (
            AnimMatrix.Decompose(from.A, from.B, from.C, from.D) is { } p
            && AnimMatrix.Decompose(to.A, to.B, to.C, to.D) is { } q
        )
        {
            double turn = WrapDegrees((double)q.RotationDegrees - p.RotationDegrees);
            if (Math.Abs(turn) > tolerance)
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"rotated {Shown(turn, 1):F1}°"));
            double dsx = (double)q.ScaleX - p.ScaleX,
                dsy = (double)q.ScaleY - p.ScaleY;
            if (Math.Abs(dsx) > tolerance || Math.Abs(dsy) > tolerance)
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"scaled {Shown(dsx, 2):F2}, {Shown(dsy, 2):F2}"));
            double skew = (double)q.SkewDegrees - p.SkewDegrees;
            if (Math.Abs(skew) > tolerance)
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"skewed {Shown(skew, 1):F1}°"));
        }
        else if (
            Math.Abs((double)to.A - from.A) > tolerance
            || Math.Abs((double)to.B - from.B) > tolerance
            || Math.Abs((double)to.C - from.C) > tolerance
            || Math.Abs((double)to.D - from.D) > tolerance
        )
            parts.Add("matrix changed");

        if (from.SymbolFrame != to.SymbolFrame)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"symbol frame {from.SymbolFrame} to {to.SymbolFrame}"));
        return parts;
    }

    /// <summary>Events compare as multisets: one line per extra occurrence, added in right order, then removed in left order.</summary>
    private static void AddEventLines(List<AnimDiffLine> lines, AnimFile names, List<uint> left, List<uint> right)
    {
        var leftCount = Counts(left);
        var rightCount = Counts(right);
        foreach (uint hash in right.Distinct())
            for (int n = rightCount[hash] - leftCount.GetValueOrDefault(hash); n > 0; n--)
                lines.Add(new(AnimDiffKind.Events, null, $"Events: {NameOf(names, hash)} added"));
        foreach (uint hash in left.Distinct())
            for (int n = leftCount[hash] - rightCount.GetValueOrDefault(hash); n > 0; n--)
                lines.Add(new(AnimDiffKind.Events, null, $"Events: {NameOf(names, hash)} removed"));
    }

    private static Dictionary<uint, int> Counts(List<uint> events)
    {
        var counts = new Dictionary<uint, int>();
        foreach (uint e in events)
            counts[e] = counts.GetValueOrDefault(e) + 1;
        return counts;
    }

    private static List<string> BoundsChanges(AnimFrame from, AnimFrame to, float tolerance)
    {
        var parts = new List<string>();
        double dw = (double)to.Width - from.Width,
            dh = (double)to.Height - from.Height,
            dx = (double)to.X - from.X,
            dy = (double)to.Y - from.Y;
        if (Math.Abs(dw) > tolerance)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(dw):0.##} {(dw > 0 ? "wider" : "narrower")}"));
        if (Math.Abs(dh) > tolerance)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(dh):0.##} {(dh > 0 ? "taller" : "shorter")}"));
        if (Math.Abs(dx) > tolerance || Math.Abs(dy) > tolerance)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"moved {Shown(dx, 2):0.##}, {Shown(dy, 2):0.##}"));
        return parts;
    }

    private static string NameOf(AnimFile names, uint hash) =>
        names.Names.TryGetName(hash, out string name) ? name : $"0x{hash:X8}";

    /// <summary>
    /// <paramref name="value"/> rounded as it is displayed; adding +0.0 turns a negative zero positive, which .NET would
    /// otherwise print as "-0.0".
    /// </summary>
    private static double Shown(double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero) + 0.0;

    /// <summary>The angle brought into (−180, 180], so an exact half turn stays +180.</summary>
    private static double WrapDegrees(double degrees)
    {
        double d = degrees % 360.0;
        if (d > 180.0)
            d -= 360.0;
        else if (d <= -180.0)
            d += 360.0;
        return d;
    }
}
