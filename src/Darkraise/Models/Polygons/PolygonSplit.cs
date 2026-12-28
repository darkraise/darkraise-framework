using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Models.Polygons;

/// <summary>Takes one of several things that stand in a row out of a <see cref="PolygonMesh"/>.</summary>
[Experimental("DRMODEL001")]
internal static class PolygonSplit
{
    /// <summary>The most parts a row is cut into.</summary>
    public const int MostParts = 64;

    // Points closer than this share of the mesh's longest side hang together.
    private const float Together = 0.0005f;

    // A piece of so many faces or fewer is a crumb: it goes with the nearest part and tells nothing about the row.
    private const int Crumb = 16;

    /// <summary>Faces that hang together by their edges: their middle, the mean of their points, and how many there are.</summary>
    private sealed class Piece
    {
        public Double3 Sum;
        public int Points;
        public int Faces;
        public double From = double.PositiveInfinity;
        public double To = double.NegativeInfinity;
        public int Part;

        public Double3 Middle => Sum * (1.0 / Points);
    }

    public static PolygonMesh Split(PolygonMesh mesh, SplitStep step, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentOutOfRangeException.ThrowIfLessThan(step.Parts, 1, nameof(step));
        ArgumentOutOfRangeException.ThrowIfNegative(step.Part, nameof(step));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(step.Part, step.Parts, nameof(step));
        mesh.Check();
        int[] stands = PolygonWeld.Join(mesh, Together * mesh.Largest(), cancellationToken);
        (int[] pieceOf, Piece[] pieces) = Pieces(mesh, stands);
        Piece[] large = [.. pieces.Where(piece => piece.Faces > Crumb)];
        if (large.Length < step.Parts)
            throw new MalformedFileException(
                $"{large.Length} parts of more than {Crumb} faces are there, {step.Parts} are asked for"
            );

        Double3 row = RowOf(large);
        large = [.. large.OrderBy(piece => Double3.Dot(piece.Middle, row))];
        Assign(large, step.Parts, row);
        CheckApart(mesh, stands, pieceOf, pieces, row, step.Parts);
        foreach (Piece crumb in pieces.Where(piece => piece.Faces <= Crumb))
        {
            cancellationToken.ThrowIfCancellationRequested();
            crumb.Part = large.MinBy(piece => Distance(piece.Middle, crumb.Middle))!.Part;
        }

        return PartOf(mesh, pieceOf, pieces, step.Part);
    }

    /// <summary>The piece of each face, and the pieces.</summary>
    private static (int[] PieceOf, Piece[] Pieces) Pieces(PolygonMesh mesh, int[] stands)
    {
        ReadOnlySpan<int> corners = mesh.Corners.Span;
        ReadOnlySpan<int> sizes = mesh.Sizes.Span;
        int[] parent = [.. Enumerable.Range(0, sizes.Length)];
        var faceAt = new Dictionary<(int, int), int>(corners.Length);
        int first = 0;
        for (int face = 0; face < sizes.Length; first += sizes[face++])
        {
            for (int i = 0; i < sizes[face]; i++)
            {
                (int a, int b) = (stands[corners[first + i]], stands[corners[first + ((i + 1) % sizes[face])]]);
                if (a != b && !faceAt.TryAdd((Math.Min(a, b), Math.Max(a, b)), face))
                    parent[Root(face)] = Root(faceAt[(Math.Min(a, b), Math.Max(a, b))]);
            }
        }

        var numbers = new Dictionary<int, int>();
        var pieces = new List<Piece>();
        int[] pieceOf = new int[sizes.Length];
        var counted = new HashSet<(int Piece, int Point)>();
        first = 0;
        for (int face = 0; face < pieceOf.Length; first += sizes[face++])
        {
            int root = Root(face);
            if (!numbers.TryGetValue(root, out int number))
            {
                numbers[root] = number = pieces.Count;
                pieces.Add(new Piece());
            }

            pieceOf[face] = number;
            pieces[number].Faces++;
            foreach (int corner in corners.Slice(first, sizes[face]))
            {
                if (!counted.Add((number, stands[corner])))
                    continue;
                pieces[number].Sum += new Double3(mesh.Points.Span[stands[corner]]);
                pieces[number].Points++;
            }
        }

        return (pieceOf, [.. pieces]);

        int Root(int face)
        {
            while (parent[face] != face)
                face = parent[face] = parent[parent[face]];
            return face;
        }
    }

    /// <summary>
    /// The level line the middles lie along best, a direction of length 1. It points to where the larger of its two numbers
    /// grows, so a row that is turned a little keeps its order.
    /// </summary>
    private static Double3 RowOf(Piece[] pieces)
    {
        double x = pieces.Average(piece => piece.Middle.X);
        double y = pieces.Average(piece => piece.Middle.Y);
        double xx = pieces.Sum(piece => (piece.Middle.X - x) * (piece.Middle.X - x));
        double yy = pieces.Sum(piece => (piece.Middle.Y - y) * (piece.Middle.Y - y));
        double xy = pieces.Sum(piece => (piece.Middle.X - x) * (piece.Middle.Y - y));
        (double sin, double cos) = Math.SinCos(Math.Atan2(2 * xy, xx - yy) / 2);
        double larger = Math.Abs(cos) >= Math.Abs(sin) ? cos : sin;
        return new Double3(cos, sin, 0) * (larger < 0 ? -1 : 1);
    }

    /// <summary>Cuts the row at the widest gaps between the middles of neighbours.</summary>
    private static void Assign(Piece[] row, int parts, Double3 along)
    {
        HashSet<int> cuts =
        [
            .. Enumerable
                .Range(1, row.Length - 1)
                .OrderByDescending(i => Double3.Dot(row[i].Middle - row[i - 1].Middle, along))
                .Take(parts - 1),
        ];
        int part = 0;
        for (int i = 0; i < row.Length; i++)
        {
            part += cuts.Contains(i) ? 1 : 0;
            row[i].Part = part;
        }
    }

    private static void CheckApart(PolygonMesh mesh, int[] stands, int[] pieceOf, Piece[] pieces, Double3 row, int parts)
    {
        int first = 0;
        for (int face = 0; face < pieceOf.Length; first += mesh.Sizes.Span[face++])
        {
            Piece piece = pieces[pieceOf[face]];
            foreach (int corner in mesh.Corners.Span.Slice(first, mesh.Sizes.Span[face]))
            {
                double at = Double3.Dot(new Double3(mesh.Points.Span[stands[corner]]), row);
                piece.From = Math.Min(piece.From, at);
                piece.To = Math.Max(piece.To, at);
            }
        }

        double end = double.NegativeInfinity;
        for (int part = 0; part < parts; part++)
        {
            Piece[] own = [.. pieces.Where(piece => piece.Faces > Crumb && piece.Part == part)];
            if (own.Min(piece => piece.From) <= end)
                throw new MalformedFileException($"the parts {part - 1} and {part} overlap along the row");
            end = own.Max(piece => piece.To);
        }
    }

    private static PolygonMesh PartOf(PolygonMesh mesh, int[] pieceOf, Piece[] pieces, int part)
    {
        var made = new FacesMade(mesh.Corners.Length / pieces.Length);
        int first = 0;
        for (int face = 0; face < pieceOf.Length; first += mesh.Sizes.Span[face++])
        {
            if (pieces[pieceOf[face]].Part == part)
                made.Add([.. Enumerable.Range(first, mesh.Sizes.Span[face])], face);
        }

        return made.Of(mesh);
    }

    private static double Distance(Double3 a, Double3 b) => Double3.Dot(a - b, a - b);
}
