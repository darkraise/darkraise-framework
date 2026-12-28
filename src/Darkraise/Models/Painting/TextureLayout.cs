using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Painting;

/// <summary>
/// Gives every triangle of a model a place of its own on one square sheet, so that a picture can be painted for it. The
/// surface is taken apart where it turns away, laid flat, and packed with a gap between the pieces.
/// </summary>
/// <remarks>The same model gives the same layout. Lengths on the sheet are the same share of lengths on the model everywhere, but where a piece leans away and where more detail was asked for.</remarks>
[Experimental("DRMODEL001")]
public sealed class TextureLayout
{
    /// <summary>The side of a sheet when none is given.</summary>
    public const int UsualSize = 2048;

    /// <summary>The smallest side.</summary>
    public const int LeastSize = 64;

    /// <summary>The largest side.</summary>
    public const int MostSize = 8192;

    /// <summary>The texels of a packed cell; <see cref="SheetPacking.Gap"/> of them lie at least between two pieces.</summary>
    internal const int Cell = 4;

    /// <summary>The cell for a surface that falls into hundreds of crumbs, of which wider gaps would take most of the sheet.</summary>
    internal const int FineCell = 2;

    /// <summary>How much smaller each try to pack is than the one before.</summary>
    private const double Step = 0.975;

    /// <summary>The tries made side by side.</summary>
    private const int Batch = 16;

    /// <summary>The smallest share of <see cref="Start"/> that is tried: below it the sheet is all gaps.</summary>
    private const double Least = 0.02;

    /// <summary>The share of a sheet the pieces would cover in the first try.</summary>
    private const double Start = 0.8;

    /// <summary>The farthest a corner may lie from the origin to be laid out, in metres.</summary>
    private const float Farthest = 1e9f;

    private TextureLayout() { }

    /// <summary>
    /// The model with the layout as its first texture coordinate set. The sets it had follow after it, and its materials
    /// still find theirs. Points where two pieces meet are there once for each.
    /// </summary>
    public required Model Model { get; init; }

    /// <summary>The side of the sheet in texels.</summary>
    public required int Size { get; init; }

    /// <summary>The number of pieces.</summary>
    public required int Pieces { get; init; }

    /// <summary>How many texels one metre of a mesh gets where it lies flat and has no more detail than usual.</summary>
    public required double TexelsPerMetre { get; init; }

    /// <summary>The share of the sheet that triangles cover, 0 to 1.</summary>
    public required double Used { get; init; }

    /// <summary>For every texel, row by row, the triangle whose place holds its middle, or -1; counted as <see cref="FirstTriangles"/> has it.</summary>
    internal int[] Owners { get; init; } = [];

    /// <summary>For every mesh the number of the first triangle of each of its primitives.</summary>
    internal int[][] FirstTriangles { get; init; } = [];

    /// <summary>Lays out a model.</summary>
    /// <param name="model">The model.</param>
    /// <param name="size">The side of the sheet in texels, from <see cref="LeastSize"/> to <see cref="MostSize"/>, a multiple of 4.</param>
    /// <param name="details">
    /// How many times its usual length a mesh gets on the sheet, by the mesh's index, from 0.01 to 100; 1 for a mesh that is not
    /// in it.
    /// </param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The layout.</returns>
    /// <exception cref="ArgumentException">The model draws nothing.</exception>
    /// <exception cref="ModelLimitExceededException">The surface falls into too many pieces for the sheet.</exception>
    public static TextureLayout Of(
        Model model,
        int size = UsualSize,
        IReadOnlyDictionary<int, double>? details = null,
        CancellationToken cancellationToken = default
    ) => Of(model, size, details, Cell, cancellationToken);

    /// <summary>Lays out a model with <see cref="Cell"/> or <see cref="FineCell"/>.</summary>
    internal static TextureLayout Of(
        Model model,
        int size,
        IReadOnlyDictionary<int, double>? details,
        int cell,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, LeastSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(size, MostSize);
        ArgumentOutOfRangeException.ThrowIfNotEqual(size % Cell, 0, nameof(size));
        foreach ((int mesh, double detail) in details ?? new Dictionary<int, double>())
            if (!(detail is >= 0.01 and <= 100))
                throw new ArgumentOutOfRangeException(
                    nameof(details),
                    $"The detail of mesh {mesh} is {detail}, allowed is 0.01 to 100."
                );

        (Vector3[] corners, int[] points, double[] detailOf, int[][] first) = Gather(model, details, cancellationToken);
        if (corners.Length == 0)
            throw new ArgumentException("The model draws nothing.", nameof(model));
        var surface = new FlatPieces(corners, points, detailOf, cancellationToken);
        List<FlatPiece> pieces = surface.TakeApart(cancellationToken);
        PackedSheet sheet = Pack(surface, pieces, size, cell, cancellationToken);

        var owners = new int[size * size];
        Array.Fill(owners, -1);
        // Two pieces never share a texel, so each writes only its own.
        Parallel.ForEach(
            sheet.Pieces,
            new ParallelOptions { CancellationToken = cancellationToken },
            placed => placed.Own(owners, size)
        );
        return new TextureLayout
        {
            Model = Rebuild(model, sheet, first, size, cancellationToken),
            Size = size,
            Pieces = sheet.Pieces.Count,
            TexelsPerMetre = sheet.Scale,
            Used = (double)sheet.Pieces.Sum(placed => (long)placed.Texels) / owners.Length,
            Owners = owners,
            FirstTriangles = first,
        };
    }

    /// <summary>
    /// All triangles of all meshes, with the points two of them share told by their place. One with a corner that has no
    /// place gets a dot of its own, as one without area does, so that it does not spoil the others' scale.
    /// </summary>
    private static (Vector3[] Corners, int[] Points, double[] Details, int[][] First) Gather(
        Model model,
        IReadOnlyDictionary<int, double>? details,
        CancellationToken cancellationToken
    )
    {
        long all = model.Meshes.Sum(mesh => mesh.Primitives.Sum(primitive => (long)primitive.Indices.Length / 3));
        if (all * 3 > Array.MaxLength)
            throw new ModelLimitExceededException($"the model has {all} triangles, too many for one sheet");
        var corners = new Vector3[all * 3];
        var points = new int[all * 3];
        var detailOf = new double[all];
        var first = new int[model.Meshes.Count][];
        int at = 0;
        int known = 0;
        for (int m = 0; m < first.Length; m++)
        {
            IReadOnlyList<MeshPrimitive> primitives = model.Meshes[m].Primitives;
            double detail = details?.GetValueOrDefault(m, 1) ?? 1;
            first[m] = new int[primitives.Count];
            var numbers = new Dictionary<Vector3, int>();
            for (int p = 0; p < primitives.Count; p++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                first[m][p] = at / 3;
                ReadOnlySpan<Vector3> positions = primitives[p].Positions.Span;
                var numberOf = new int[positions.Length];
                for (int i = 0; i < positions.Length; i++)
                {
                    if (!numbers.TryGetValue(positions[i], out numberOf[i]))
                        numbers.Add(positions[i], numberOf[i] = known++);
                }

                ReadOnlySpan<uint> indices = primitives[p].Indices.Span;
                for (int i = 0; i < indices.Length / 3 * 3; i++, at++)
                {
                    corners[at] = positions[(int)indices[i]];
                    points[at] = numberOf[indices[i]];
                    detailOf[at / 3] = detail;
                    if (i % 3 == 2 && !(HasPlace(corners[at]) && HasPlace(corners[at - 1]) && HasPlace(corners[at - 2])))
                    {
                        corners.AsSpan(at - 2, 3).Clear();
                        (points[at - 2], points[at - 1], points[at]) = (known++, known++, known++);
                    }
                }
            }
        }

        return (corners, points, detailOf, first);

        // Not so for a place that is no number, or so far out that lengths and areas are none.
        static bool HasPlace(Vector3 at) =>
            Vector3.Abs(at) is var far && far.X <= Farthest && far.Y <= Farthest && far.Z <= Farthest;
    }

    /// <summary>The largest scale at which all pieces find a place.</summary>
    private static PackedSheet Pack(
        FlatPieces surface,
        List<FlatPiece> pieces,
        int size,
        int cell,
        CancellationToken cancellationToken
    )
    {
        int cells = size / cell;
        double area = pieces.Sum(piece => piece.Area);
        double longest = pieces.Max(piece => piece.Size.Y * piece.Detail);
        // Without area all are points and lines, which any scale lays beside each other.
        double start = area > 0 ? Math.Sqrt(Start * size * size / area) : 1;
        if (longest > 0)
            start = Math.Min(start, size / longest);
        var options = new ParallelOptions { CancellationToken = cancellationToken };
        double share = 1;
        // Every piece needs a cell, and the gap to the next one.
        long most = (cells + SheetPacking.Gap) / (1 + SheetPacking.Gap);
        while (share >= Least && pieces.Count <= most * most)
        {
            var tries = new PackedSheet?[Batch];
            double from = share;
            Parallel.For(
                0,
                Batch,
                options,
                i => tries[i] = PackedSheet.Try(surface, pieces, start * from * Math.Pow(Step, i), size, cell, cancellationToken)
            );
            if (Array.Find(tries, sheet => sheet is not null) is PackedSheet largest)
                return largest;
            share *= Math.Pow(Step, Batch);
        }

        throw new ModelLimitExceededException(
            $"the surface falls into {pieces.Count} pieces, too many for a sheet of {size} by {size} texels: give a larger sheet or fewer parts"
        );
    }

    /// <summary>The model with the layout in it: a point used by two pieces is there twice.</summary>
    private static Model Rebuild(Model model, PackedSheet sheet, int[][] first, int size, CancellationToken cancellationToken)
    {
        int triangles = 0;
        foreach (ModelMesh mesh in model.Meshes)
        foreach (MeshPrimitive primitive in mesh.Primitives)
            triangles += primitive.Indices.Length / 3;
        var pieceOf = new int[triangles];
        var placeOf = new Vector2[triangles * 3];
        for (int i = 0; i < sheet.Pieces.Count; i++)
        {
            PlacedPiece placed = sheet.Pieces[i];
            for (int t = 0; t < placed.Triangles.Length; t++)
            {
                int triangle = placed.Triangles[t];
                pieceOf[triangle] = i;
                for (int c = 0; c < 3; c++)
                    placeOf[(triangle * 3) + c] = placed.CoordinateOf((t * 3) + c, size);
            }
        }

        var meshes = new ModelMesh[model.Meshes.Count];
        for (int m = 0; m < meshes.Length; m++)
        {
            ModelMesh old = model.Meshes[m];
            var primitives = new MeshPrimitive[old.Primitives.Count];
            for (int p = 0; p < primitives.Length; p++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                primitives[p] = Rebuild(old.Primitives[p], first[m][p], pieceOf, placeOf);
            }

            meshes[m] = new ModelMesh
            {
                Name = old.Name,
                Primitives = primitives,
                TargetNames = old.TargetNames,
                Weights = old.Weights,
            };
        }

        return new ModelEdit(model) { Meshes = meshes, Materials = [.. model.Materials.Select(MoveSets)] }.Build();
    }

    private static MeshPrimitive Rebuild(MeshPrimitive old, int first, int[] pieceOf, Vector2[] placeOf)
    {
        ReadOnlySpan<uint> indices = old.Indices.Span;
        var renumbered = new uint[indices.Length / 3 * 3];
        var numbers = new Dictionary<(uint Point, int Piece), uint>();
        var from = new List<int>();
        var places = new List<Vector2>();
        for (int i = 0; i < renumbered.Length; i++)
        {
            int triangle = first + (i / 3);
            (uint, int) key = (indices[i], pieceOf[triangle]);
            if (!numbers.TryGetValue(key, out uint number))
            {
                number = (uint)from.Count;
                numbers.Add(key, number);
                from.Add((int)indices[i]);
                places.Add(placeOf[(triangle * 3) + (i % 3)]);
            }

            renumbered[i] = number;
        }

        return new MeshPrimitive
        {
            Positions = Pick(old.Positions),
            Normals = Pick(old.Normals),
            Tangents = Pick(old.Tangents),
            TexCoords = [places.ToArray(), .. old.TexCoords.Select(Pick)],
            Colors = Pick(old.Colors),
            Influences = Pick(old.Influences),
            Indices = renumbered,
            Material = old.Material,
            Targets =
            [
                .. old.Targets.Select(target => new MorphTarget
                {
                    PositionDeltas = Pick(target.PositionDeltas),
                    NormalDeltas = Pick(target.NormalDeltas),
                    TangentDeltas = Pick(target.TangentDeltas),
                }),
            ],
        };

        ReadOnlyMemory<T> Pick<T>(ReadOnlyMemory<T> values)
        {
            if (values.IsEmpty)
                return values;
            var picked = new T[from.Count];
            for (int i = 0; i < picked.Length; i++)
                picked[i] = values.Span[from[i]];
            return picked;
        }
    }

    private static ModelMaterial MoveSets(ModelMaterial material)
    {
        return material with
        {
            BaseColorTexture = Next(material.BaseColorTexture),
            MetallicRoughnessTexture = Next(material.MetallicRoughnessTexture),
            NormalTexture = Next(material.NormalTexture),
            OcclusionTexture = Next(material.OcclusionTexture),
            EmissiveTexture = Next(material.EmissiveTexture),
        };

        static TextureSlot? Next(TextureSlot? slot) => slot is { } old ? old with { TexCoord = old.TexCoord + 1 } : null;
    }
}
