using Darkraise.Layout.Painting;

namespace Darkraise.Layout.Text;

/// <summary>
/// Turns the places in a run of text into x and back, for a run of either direction: the one place that knows that a run from
/// right to left begins at its right edge.
/// </summary>
/// <remarks>
/// Every walk over a run adds its advances up from the left edge, as if it were set from left to right. What the walk gives goes
/// through <see cref="Across(float)"/>, and an x of the page goes through it to the walk. In a run from left to right both are the
/// same number, not one that was added up again.
/// </remarks>
internal readonly record struct RunPlaces
{
    // Where the walk ends; the left edge for a run from left to right.
    private readonly float _right;

    // The advances are read only for a run from right to left.
    private RunPlaces(float left, IReadOnlyList<float> advances, int from, int to, bool isRightToLeft)
    {
        Left = left;
        IsRightToLeft = isRightToLeft;
        _right = isRightToLeft ? Walk(left, advances, from, to) : left;
    }

    internal float Left { get; }

    internal bool IsRightToLeft { get; }

    internal static RunPlaces Of(TextRunItem run) =>
        new(run.X, run.Advances, 0, run.Advances.Count, run.Context is { IsRightToLeft: true });

    // Of a fragment of a line whose left edge is at an x, by the advances of its container's text. The fragment's rectangle is a
    // little wider than its letters, which begin at its left.
    internal static RunPlaces Of(in LineFragment fragment, float left, IReadOnlyList<float> advances) =>
        new(left, advances, fragment.Start, fragment.End, fragment.IsRightToLeft);

    /// <summary>The x of the page for an x of the walk, or the other way round: the walk's end gives exactly the left edge.</summary>
    internal float Across(float x) => IsRightToLeft ? Left + (_right - x) : x;

    /// <summary>The left and the right edge of a part of the run that the walk met between two x.</summary>
    internal (float Left, float Right) Across(float from, float to) => IsRightToLeft ? (Across(to), Across(from)) : (from, to);

    /// <summary>
    /// The x where a unit of the run begins, its right edge in a run from right to left, or for the run's length where it ends.
    /// The run's advances start at an index of the list.
    /// </summary>
    internal float StartOf(IReadOnlyList<float> advances, int from, int unit) => Across(Walk(Left, advances, from, from + unit));

    private static float Walk(float x, IReadOnlyList<float> advances, int from, int to)
    {
        for (int i = from; i < to; i++)
            x += advances[i];
        return x;
    }
}
