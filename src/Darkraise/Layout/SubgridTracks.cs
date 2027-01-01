namespace Darkraise.Layout;

/// <summary>
/// The tracks of the grid around a subgrid that it has for its own on an axis (CSS Grid 2 §9): where each starts from the
/// subgrid's content edge and its size, less what the subgrid's edges and a gap of its own take; the names of their lines; and
/// the gap between them. Equal ones lay a subgrid out alike, whatever grid they come from.
/// </summary>
internal sealed class SubgridTracks(float[] starts, float[] sizes, (string Name, int Line)[] names, float gap)
    : IEquatable<SubgridTracks>
{
    // What a track and a name of a line take.
    internal const int BytesPerPart = 16;

    internal float[] Starts => starts;

    internal float[] Sizes => sizes;

    // From the first line to the last.
    internal (string Name, int Line)[] Names => names;

    internal float Gap => gap;

    internal int Count => sizes.Length;

    internal static long BytesOf(int tracks, int names) => BytesPerPart * ((long)tracks + names);

    public bool Equals(SubgridTracks? other) =>
        other is not null
        && gap == other.Gap
        && starts.AsSpan().SequenceEqual(other.Starts)
        && sizes.AsSpan().SequenceEqual(other.Sizes)
        && names.AsSpan().SequenceEqual(other.Names);

    public override bool Equals(object? obj) => Equals(obj as SubgridTracks);

    public override int GetHashCode() => HashCode.Combine(sizes.Length, names.Length, gap);
}
