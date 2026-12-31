using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

// Where drawing shows: a rectangle, and the coverage of a path's inside when it is not one. It never changes.
internal sealed class ClipRegion(RectI bounds, byte[]? coverage, RectI area)
{
    internal RectI Bounds { get; } = bounds;

    internal long Bytes => Coverage?.Length ?? 0;

    internal byte[]? Coverage { get; } = coverage;

    internal ClipRegion Intersect(RectI rectangle) => new(RectI.Intersect(Bounds, rectangle), Coverage, area);

    // Multiplies the values of a row of pixels inside the bounds by the coverage.
    internal void Apply(int x, int y, Span<float> values)
    {
        if (Coverage is null)
            return;
        ReadOnlySpan<byte> row = Row(x, y, values.Length);
        for (int i = 0; i < row.Length; i++)
            values[i] *= row[i] / 255f;
    }

    internal ReadOnlySpan<byte> Row(int x, int y, int count) => Coverage.AsSpan(((y - area.Y) * area.Width) + x - area.X, count);
}
