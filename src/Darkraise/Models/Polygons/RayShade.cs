using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Polygons;

/// <summary>Darkens a <see cref="PolygonMesh"/> where it stands in its own light.</summary>
[Experimental("DRMODEL001")]
public static class RayShade
{
    // A ray starts this far off its point, in metres, or it would meet the faces there.
    private const double OffThePoint = 1e-5;

    // The same as a share of how far out the point lies, for single precision holds a place there no better.
    private const double OffFarOut = 8.0 / (1 << 23);

    // A normal that leans no more than this out of the vertical has no direction of its own to turn the rays by.
    private const double Upright = 1e-4;

    // The turn from one ray to the next round the normal that spreads them evenly.
    private static readonly double GoldenAngle = Math.PI * (3 - Math.Sqrt(5));

    /// <summary>
    /// Sends the step's rays from every point over the half of the sky its normal faces, and multiplies red, green and blue
    /// of the first colour layer by the share of them that meet none of the mesh's own faces within the step's distance.
    /// What the fourth number of a colour holds is left alone. Where the faces at a point cancel out, as on a card with two
    /// sides, each of its corners looks the way its own face does; not so a rounded step.
    /// </summary>
    /// <param name="mesh">The mesh, with a colour layer.</param>
    /// <param name="step">How many rays, how far they look, and the darkest a colour gets.</param>
    /// <param name="limits">The limits to hold; <see cref="PolygonLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The mesh with the shade in its colours; the same on any number of processors.</returns>
    /// <exception cref="ArgumentException">The mesh has no colour layer.</exception>
    public static PolygonMesh Shade(
        PolygonMesh mesh,
        ShadeStep step,
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    ) => Shade(mesh, step, limits, new ParallelOptions { CancellationToken = cancellationToken });

    internal static PolygonMesh Shade(PolygonMesh mesh, ShadeStep step, PolygonLimits? limits, ParallelOptions parallel)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(step);
        ArgumentOutOfRangeException.ThrowIfLessThan(step.Rays, 1, nameof(step));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(step.Rays, (limits ?? PolygonLimits.Default).MaxRays, nameof(step));
        if (mesh.Colours.Count == 0)
            throw new ArgumentException("The mesh has no colour layer to shade.", nameof(mesh));
        Vector3[] normals = step.Rounded
            ? NormalSmoothing.AsStored(mesh, false, parallel.CancellationToken)
            : NormalSmoothing.ByPoint(mesh, parallel.CancellationToken);
        (List<(int Point, Vector3 Normal)> looks, int[] lookOf) = Looks(mesh, normals, step, parallel.CancellationToken);
        float[] open = OpenShares(mesh, looks, step, parallel);

        PolygonLayer<Vector4> layer = mesh.Colours[0];
        Vector4[] colours = layer.Values.ToArray();
        for (int i = 0; i < colours.Length; i++)
        {
            Vector4 shaded = Vector4.Clamp(colours[i] * open[lookOf[i]], new Vector4(step.Least), Vector4.One);
            colours[i] = shaded with { W = colours[i].W };
        }

        return mesh.With(colours: [layer with { Values = colours }, .. mesh.Colours.Skip(1)]);
    }

    /// <summary>From where rays go out and which way: each point with its normal, and the corners at points without one.</summary>
    private static (List<(int Point, Vector3 Normal)> Looks, int[] OfCorner) Looks(
        PolygonMesh mesh,
        Vector3[] normals,
        ShadeStep step,
        CancellationToken cancellationToken
    )
    {
        List<(int Point, Vector3 Normal)> looks = [.. normals.Select((normal, point) => (point, normal))];
        int[] ofCorner = mesh.Corners.ToArray();
        // The programs a rounded step follows let the rays of such a point go straight up from the point itself, or wherever
        // rounding left its normal, so that its own faces darken it. The files they made have that in their colours.
        if (step.Rounded)
            return (looks, ofCorner);
        NormalSmoothing.ForCornersWithout(
            mesh,
            corner => normals[mesh.Corners.Span[corner]] == default,
            (corner, normal) =>
            {
                looks.Add((ofCorner[corner], normal));
                ofCorner[corner] = looks.Count - 1;
            },
            cancellationToken
        );
        return (looks, ofCorner);
    }

    /// <summary>For each point and direction the share of its rays that meet nothing.</summary>
    private static float[] OpenShares(
        PolygonMesh mesh,
        List<(int Point, Vector3 Normal)> looks,
        ShadeStep step,
        ParallelOptions parallel
    )
    {
        const int Chunk = 256;
        var faces = MeshSurfaceIndex.Build(mesh.Points, Triangles(mesh, parallel.CancellationToken));
        Double3[] rays = Spread(step.Rays);
        float[] open = new float[looks.Count];
        Parallel.For(
            0,
            (looks.Count + Chunk - 1) / Chunk,
            parallel,
            chunk =>
            {
                int end = Math.Min(looks.Count, (chunk + 1) * Chunk);
                for (int i = chunk * Chunk; i < end; i++)
                {
                    Double3 normal = new Double3(looks[i].Normal).Unit();
                    Vector3 at = mesh.Points.Span[looks[i].Point];
                    Vector3 far = Vector3.Abs(at);
                    double off = Math.Max(OffThePoint, OffFarOut * MathF.Max(far.X, MathF.Max(far.Y, far.Z)));
                    Vector3 from = (new Double3(at) + (normal * off)).ToSingle();
                    if (normal == default)
                        normal = new Double3(0, 0, 1);
                    (Double3 side, Double3 up) = Across(normal);
                    int blocked = 0;
                    foreach (Double3 ray in rays)
                    {
                        Vector3 way = ((side * ray.X) + (up * ray.Y) + (normal * ray.Z)).ToSingle();
                        blocked += faces.Meets(from, way, step.Distance, step.Distance) > 0 ? 1 : 0;
                    }

                    open[i] = (float)(1 - ((double)blocked / rays.Length));
                }
            }
        );
        return open;
    }

    /// <summary>Rays spread evenly over half a sphere around +Z.</summary>
    /// <param name="count">How many.</param>
    /// <param name="fromRim">Whether the first lies nearest to the rim, and not to the middle.</param>
    internal static Double3[] Spread(int count, bool fromRim = false)
    {
        var rays = new Double3[count];
        for (int i = 0; i < count; i++)
        {
            double z = fromRim ? (i + 0.5) / count : 1 - ((i + 0.5) / count);
            double off = Math.Sqrt(Math.Max(0, 1 - (z * z)));
            (double sin, double cos) = Math.SinCos(i * GoldenAngle);
            rays[i] = new Double3(off * cos, off * sin, z);
        }

        return rays;
    }

    /// <summary>Two directions across a normal and each other, the second as near to straight up as it can be.</summary>
    internal static (Double3 Side, Double3 Up) Across(Double3 normal)
    {
        if (Math.Abs(normal.X) + Math.Abs(normal.Y) < Upright)
        {
            // Such a normal's noise still counts: one that looks up and leans to the east by a hair is turned half round.
            var side = new Double3(normal.Z > 0 && double.IsNegative(normal.X) ? 1 : -1, 0, 0);
            return (side, Double3.Cross(normal, side));
        }

        Double3 up = (new Double3(0, 0, 1) - (normal * normal.Z)).Unit();
        return (Double3.Cross(up, normal), up);
    }

    /// <summary>The faces cut into triangles, by the numbers of their points.</summary>
    internal static uint[] Triangles(PolygonMesh mesh, CancellationToken cancellationToken)
    {
        ReadOnlySpan<int> corners = mesh.Corners.Span;
        ReadOnlySpan<Vector3> points = mesh.Points.Span;
        var triangles = new List<uint>(mesh.TriangleCount * 3);
        var cut = new List<int>();
        Span<Vector3> place = stackalloc Vector3[4];
        int first = 0;
        for (int face = 0; face < mesh.Sizes.Length; first += mesh.Sizes.Span[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            int size = mesh.Sizes.Span[face];
            Span<Vector3> own = size <= 4 ? place[..size] : new Vector3[size];
            for (int i = 0; i < size; i++)
                own[i] = points[corners[first + i]];
            cut.Clear();
            PolygonMesh.Cut(own, cut);
            foreach (int corner in cut)
                triangles.Add((uint)corners[first + corner]);
        }

        return [.. triangles];
    }
}
