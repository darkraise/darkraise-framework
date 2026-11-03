namespace Darkraise.Games.DontStarve.Anim;

/// <summary>One piece of a crop: frames <see cref="Start"/> … <see cref="End"/>, inclusive.</summary>
public sealed record CropSegment(int Start, int End, bool Keep, string Name);

/// <summary>Splits an animation into new variants, one per kept segment (spec R6).</summary>
public static class AnimCrop
{
    /// <summary>
    /// The segments that split <paramref name="v"/> before each point, every one kept and named "{name}_{i}" from 1;
    /// points must lie in 1 … N − 1 and strictly increase.
    /// </summary>
    public static IReadOnlyList<CropSegment> Segments(Animation v, IReadOnlyList<int> points)
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(points);
        int count = v.Frames.Count;
        for (int i = 0; i < points.Count; i++)
        {
            if (points[i] < 1 || points[i] > count - 1)
                throw new ArgumentOutOfRangeException(nameof(points), points[i], "A split point must lie inside the animation.");
            if (i > 0 && points[i] <= points[i - 1])
                throw new ArgumentException("Split points must strictly increase.", nameof(points));
        }
        var segments = new List<CropSegment>(points.Count + 1);
        for (int i = 0; i <= points.Count; i++)
        {
            int start = i == 0 ? 0 : points[i - 1];
            int end = i == points.Count ? count - 1 : points[i] - 1;
            segments.Add(new CropSegment(start, end, true, $"{v.Name}_{i + 1}"));
        }
        return segments;
    }

    /// <summary>
    /// Appends one variant per kept segment with <paramref name="v"/>'s facing, bank and frame rate, and removes
    /// <paramref name="v"/> when <paramref name="deleteOriginal"/>. Returns null when applied or the refusal text; a
    /// refusal changes nothing and leaves <paramref name="created"/> empty.
    /// </summary>
    public static string? Run(
        AnimFile f,
        Animation v,
        IReadOnlyList<CropSegment> segments,
        bool deleteOriginal,
        out IReadOnlyList<Animation> created
    )
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(segments);
        created = [];
        if (!f.Animations.Contains(v))
            throw new ArgumentException("The file does not hold this animation.", nameof(v));
        if (segments.Count < 2)
            return "Add at least one split point.";
        CheckTiling(segments, v.Frames.Count);
        if (!segments.Any(s => s.Keep))
            throw new ArgumentException("At least one segment must be kept.", nameof(segments));

        Animation[] ignore = deleteOriginal ? [v] : [];
        var names = new List<string>();
        foreach (var segment in segments)
        {
            if (!segment.Keep)
                continue;
            string name = segment.Name.Trim();
            if (name.Length == 0)
                return "Enter an animation name.";
            if (AnimEditing.OverlapRefusal(f, name, v.BankHash, v.Facing, ignore) is { } overlap)
                return overlap;
            if (names.Any(earlier => AnimEditing.EqualsIgnoringAsciiCase(earlier, name)))
                return AnimEditing.OverlapMessage(f, name, v.BankHash, v.Facing);
            names.Add(name);
        }

        var made = new List<Animation>(names.Count);
        int next = 0;
        foreach (var segment in segments)
        {
            if (!segment.Keep)
                continue;
            var variant = new Animation
            {
                Name = names[next++],
                Facing = v.Facing,
                BankHash = v.BankHash,
                FrameRate = v.FrameRate,
            };
            for (int i = segment.Start; i <= segment.End; i++)
            {
                var copy = AnimEditing.CloneFrame(v.Frames[i]);
                AnimFrameBounds.ApplyKleiZ(copy);
                variant.Frames.Add(copy);
            }
            f.Animations.Add(variant);
            made.Add(variant);
        }
        if (deleteOriginal)
            f.Animations.Remove(v);
        created = made;
        return null;
    }

    private static void CheckTiling(IReadOnlyList<CropSegment> segments, int count)
    {
        int expectedStart = 0;
        foreach (var segment in segments)
        {
            if (segment.Start != expectedStart || segment.End < segment.Start)
                throw new ArgumentException(
                    "The segments must cover the animation's frames in order, without gaps or overlap.",
                    nameof(segments)
                );
            expectedStart = segment.End + 1;
        }
        if (expectedStart != count)
            throw new ArgumentException(
                "The segments must cover the animation's frames in order, without gaps or overlap.",
                nameof(segments)
            );
    }
}
