using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Darkraise.Models.Comparing;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Building;

/// <summary>Several closed shapes that become one skin.</summary>
[Experimental("DRMODEL001")]
internal sealed class MeltShape : Shape
{
    private const string Name = "melt";
    private const int UsualTriangles = 800;
    private const int UsualSmooth = 4;

    private static readonly FormatKey Pieces = new(
        "pieces",
        """[{ "shape": "tube", … }, …]""",
        "Closed shapes that stand deep in each other, each with its shape, that shape's keys and, where wanted, modifiers; no name, no colour, no mirror, no melt in it. Start a finger well inside the palm: one that begins at its edge leaves a slit, which is no fault of the mesh and is not reported."
    );
    private static readonly NumberKey Size = new(
        "size",
        0.05,
        100,
        1.5,
        "The cells the pieces are joined in, in dots. What is thinner than two cells gets lost, and gaps narrower than one close; half the size takes eight times the work."
    );
    private static readonly CountKey Triangles = new(
        "triangles",
        20,
        200_000,
        "800",
        "About how many triangles the skin is brought down to."
    );
    private static readonly NumberKey JoinKey = new(
        "join",
        0,
        100,
        2,
        "How far from the line where two pieces meet the skin is filled up to a soft crease, in dots; 0 leaves a sharp one. Pieces nearer to each other than half of it grow together."
    );
    private static readonly CountKey Smooth = new("smooth", 0, 50, "4", "How often the skin is smoothed; it keeps its size.");

    public static readonly ShapeKind Kind = new(
        new FormatPage(
            Name,
            "Closed shapes melted into one closed skin with soft creases. For a hand of palm and fingers, a foot with its toes, whatever branches.",
            [Pieces, Size, Triangles, JoinKey, Smooth],
            """
            { "name": "hand.L", "shape": "melt", "size": 0.8, "triangles": 500, "pieces": [
              { "shape": "tube", "columns": 12, "path": [[40, 0, 110, 5, 3], [42, 0, 124, 7, 3], [42, 0, 134, 6, 2.5]] },
              { "shape": "tube", "path": [[37, 0, 132, 2], [35, 0, 148, 1.5]] },
              { "shape": "tube", "path": [[42, 0, 132, 2], [42, 0, 151, 1.5]] },
              { "shape": "tube", "path": [[47, 0, 132, 2], [49, 0, 148, 1.5]] },
              { "shape": "tube", "path": [[37, 0, 118, 2.4], [29, -3, 126, 2], [26, -4, 133, 1.4]] } ],
              "modifiers": [{ "kind": "mirror" }] }
            """
        ),
        node => new MeltShape(node)
    );

    private readonly FileNode _node;
    private readonly SkinSpec[] _pieces;
    private readonly double _size;
    private readonly int _triangles;
    private readonly double _join;
    private readonly int _smooth;
    private Surface[]? _made;
    private long _mostPoints = BuildLimits.Default.MaxPoints;

    private MeltShape(FileNode node)
    {
        _node = node;
        _size = Size.Read(node);
        _triangles = Triangles.Read(node) ?? UsualTriangles;
        _join = JoinKey.Read(node);
        _smooth = Smooth.Read(node) ?? UsualSmooth;
        _pieces = [.. Pieces.Need(node).Items(MostSteps, 1).Select(ReadPiece)];
    }

    // The skin has half as many points as triangles; its pieces are made too.
    public override long Points => Math.Max((_triangles / 2) + 2, _pieces.Sum(piece => piece.Points));

    public override bool IsClosed => true;

    public override bool IsRaw => _pieces.Any(piece => piece.Shape.IsRaw);

    public override void Hold(BuildLimits limits, CancellationToken cancellationToken)
    {
        _mostPoints = limits.MaxPoints;
        double cells = MeltField.CellsOf(MakePieces(cancellationToken), _size, _join);
        long most = Math.Min(limits.MaxMeltCells, Array.MaxLength);
        if (cells <= most)
            return;
        double enough = Math.Ceiling(_size * Math.Cbrt(cells / most) * 11) / 10;
        throw new ModelLimitExceededException(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{(Size.Find(_node) ?? _node).Place}: with cells of {_size} dots the melt would have {cells:0} of them, allowed are {most}: take {enough} dots"
            )
        );
    }

    public override Surface Make(Others others, CancellationToken cancellationToken)
    {
        Surface[] pieces = MakePieces(cancellationToken);
        var field = new MeltField(pieces, _size, _join);
        foreach (Surface piece in pieces)
            field.Add(piece, cancellationToken);
        MeltSkin skin = field.Skin(_mostPoints, cancellationToken);
        skin.Smooth(_smooth, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        (Vector3[] points, uint[] corners) = Reduce(skin, cancellationToken);
        return WithPlaces(points, corners, pieces, cancellationToken);
    }

    private Surface[] MakePieces(CancellationToken cancellationToken) =>
        _made ??= [.. _pieces.Select(piece => piece.Make(Others.None, cancellationToken))];

    private (Vector3[] Points, uint[] Corners) Reduce(MeltSkin skin, CancellationToken cancellationToken)
    {
        var mesh = new MeshPrimitive
        {
            Positions = skin.Places.Select(p => p.ToVector()).ToArray(),
            Indices = skin.Corners.ToArray(),
        };
        int triangles = skin.Corners.Count / 3;
        if (triangles > _triangles)
            mesh = Decimator
                .Simplify(
                    new Model { Meshes = [new ModelMesh { Primitives = [mesh] }] },
                    0,
                    (float)_triangles / triangles,
                    cancellationToken
                )
                .Meshes[0]
                .Primitives[0];
        return (mesh.Positions.ToArray(), mesh.Indices.ToArray());
    }

    /// <summary>The skin with each point's place taken from the nearest spot of the pieces.</summary>
    private static Surface WithPlaces(Vector3[] points, uint[] corners, Surface[] pieces, CancellationToken cancellationToken)
    {
        uint[][] sources = [.. pieces.Select(piece => piece.Corners())];
        var nearest = MeshSurfaceIndex.Build([.. pieces.Select((piece, i) => new SurfaceGeometry(piece.Points(), sources[i]))]);
        var along = new double[points.Length];
        var across = new double[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            if (i % 1024 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (nearest.Closest(points[i]) is not SurfaceHit hit)
                continue;
            Surface piece = pieces[hit.Primitive];
            ReadOnlySpan<uint> at = sources[hit.Primitive].AsSpan(3 * hit.Triangle, 3);
            (double a, double b, double c) = (piece.Across[at[0]], piece.Across[at[1]], piece.Across[at[2]]);
            if (piece.IsRing && Math.Max(a, Math.Max(b, c)) - Math.Min(a, Math.Min(b, c)) > 0.5)
            {
                // The face that closes the ring: what lies at its beginning counts as its end.
                a += a < 0.5 ? 1 : 0;
                b += b < 0.5 ? 1 : 0;
                c += c < 0.5 ? 1 : 0;
            }

            across[i] = Weigh(a, b, c, hit.Barycentric);
            if (across[i] >= 1 && piece.IsRing)
                across[i] -= 1;
            along[i] = Weigh(piece.Along[at[0]], piece.Along[at[1]], piece.Along[at[2]], hit.Barycentric);
        }

        var faces = new List<Face>(corners.Length / 3);
        for (int i = 0; i < corners.Length; i += 3)
            faces.Add(new Face((int)corners[i], (int)corners[i + 1], (int)corners[i + 2]));
        // Not a ring, though its pieces are: every point keeps its own place, also where a face joins two pieces.
        return new Surface([.. points.Select(Spot.Of)], along, across, faces, isRing: false);
    }

    private static double Weigh(double a, double b, double c, Vector3 weights) =>
        (a * weights.X) + (b * weights.Y) + (c * weights.Z);

    private static SkinSpec ReadPiece(FileNode node)
    {
        FileNode shape = FigureFormat.PartShape.Need(node);
        if (shape.IsText && shape.String() == Name)
            throw shape.Refuse("a melt cannot be a piece of another: list all pieces in one");
        SkinSpec piece = FigureFile.ReadSkin(node, [FigureFormat.PartShape, FigureFormat.PartModifiers]);
        if (piece.Mirror is not null)
            throw piece.Mirror.Refuse("a piece cannot be mirrored: mirror the whole part");
        if (piece.Needs.FirstOrDefault() is PartRef other)
            throw other.Node.Refuse("a piece of a melt cannot lie on another part: type its places");
        if (!piece.IsClosed)
            throw node.Refuse("only what is closed can melt: leave its lids on or give it thickness");
        return piece;
    }
}
