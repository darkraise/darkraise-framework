using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Building;

/// <summary>
/// What a shape makes and the modifiers work on: points with their place in the shape, and faces between them, wound so
/// that they face outwards in the model.
/// </summary>
[Experimental("DRMODEL001")]
internal sealed class Surface
{
    public Surface(Spot[] places, double[] along, double[] across, List<Face> faces, bool isRing, int rowPoints = 0)
    {
        Places = places;
        Along = along;
        Across = across;
        Faces = faces;
        IsRing = isRing;
        RowPoints = rowPoints;
    }

    /// <summary>Every point's place on the figure.</summary>
    public Spot[] Places { get; }

    /// <summary>How far down the shape a point lies, from 0 at its first row to 1 at its last.</summary>
    public double[] Along { get; }

    /// <summary>How far through its row a point lies, from 0 to 1; in a ring its first point is at 0, and 1 is that point again.</summary>
    public double[] Across { get; }

    public List<Face> Faces { get; }

    /// <summary>Whether rows go round, so that <see cref="Across"/> jumps from its end to its beginning.</summary>
    public bool IsRing { get; }

    /// <summary>The points of a row, rows lying one after the other from the first point on; 0 when the surface has no rows.</summary>
    public int RowPoints { get; }

    /// <summary>The number of points <see cref="OfGrid"/> makes.</summary>
    public static long CountOf(long rows, long columns, bool lids) => (rows * columns) + (lids ? 2 : 0);

    /// <summary>
    /// A sheet of rows of points. A ring is wound outwards by itself; any other sheet faces the one who sees the rows go
    /// down and the points go to the right.
    /// </summary>
    /// <param name="places">The points, row by row.</param>
    /// <param name="columns">The points of a row.</param>
    /// <param name="isRing">Whether the last point of a row meets the first.</param>
    /// <param name="lids">Whether a ring's two ends are closed.</param>
    /// <param name="along">How far down each row lies, from 0 to 1; even steps when null.</param>
    /// <param name="across">How far through a row each of its points lies; even steps when null.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static Surface OfGrid(
        Spot[] places,
        int columns,
        bool isRing,
        bool lids,
        double[]? along,
        double[]? across,
        CancellationToken cancellationToken
    )
    {
        int rows = places.Length / columns;
        int count = places.Length + (lids ? 2 : 0);
        var all = new Spot[count];
        places.CopyTo(all, 0);
        var alongs = new double[count];
        var acrosses = new double[count];
        var faces = new List<Face>(((rows - 1) * columns) + (lids ? 2 * columns : 0));
        int steps = isRing ? columns : columns - 1;
        for (int row = 0; row < rows; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int column = 0; column < columns; column++)
            {
                int at = (row * columns) + column;
                alongs[at] = along?[row] ?? (double)row / (rows - 1);
                acrosses[at] = across?[column] ?? (double)column / steps;
                if (row + 1 == rows || column == steps)
                    continue;
                int next = (row * columns) + ((column + 1) % columns);
                faces.Add(new Face(at, at + columns, next + columns, next));
            }
        }

        if (lids)
        {
            for (int end = 0; end < 2; end++)
            {
                int first = end == 0 ? 0 : (rows - 1) * columns;
                int middle = places.Length + end;
                all[middle] = MiddleOf(places.AsSpan(first, columns));
                alongs[middle] = end;
                acrosses[middle] = 0.5;
                for (int column = 0; column < columns; column++)
                {
                    int a = first + column;
                    int b = first + ((column + 1) % columns);
                    faces.Add(end == 0 ? new Face(a, b, middle) : new Face(b, a, middle));
                }
            }
        }

        var surface = new Surface(all, alongs, acrosses, faces, isRing, columns);
        if (isRing && VolumeOf(places, columns) < 0)
            surface.Turn();
        return surface;
    }

    /// <summary>
    /// Whether a triangle closes the ring: of its points at 0 then counts that they are the first ones again, at 1.
    /// </summary>
    public bool ClosesTheRing(int a, int b, int c) =>
        IsRing
        && Math.Min(Across[a], Math.Min(Across[b], Across[c])) == 0
        && Math.Max(Across[a], Math.Max(Across[b], Across[c])) > 0.5;

    /// <summary>The same faces between other places.</summary>
    public Surface With(Spot[] places) => new(places, Along, Across, Faces, IsRing, RowPoints);

    /// <summary>The surface made to a wall: a second skin <paramref name="by"/> dots inside this one, and edges between them.</summary>
    public Surface Thicken(double by, CancellationToken cancellationToken)
    {
        int count = Places.Length;
        Spot[] outward = Normals(cancellationToken);
        var places = new Spot[count * 2];
        for (int i = 0; i < count; i++)
        {
            places[i] = Places[i];
            places[i + count] = Places[i] - (outward[i] * by);
        }

        var faces = new List<Face>(Faces.Count * 2);
        faces.AddRange(Faces);
        faces.AddRange(Faces.Select(face => face.Moved(count).Turned()));
        foreach ((int from, int to) in OpenEdges(cancellationToken))
            faces.Add(new Face(to, from, from + count, to + count));

        var thick = new Surface(places, [.. Along, .. Along], [.. Across, .. Across], faces, IsRing);
        if (by < 0)
            thick.Turn();
        return thick;
    }

    /// <summary>The surface on the figure's other side.</summary>
    public Surface Mirror() =>
        new(
            [.. Places.Select(place => place with { X = -place.X })],
            Along,
            Across,
            [.. Faces.Select(face => face.Turned())],
            IsRing,
            RowPoints
        );

    /// <summary>The faces as triangles, each four-sided one cut along its shorter diagonal.</summary>
    public IEnumerable<(int A, int B, int C)> Triangles()
    {
        foreach (Face face in Faces)
        {
            if (face.D < 0)
            {
                yield return (face.A, face.B, face.C);
                continue;
            }

            double straight = (Places[face.C] - Places[face.A]).Length;
            double other = (Places[face.D] - Places[face.B]).Length;
            if (straight <= other * (1 + 1e-9))
            {
                yield return (face.A, face.B, face.C);
                yield return (face.A, face.C, face.D);
            }
            else
            {
                yield return (face.A, face.B, face.D);
                yield return (face.B, face.C, face.D);
            }
        }
    }

    /// <summary>The points of <see cref="Triangles"/>, three for each.</summary>
    public uint[] Corners() => [.. Triangles().SelectMany(t => new[] { (uint)t.A, (uint)t.B, (uint)t.C })];

    /// <summary>The places as vectors.</summary>
    public Vector3[] Points() => [.. Places.Select(place => place.ToVector())];

    /// <summary>The direction the surface faces at every point, each face weighted by its angle there.</summary>
    public Spot[] Normals(CancellationToken cancellationToken)
    {
        var normals = new Spot[Places.Length];
        int done = 0;
        foreach ((int a, int b, int c) in Triangles())
        {
            if (done++ % 4096 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            Spot facing = Spot.Outward(Places[a], Places[b], Places[c]).Unit();
            normals[a] += facing * AngleAt(Places[a], Places[b], Places[c]);
            normals[b] += facing * AngleAt(Places[b], Places[c], Places[a]);
            normals[c] += facing * AngleAt(Places[c], Places[a], Places[b]);
        }

        for (int i = 0; i < normals.Length; i++)
            normals[i] = normals[i].Unit();
        return normals;
    }

    /// <summary>The angle of a triangle at <paramref name="corner"/>, in radians.</summary>
    public static double AngleAt(Spot corner, Spot next, Spot last)
    {
        Spot a = (next - corner).Unit();
        Spot b = (last - corner).Unit();
        return a == default || b == default ? 0 : Math.Acos(Math.Clamp(Spot.Dot(a, b), -1, 1));
    }

    /// <summary>Turns every face, so that the surface faces the other way.</summary>
    public void Turn()
    {
        for (int i = 0; i < Faces.Count; i++)
            Faces[i] = Faces[i].Turned();
    }

    /// <summary>The edges only one face has, in that face's direction and in the order of the faces.</summary>
    private List<(int From, int To)> OpenEdges(CancellationToken cancellationToken)
    {
        var edges = new Dictionary<(int, int), int>();
        foreach ((int from, int to) in Faces.SelectMany(face => face.Edges()))
        {
            (int, int) key = (Math.Min(from, to), Math.Max(from, to));
            edges[key] = edges.GetValueOrDefault(key) + 1;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return
        [
            .. Faces
                .SelectMany(face => face.Edges())
                .Where(edge => edges[(Math.Min(edge.From, edge.To), Math.Max(edge.From, edge.To))] == 1),
        ];
    }

    private static Spot MiddleOf(ReadOnlySpan<Spot> places)
    {
        Spot sum = default;
        foreach (Spot place in places)
            sum += place;
        return sum * (1.0 / places.Length);
    }

    /// <summary>Six times the volume of a ring with both ends closed; below 0 when <see cref="OfGrid"/>'s winding faces inwards.</summary>
    private static double VolumeOf(Spot[] places, int columns)
    {
        Spot origin = MiddleOf(places);
        double volume = 0;
        for (int row = 0; row + 1 < places.Length / columns; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                Spot a = places[(row * columns) + column] - origin;
                Spot d = places[(row * columns) + ((column + 1) % columns)] - origin;
                Spot b = places[((row + 1) * columns) + column] - origin;
                Spot c = places[((row + 1) * columns) + ((column + 1) % columns)] - origin;
                volume -= Spot.Dot(a, Spot.Cross(b, c)) + Spot.Dot(a, Spot.Cross(c, d));
            }
        }

        for (int end = 0; end < 2; end++)
        {
            ReadOnlySpan<Spot> ring = places.AsSpan(end == 0 ? 0 : places.Length - columns, columns);
            Spot middle = MiddleOf(ring) - origin;
            for (int column = 0; column < columns; column++)
            {
                Spot a = ring[column] - origin;
                Spot b = ring[(column + 1) % columns] - origin;
                volume -= Spot.Dot(middle, end == 0 ? Spot.Cross(a, b) : Spot.Cross(b, a));
            }
        }

        return volume;
    }
}

/// <summary>A face of three points, or of four when <paramref name="D"/> is not below 0.</summary>
[Experimental("DRMODEL001")]
internal readonly record struct Face(int A, int B, int C, int D = -1)
{
    public Face Turned() => D < 0 ? new Face(A, C, B) : new Face(A, D, C, B);

    public Face Moved(int by) => new(A + by, B + by, C + by, D < 0 ? D : D + by);

    public int[] Corners() => D < 0 ? [A, B, C] : [A, B, C, D];

    public IEnumerable<(int From, int To)> Edges()
    {
        yield return (A, B);
        yield return (B, C);
        if (D < 0)
        {
            yield return (C, A);
            yield break;
        }

        yield return (C, D);
        yield return (D, A);
    }
}
