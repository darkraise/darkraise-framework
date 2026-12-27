using System.Diagnostics.CodeAnalysis;
using Darkraise.Models.Comparing;

namespace Darkraise.Models.Building;

/// <summary>
/// What a <see cref="FigureFile"/> refuses before memory is taken for it. A value past one ends in a
/// <see cref="ModelLimitExceededException"/> that names the place and the limit.
/// </summary>
[Experimental("DRMODEL001")]
public sealed record BuildLimits
{
    /// <summary>The limits a read uses when given none.</summary>
    public static BuildLimits Default { get; } = new();

    /// <summary>The largest parts file, in bytes.</summary>
    public long MaxFileBytes { get; init; } = 4 * 1024 * 1024;

    /// <summary>The deepest nesting of lists and objects in a parts file.</summary>
    public int MaxDepth { get; init; } = 32;

    /// <summary>The most parts, those a mirror makes included.</summary>
    public int MaxParts { get; init; } = 2_000;

    /// <summary>The most points of one part.</summary>
    public long MaxPartPoints { get; init; } = 250_000;

    /// <summary>The most points of all parts together.</summary>
    public long MaxPoints { get; init; } = 2_000_000;

    /// <summary>The most cells of the space a <c>melt</c> joins its pieces in; each takes four bytes, and up to eight more while a piece is added.</summary>
    public long MaxMeltCells { get; init; } = 64_000_000;

    /// <summary>The largest side of the sheet a figure is painted on, in texels; its memory grows with the square of it.</summary>
    public int MaxSheet { get; init; } = 4096;

    /// <summary>The limits of the reference pictures.</summary>
    public ReferenceLimits References { get; init; } = ReferenceLimits.Default;
}
