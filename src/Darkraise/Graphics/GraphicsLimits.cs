using Darkraise.Imaging;

namespace Darkraise.Graphics;

/// <summary>What one drawing may cost before it is refused with <see cref="ImageLimitExceededException"/>.</summary>
public sealed record GraphicsLimits
{
    /// <summary>Creates limits with every default value.</summary>
    public GraphicsLimits() { }

    /// <summary>The limits a drawing uses when given none.</summary>
    public static GraphicsLimits Default { get; } = new();

    /// <summary>
    /// The most points a path may have once its curves are lines and its dashes are cut. The work of combining two paths is
    /// bounded in proportion to it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1 or more than 2^27.</exception>
    public int MaxPathPoints
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 1 << 27);
            field = value;
        }
    } = 1 << 22;

    /// <summary>
    /// The most pixels the edges of one path may cross inside the clip, a pixel counted once for each edge. The interior of
    /// a shape costs nothing here.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public long MaxEdgePixels
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            field = value;
        }
    } = 1L << 28;

    /// <summary>
    /// The most pixels the triangles of a <see cref="MeshPaint"/> may cover inside the clip in one drawing, a pixel counted
    /// once for each triangle over it, and each row of a triangle as 16 more: 2^32 unless set.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public long MaxMeshPixels
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            field = value;
        }
    } = 1L << 32;

    /// <summary>The most bytes the layers of open groups and the clips of a canvas may take at one time.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is less than 1.</exception>
    public long MaxLayerBytes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            field = value;
        }
    } = 1L << 30;
}
