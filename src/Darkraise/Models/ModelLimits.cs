namespace Darkraise.Models;

/// <summary>
/// The sizes a model reader refuses with <see cref="ModelLimitExceededException"/> before allocating for them. Counts
/// are totals over the whole model.
/// </summary>
public sealed record ModelLimits
{
    /// <summary>The limits a read uses when given none.</summary>
    public static ModelLimits Default { get; } = new();

    /// <summary>The largest input file, in bytes.</summary>
    public long MaxInputBytes { get; init; } = 2_147_483_647;

    /// <summary>The largest JSON text, in bytes.</summary>
    public long MaxJsonBytes { get; init; } = 67_108_864;

    /// <summary>The deepest nesting of JSON objects and arrays.</summary>
    public int MaxNestingDepth { get; init; } = 64;

    /// <summary>The most records of a binary container, such as an FBX file's.</summary>
    public long MaxRecords { get; init; } = 20_000_000;

    /// <summary>The most nodes.</summary>
    public int MaxNodes { get; init; } = 1_000_000;

    /// <summary>The most meshes.</summary>
    public int MaxMeshes { get; init; } = 100_000;

    /// <summary>The most primitives, over every mesh.</summary>
    public int MaxPrimitives { get; init; } = 1_000_000;

    /// <summary>The most vertices, over every primitive.</summary>
    public long MaxVertices { get; init; } = 50_000_000;

    /// <summary>The most indices (three per triangle), over every primitive.</summary>
    public long MaxIndices { get; init; } = 150_000_000;

    /// <summary>The most bytes of binary buffers loaded, with what is made from them for skins and clips.</summary>
    public long MaxBufferBytes { get; init; } = 2_147_483_647;

    /// <summary>The most materials, and the most textures.</summary>
    public int MaxMaterials { get; init; } = 100_000;

    /// <summary>The most images.</summary>
    public int MaxImages { get; init; } = 10_000;

    /// <summary>The most encoded image bytes, over every image.</summary>
    public long MaxImageBytes { get; init; } = 1_073_741_824;
}
