using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Painting;

/// <summary>
/// How open every place of a painted figure is: of the ways that lead off its skin, the share on which nothing stands
/// within reach. Looked for at every second texel each way and mixed in between.
/// </summary>
/// <remarks>
/// The rays are spread evenly and as light falls, more of them straight off the skin than along it, and turned from place
/// to place; the same figure gives the same shade on any number of threads.
/// </remarks>
[Experimental("DRMODEL001")]
internal sealed class CornerShade
{
    /// <summary>The texels each way that one place is looked at for.</summary>
    private const int Step = 2;

    private const int Rays = 64;

    /// <summary>The turn from one ray to the next round the normal that spreads them evenly.</summary>
    private const double GoldenAngle = 2.399963229728653;

    /// <summary>A ray starts so many dots off the skin, or it would meet the skin itself.</summary>
    private const double OffTheSkin = 0.04;

    /// <summary>A place as open as this has no shade: a skin that bends in a little is none.</summary>
    private const float Open = 0.92f;

    /// <summary>A place no more open than this has all of it.</summary>
    private const float Shut = 0.25f;

    /// <summary>A block no triangle lies in.</summary>
    private const float Nothing = -1;

    private static readonly Vector3[] Spread =
    [
        .. Enumerable
            .Range(0, Rays)
            .Select(ray =>
            {
                double share = (ray + 0.5) / Rays;
                (double sin, double cos) = Math.SinCos(ray * GoldenAngle);
                double off = Math.Sqrt(share);
                return new Vector3((float)(off * cos), (float)(off * sin), (float)Math.Sqrt(1 - share));
            }),
    ];

    private readonly int _blocks;

    /// <summary>For every block how open it is within the wide reach and within the tight one.</summary>
    private readonly Vector2[] _open;

    /// <param name="layout">The figure's layout.</param>
    /// <param name="meshes">Its meshes.</param>
    /// <param name="meshOf">For every triangle its mesh.</param>
    /// <param name="metresPerDot">The length of a dot.</param>
    /// <param name="parallel">Stops the work, and on how many threads it is done.</param>
    public CornerShade(TextureLayout layout, PaintedMesh[] meshes, int[] meshOf, double metresPerDot, ParallelOptions parallel)
    {
        var index = MeshSurfaceIndex.Build([.. meshes.Select(mesh => new SurfaceGeometry(mesh.Positions, mesh.Indices))]);
        parallel.CancellationToken.ThrowIfCancellationRequested();
        int blocks = _blocks = layout.Size / Step;
        Vector2[] open = _open = new Vector2[blocks * blocks];
        float off = (float)(OffTheSkin * metresPerDot);
        Parallel.For(
            0,
            blocks,
            parallel,
            row =>
            {
                for (int column = 0; column < blocks; column++)
                {
                    int block = (row * blocks) + column;
                    open[block] = new Vector2(Nothing);
                    if (FirstOwned(layout, column * Step, row * Step) is not (int x, int y, int triangle))
                        continue;
                    PaintedMesh mesh = meshes[meshOf[triangle]];
                    open[block] = mesh.Shade.IsNone
                        ? Vector2.One
                        : OpenAt(index, mesh, triangle, mesh.WeightsAt(x, y, triangle, layout.Size), off, TurnOf(block));
                }
            }
        );
    }

    /// <summary>A colour with the shade of its place over it.</summary>
    /// <param name="colour">The colour of a texel that belongs to a triangle.</param>
    /// <param name="x">The texel's column.</param>
    /// <param name="y">The texel's row.</param>
    /// <param name="shade">The shade of the part it is of.</param>
    public Vector3 Over(Vector3 colour, int x, int y, ShadeSpec shade)
    {
        if (shade.IsNone)
            return colour;
        // Pieces lie farther apart than two blocks, so what is mixed is of one piece.
        (int left, int top) = (x / Step, y / Step);
        (float across, float down) = ((x % Step) / (float)Step, (y % Step) / (float)Step);
        Vector3 sum = default;
        Add(left, top, (1 - across) * (1 - down));
        Add(left + 1, top, across * (1 - down));
        Add(left, top + 1, (1 - across) * down);
        Add(left + 1, top + 1, across * down);
        return colour * Tinted(shade.Wide, sum.X / sum.Z) * Tinted(shade.Tight, sum.Y / sum.Z);

        void Add(int column, int row, float weight)
        {
            if (weight <= 0 || column >= _blocks || row >= _blocks)
                return;
            Vector2 open = _open[(row * _blocks) + column];
            if (open.X != Nothing)
                sum += new Vector3(open, 1) * weight;
        }

        static Vector3 Tinted(ShadeSpec.Tint tint, float open) =>
            Vector3.Lerp(Vector3.One, tint.Colour, (float)tint.Strength * Math.Clamp((Open - open) / (Open - Shut), 0, 1));
    }

    /// <summary>The first texel of a block that belongs to a triangle, with the triangle.</summary>
    private static (int X, int Y, int Triangle)? FirstOwned(TextureLayout layout, int left, int top)
    {
        for (int y = top; y < top + Step; y++)
        for (int x = left; x < left + Step; x++)
            if (layout.Owners[(y * layout.Size) + x] is >= 0 and int triangle)
                return (x, y, triangle);
        return null;
    }

    private static Vector2 OpenAt(
        MeshSurfaceIndex index,
        in PaintedMesh mesh,
        int triangle,
        (double A, double B, double C) weights,
        float off,
        double turn
    )
    {
        (int a, int b, int c) = mesh.PointsOf(triangle);
        (Vector3 atA, Vector3 atB, Vector3 atC) = mesh.CornersOf(triangle);
        (float ofA, float ofB, float ofC) = ((float)weights.A, (float)weights.B, (float)weights.C);
        ReadOnlySpan<Vector3> normals = mesh.Normals.Span;
        Vector3 facing = EditTools.SafeNormalize(Vector3.Cross(atB - atA, atC - atA), normals[a]);
        Vector3 normal = EditTools.SafeNormalize((normals[a] * ofA) + (normals[b] * ofB) + (normals[c] * ofC), facing);
        Vector3 from = (atA * ofA) + (atB * ofB) + (atC * ofC) + (facing * off);

        Vector3 side = Vector3.Normalize(Vector3.Cross(normal, MathF.Abs(normal.X) > 0.5f ? Vector3.UnitY : Vector3.UnitX));
        Vector3 other = Vector3.Cross(normal, side);
        (double sin, double cos) = Math.SinCos(turn);
        (side, other) = ((side * (float)cos) + (other * (float)sin), (other * (float)cos) - (side * (float)sin));

        (ShadeSpec.Tint wide, ShadeSpec.Tint tight) = (mesh.Shade.Wide, mesh.Shade.Tight);
        (double toWide, double toTight) = (
            wide.Strength > 0 ? wide.Reach : tight.Reach,
            tight.Strength > 0 ? tight.Reach : wide.Reach
        );
        (float near, float far) = ((float)Math.Min(toWide, toTight), (float)Math.Max(toWide, toTight));
        (int all, int inNear, int inFar) = (0, 0, 0);
        foreach (Vector3 ray in Spread)
        {
            Vector3 way = (side * ray.X) + (other * ray.Y) + (normal * ray.Z);
            // The normal of a rounded skin leans away from its flat faces: a way below the face leads into the skin.
            if (Vector3.Dot(way, facing) <= 0)
                continue;
            all++;
            int met = index.Meets(from, way, near, far);
            inFar += met > 0 ? 1 : 0;
            inNear += met > 1 ? 1 : 0;
        }

        if (all == 0)
            return Vector2.One;
        (float openNear, float openFar) = (1 - ((float)inNear / all), 1 - ((float)inFar / all));
        return toWide >= toTight ? new Vector2(openFar, openNear) : new Vector2(openNear, openFar);
    }

    /// <summary>How far the rays of a block are turned round, so that neighbours do not miss the same things.</summary>
    private static double TurnOf(int block)
    {
        uint mixed = (uint)block * 2654435761u;
        mixed ^= mixed >> 15;
        mixed *= 2246822519u;
        return (mixed >> 8) * (Math.Tau / (1 << 24));
    }
}
