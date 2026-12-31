using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Comparing;

/// <summary>
/// What a <see cref="ReferenceSet"/> refuses before it takes memory for it. A value past one ends in a
/// <see cref="Imaging.FileFormatException"/> that names the place and the limit.
/// </summary>
[Experimental("DRMODEL001")]
public sealed record ReferenceLimits
{
    /// <summary>The limits a read uses when given none.</summary>
    public static ReferenceLimits Default { get; } = new();

    /// <summary>The largest file that holds the views, in bytes.</summary>
    public long MaxFileBytes { get; init; } = 4 * 1024 * 1024;

    /// <summary>The most views of one set.</summary>
    public int MaxViews { get; init; } = 16;

    /// <summary>The largest encoded picture, in bytes.</summary>
    public long MaxPictureBytes { get; init; } = 256 * 1024 * 1024;

    /// <summary>The most pixels of one picture.</summary>
    public long MaxPicturePixels { get; init; } = 40_000_000;

    /// <summary>The most pixels of all pictures of a set together.</summary>
    public long MaxTotalPixels { get; init; } = 160_000_000;

    /// <summary>The most columns or rows of one picture.</summary>
    public int MaxPictureSide { get; init; } = 40_000;

    /// <summary>The deepest nesting of lists and objects in the file that holds the views.</summary>
    public int MaxDepth { get; init; } = 32;

    /// <summary>The most points of the polygons of one view.</summary>
    public int MaxPolygonPoints { get; init; } = 2_000;
}
