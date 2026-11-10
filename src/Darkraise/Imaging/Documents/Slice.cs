using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Documents;

public readonly record struct SliceId(uint Value);

// Bounds are document pixels and may extend past the canvas.
public sealed record Slice(SliceId Id, string Name, RectI Bounds);

public static class SliceIds
{
    public static SliceId Next(ImmutableArray<Slice> slices)
    {
        uint max = 0;
        foreach (var slice in slices)
            max = Math.Max(max, slice.Id.Value);
        return new SliceId(max + 1);
    }
}

public sealed class InvalidSliceException(string message) : ImagingException(message);
