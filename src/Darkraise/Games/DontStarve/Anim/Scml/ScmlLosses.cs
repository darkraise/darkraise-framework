namespace Darkraise.Games.DontStarve.Anim.Scml;

using System.Globalization;

/// <summary>
/// What an SCML export cannot carry (spec R5). The first five kinds are lost for good; the last seven survive a compile
/// with Restore and are dropped only by Klei's compiler. <paramref name="NonKleiRate"/> is the source rate when it is
/// not 40, else null; <paramref name="RateAnimations"/> of the <paramref name="Animations"/> exported animations run at it.
/// </summary>
public sealed record ScmlLosses(
    int Sheared,
    int Uncovered,
    int Degenerate,
    int ZeroSizeFrames,
    int DuplicateNames,
    int LayerNamesWithDigits,
    int HashOnlyNames,
    int UnmappedFacings,
    int Durations,
    int Events,
    float? NonKleiRate,
    int BoundsElements,
    int RateAnimations = 1,
    int Animations = 1
)
{
    private const string RestoreKeepsThem = "Compile to anim zip with Restore keeps them.";

    public IReadOnlyList<string> Lines()
    {
        var lines = new List<string>();
        Add(lines, Sheared, "{0} elements carry shear, which Spriter cannot hold; they export without it.");
        Add(lines, Uncovered, "{0} elements show a frame the build does not have; they are left out.");
        Add(lines, Degenerate, "{0} elements have no size; they are left out.");
        Add(lines, ZeroSizeFrames, "{0} frames have no width or height.");
        Add(lines, DuplicateNames, "{0} animations share a name and facing; they get _2, _3 … .");
        int neverRestored = lines.Count;
        Add(lines, LayerNamesWithDigits, "{0} layer names contain 0 or 1, which Klei's compiler shortens.");
        Add(lines, HashOnlyNames, "{0} names exist only as hashes.");
        Add(lines, UnmappedFacings, "{0} animations face directions Klei's compiler cannot name.");
        Add(lines, Durations, "{0} frame durations differ from what Klei's compiler writes.");
        Add(lines, Events, "{0} events are not part of SCML.");
        if (NonKleiRate is { } rate)
            lines.Add(RateLine(rate));
        Add(
            lines,
            BoundsElements,
            "Klei's compiler computes wrong or random frame bounds for {0} elements whose frame numbers are not 0 … n−1; "
                + "Compile to anim zip with Restore keeps the recorded bounds."
        );
        if (lines.Count > neverRestored)
            lines.Add(RestoreKeepsThem);
        return lines;
    }

    public IReadOnlyList<string> NeverRestored()
    {
        var lines = new List<string>();
        Add(lines, Sheared, "1 sheared element loses its shear.", "{0} sheared elements lose their shear.");
        Add(
            lines,
            Uncovered,
            "1 element showing a frame the build does not have is left out.",
            "{0} elements showing a frame the build does not have are left out."
        );
        Add(lines, Degenerate, "1 element with no size is left out.", "{0} elements with no size are left out.");
        Add(lines, ZeroSizeFrames, "1 frame has no width or height.", "{0} frames have no width or height.");
        Add(
            lines,
            DuplicateNames,
            "1 animation shares a name and facing and gets _2, _3 … .",
            "{0} animations share a name and facing and get _2, _3 … ."
        );
        return lines;
    }

    public string? RestoreOnlyClause()
    {
        var items = new List<string>();
        Add(items, Events, "1 event", "{0} events");
        Add(items, Durations, "1 frame duration", "{0} frame durations");
        Add(items, LayerNamesWithDigits, "1 layer name", "{0} layer names");
        Add(items, HashOnlyNames, "1 hash-only name", "{0} hash-only names");
        Add(items, UnmappedFacings, "1 facing", "{0} facings");
        if (NonKleiRate is { } rate)
            items.Add($"the {Rate(rate)} fps rate");
        Add(items, BoundsElements, "the frame bounds of 1 element", "the frame bounds of {0} elements");
        if (items.Count == 0)
            return null;
        string list = items.Count == 1 ? items[0] : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];
        return $"Klei's autocompiler drops {list} when it next rebuilds; {RestoreKeepsThem}";
    }

    private string RateLine(float rate)
    {
        string subject =
            Animations <= 1 ? "This animation runs"
            : RateAnimations >= Animations ? "These animations run"
            : $"{Count(RateAnimations)} of {Count(Animations)} animations run";
        return $"{subject} at {Rate(rate)} fps; Klei's compiler writes 40 fps.";
    }

    private static void Add(List<string> lines, int n, string template) => Add(lines, n, template, template);

    private static void Add(List<string> lines, int n, string singular, string plural)
    {
        if (n != 0)
            lines.Add(
                n == 1
                    ? string.Format(CultureInfo.InvariantCulture, singular, Count(n))
                    : string.Format(CultureInfo.InvariantCulture, plural, Count(n))
            );
    }

    private static string Count(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private static string Rate(float rate) => rate.ToString("R", CultureInfo.InvariantCulture);
}
