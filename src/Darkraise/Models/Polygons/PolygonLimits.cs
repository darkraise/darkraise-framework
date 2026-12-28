using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Models.Polygons;

/// <summary>
/// What a <see cref="PolygonMeshFile"/> and its steps refuse before memory is taken for it. A value past one ends in a
/// <see cref="ModelLimitExceededException"/>.
/// </summary>
[Experimental("DRMODEL001")]
public sealed record PolygonLimits
{
    /// <summary>The limits used when none are given.</summary>
    public static PolygonLimits Default { get; } = new();

    /// <summary>The largest mesh file, in bytes.</summary>
    public long MaxFileBytes { get; init; } = 64 * 1024 * 1024;

    /// <summary>The largest model file a mesh file names, in bytes.</summary>
    public long MaxModelBytes { get; init; } = 256 * 1024 * 1024;

    /// <summary>The most points, and the most corners of all faces together; a step that makes more is refused too.</summary>
    public int MaxPoints { get; init; } = 1_000_000;

    /// <summary>The most UV layers.</summary>
    public int MaxUvLayers { get; init; } = 8;

    /// <summary>The most colour layers.</summary>
    public int MaxColourLayers { get; init; } = 4;

    /// <summary>The most materials.</summary>
    public int MaxMaterials { get; init; } = 64;

    /// <summary>The most named marks on faces.</summary>
    public int MaxMarks { get; init; } = 64;

    /// <summary>The most nodes.</summary>
    public int MaxNodes { get; init; } = 4_096;

    /// <summary>The most bones of a <see cref="PolygonSkin"/>.</summary>
    public int MaxBones { get; init; } = 512;

    /// <summary>The most steps of a file.</summary>
    public int MaxSteps { get; init; } = 16;

    /// <summary>The most levels of one <see cref="SoftenStep"/>; each makes about four faces of one.</summary>
    public int MaxLevels { get; init; } = 3;

    /// <summary>The most rays a <see cref="ShadeStep"/> sends from one point.</summary>
    public int MaxRays { get; init; } = 1_024;

    /// <summary>The most meshes that <see cref="KeepStep"/> keeps.</summary>
    public int MaxKept { get; init; } = 4;

    /// <summary>The longest side of a picture that a step makes, in texels.</summary>
    public int MaxTexels { get; init; } = 8_192;

    /// <summary>The most pictures a file asks for.</summary>
    public int MaxViews { get; init; } = 16;

    /// <summary>The most poses in a file, those of its steps and of its views together.</summary>
    public int MaxPoses { get; init; } = 64;

    /// <summary>
    /// The most cubes that <see cref="SkeletonStep"/> and <see cref="WeightsStep"/> hold the room of a figure as, each about
    /// forty bytes at worst. A figure that has more gets larger ones, and is not refused.
    /// </summary>
    public int MaxCubes { get; init; } = 1 << 24;

    /// <summary>The largest picture file that dresses a mesh, in bytes.</summary>
    public long MaxPictureBytes { get; init; } = 64 * 1024 * 1024;

    /// <summary>
    /// The most pixels all pictures of a mesh have together, when a bake or a renderer opens them; sixteen of 4,096 a side, which
    /// take two gigabytes.
    /// </summary>
    public long MaxPicturePixels { get; init; } = 268_435_456;

    /// <summary>Refuses a number of points or corners past <see cref="MaxPoints"/>.</summary>
    internal void CheckPoints(long count, string what)
    {
        if (count > MaxPoints)
            throw new ModelLimitExceededException($"{what}: {count} are asked for, allowed are {MaxPoints}");
    }
}
