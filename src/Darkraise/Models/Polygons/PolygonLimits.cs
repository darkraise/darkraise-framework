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

    /// <summary>The most clips of a mesh.</summary>
    public int MaxClips { get; init; } = 64;

    /// <summary>The most frames of one clip: twenty minutes at 30 a second.</summary>
    public int MaxFrames { get; init; } = 36_000;

    /// <summary>
    /// The most turns and places that all clips of a mesh hold together, one of each for a bone in a frame, each 28 bytes, or 40
    /// with a size.
    /// </summary>
    public int MaxBoneFrames { get; init; } = 4_000_000;

    /// <summary>The most steps of a file.</summary>
    public int MaxSteps { get; init; } = 64;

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

    /// <summary>The most moments of clips that all views of a file show.</summary>
    public int MaxMoments { get; init; } = 1_024;

    /// <summary>The most dots that all pictures of a file have together.</summary>
    public long MaxViewDots { get; init; } = 16L * 8_192 * 8_192;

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

    /// <summary>Refuses a number of clips past <see cref="MaxClips"/>.</summary>
    internal void CheckClips(long count)
    {
        if (count > MaxClips)
            throw new ModelLimitExceededException($"{count} clips are asked for, allowed are {MaxClips}");
    }

    /// <summary>Refuses a clip of more frames than <see cref="MaxFrames"/>.</summary>
    internal void CheckFrames(long frames, string clip)
    {
        if (frames > MaxFrames)
            throw new ModelLimitExceededException($"the clip '{clip}' has {frames} frames, allowed are {MaxFrames}");
    }

    /// <summary>Refuses more turns and places in all clips together than <see cref="MaxBoneFrames"/>.</summary>
    internal void CheckBoneFrames(long count, string? place = null)
    {
        if (count > MaxBoneFrames)
            throw new ModelLimitExceededException(
                $"{(place is null ? "" : place + ": ")}the clips hold {count} turns and places or more, one for each bone in each frame, allowed are {MaxBoneFrames}"
            );
    }

    /// <summary>Refuses a number of points or corners past <see cref="MaxPoints"/>.</summary>
    internal void CheckPoints(long count, string what)
    {
        if (count > MaxPoints)
            throw new ModelLimitExceededException($"{what}: {count} are asked for, allowed are {MaxPoints}");
    }
}
