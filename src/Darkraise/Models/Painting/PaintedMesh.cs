using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Painting;

/// <summary>A part's mesh with what it is painted with.</summary>
/// <param name="Positions">Its points.</param>
/// <param name="Normals">Where the skin faces at them.</param>
/// <param name="Laid">Their places on the sheet.</param>
/// <param name="Places">Their places in their shape.</param>
/// <param name="Indices">The corners of its triangles.</param>
/// <param name="First">The number of its first triangle.</param>
/// <param name="Colour">The part's colour, from 0 to 255.</param>
/// <param name="Layers">The layers over it.</param>
/// <param name="Shade">Its corner shade, whose reaches are lengths of the mesh.</param>
/// <param name="SideOfTexel">The side of one of its texels in dots.</param>
/// <param name="IsMirrored">Whether a mirror made it: its layers were typed for the other side.</param>
/// <param name="Surface">Its surface, to be asked what a ray meets: one for all its layers, made when the first of them asks.</param>
[Experimental("DRMODEL001")]
internal readonly record struct PaintedMesh(
    ReadOnlyMemory<Vector3> Positions,
    ReadOnlyMemory<Vector3> Normals,
    ReadOnlyMemory<Vector2> Laid,
    ReadOnlyMemory<Vector2> Places,
    ReadOnlyMemory<uint> Indices,
    int First,
    Vector3 Colour,
    PaintLayer[] Layers,
    ShadeSpec Shade,
    double SideOfTexel,
    bool IsMirrored,
    Lazy<MeshSurfaceIndex> Surface
)
{
    /// <summary>The numbers of the three points of a triangle.</summary>
    public (int A, int B, int C) PointsOf(int triangle)
    {
        ReadOnlySpan<uint> corners = Indices.Span.Slice((triangle - First) * 3, 3);
        return ((int)corners[0], (int)corners[1], (int)corners[2]);
    }

    /// <summary>The three corners of a triangle.</summary>
    public (Vector3 A, Vector3 B, Vector3 C) CornersOf(int triangle)
    {
        (int a, int b, int c) = PointsOf(triangle);
        ReadOnlySpan<Vector3> points = Positions.Span;
        return (points[a], points[b], points[c]);
    }

    /// <summary>How much of each corner of its triangle is in the middle of a texel; together 1.</summary>
    public (double A, double B, double C) WeightsAt(int x, int y, int triangle, int size)
    {
        (int a, int b, int c) = PointsOf(triangle);
        ReadOnlySpan<Vector2> laid = Laid.Span;
        Vector2 middle = new Vector2(x + 0.5f, y + 0.5f) / size;
        (Vector2 ab, Vector2 ac, Vector2 to) = (laid[b] - laid[a], laid[c] - laid[a], middle - laid[a]);
        double area = Cross(ab, ac);
        double second = area == 0 ? 0 : Math.Clamp(Cross(to, ac) / area, 0, 1);
        double third = area == 0 ? 0 : Math.Clamp(Cross(ab, to) / area, 0, 1 - second);
        return (1 - second - third, second, third);
    }

    private static double Cross(Vector2 a, Vector2 b) => ((double)a.X * b.Y) - ((double)a.Y * b.X);
}
