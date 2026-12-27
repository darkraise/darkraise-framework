using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Models.Wavefront;

namespace Darkraise.Models.Polygons;

/// <summary>
/// A mesh of faces with any number of corners, as a modelling tool holds it: metres, Z up. Faces share points; what
/// belongs to a face's corner (UVs, colours, normals) is kept for each corner, face after face.
/// <see cref="PolygonMeshFile"/> reads and writes it.
/// </summary>
[Experimental("DRMODEL001")]
public sealed class PolygonMesh
{
    /// <summary>The mesh's name.</summary>
    public required string Name { get; init; }

    /// <summary>The points.</summary>
    public required ReadOnlyMemory<Vector3> Points { get; init; }

    /// <summary>How many corners each face has, three at least.</summary>
    public required ReadOnlyMemory<int> Sizes { get; init; }

    /// <summary>The point of each corner, face after face, counter-clockwise seen from outside.</summary>
    public required ReadOnlyMemory<int> Corners { get; init; }

    /// <summary>The materials.</summary>
    public required IReadOnlyList<PolygonMaterial> Materials { get; init; }

    /// <summary>The material of each face, or empty when all have the first.</summary>
    public ReadOnlyMemory<int> FaceMaterials { get; init; }

    /// <summary>The UV layers, a value for each corner; (0, 0) is the picture's lower left corner.</summary>
    public IReadOnlyList<PolygonLayer<Vector2>> Uvs { get; init; } = [];

    /// <summary>The colour layers, a value for each corner: linear red, green and blue, and what the fourth is used for.</summary>
    public IReadOnlyList<PolygonLayer<Vector4>> Colours { get; init; } = [];

    /// <summary>The normal of each corner, or empty while nobody has set them.</summary>
    public ReadOnlyMemory<Vector3> Normals { get; init; }

    /// <summary>The marks on faces, which go with their faces through every step.</summary>
    public IReadOnlyList<PolygonMark> Marks { get; init; } = [];

    /// <summary>The empty nodes that hang on the mesh.</summary>
    public IReadOnlyList<PolygonNode> Nodes { get; init; } = [];

    /// <summary>How many triangles the faces make.</summary>
    public int TriangleCount => Corners.Length - (2 * Sizes.Length);

    /// <summary>The mesh as a <see cref="Model"/> to draw or to measure: triangles, Y up, a node for each node here.</summary>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The model; its vertices are the corners, so none is shared by two faces.</returns>
    public Model ToModel(CancellationToken cancellationToken = default)
    {
        Check();
        var primitives = new List<MeshPrimitive>();
        for (int material = 0; material < Materials.Count; material++)
        {
            if (PrimitiveOf(material, cancellationToken) is MeshPrimitive primitive)
                primitives.Add(primitive);
        }

        var root = new ModelNode
        {
            Name = Name,
            Mesh = 0,
            Children = [.. Enumerable.Range(1, Nodes.Count)],
        };
        return new Model
        {
            Nodes = [root, .. Nodes.Select(ToModelNode)],
            SceneRoots = [0],
            Meshes = [new ModelMesh { Name = Name, Primitives = primitives }],
            Materials =
            [
                .. Materials.Select(m => new ModelMaterial
                {
                    Name = m.Name,
                    BaseColorFactor = new Vector4(m.Colour, 1),
                    MetallicFactor = 0,
                    DoubleSided = true,
                }),
            ],
        };
    }

    /// <summary>Refuses arrays that do not fit each other, which the steps and the writers rely on.</summary>
    /// <exception cref="ArgumentException">An array has another length than the others ask for, or names what is not there.</exception>
    internal void Check()
    {
        ReadOnlySpan<int> sizes = Sizes.Span;
        long corners = 0;
        foreach (int size in sizes)
        {
            Need(size >= 3, nameof(Sizes), "a face has three corners at least");
            corners += size;
        }

        Need(corners == Corners.Length, nameof(Corners), $"the faces have {corners} corners, here are {Corners.Length}");
        foreach (int point in Corners.Span)
            Need((uint)point < (uint)Points.Length, nameof(Corners), $"there is no point {point}");
        Need(
            FaceMaterials.Length == 0 || FaceMaterials.Length == sizes.Length,
            nameof(FaceMaterials),
            "one for each face, or none"
        );
        Need(Materials.Count > 0, nameof(Materials), "one at least is needed");
        foreach (int material in FaceMaterials.Span)
            Need((uint)material < (uint)Materials.Count, nameof(FaceMaterials), $"there is no material {material}");
        Need(Uvs.All(layer => layer.Values.Length == corners), nameof(Uvs), "a layer has one value for each corner");
        Need(Colours.All(layer => layer.Values.Length == corners), nameof(Colours), "a layer has one value for each corner");
        Need(Normals.Length == 0 || Normals.Length == corners, nameof(Normals), "one for each corner, or none");
        Need(Marks.All(mark => mark.Faces.Length == Sizes.Length), nameof(Marks), "a mark has one flag for each face");

        static void Need(bool holds, string where, string what)
        {
            if (!holds)
                throw new ArgumentException($"The mesh's {where} do not fit: {what}.");
        }
    }

    /// <summary>The same mesh with other normals or other colours.</summary>
    internal PolygonMesh With(ReadOnlyMemory<Vector3>? normals = null, IReadOnlyList<PolygonLayer<Vector4>>? colours = null) =>
        new()
        {
            Name = Name,
            Points = Points,
            Sizes = Sizes,
            Corners = Corners,
            Materials = Materials,
            FaceMaterials = FaceMaterials,
            Uvs = Uvs,
            Colours = colours ?? Colours,
            Normals = normals ?? Normals,
            Marks = Marks,
            Nodes = Nodes,
        };

    /// <summary>
    /// The corners, counted from the face's first, of the triangles a face is cut into. A square is cut from its first
    /// corner to its third, or the other way where that would fold it.
    /// </summary>
    internal static void Cut(ReadOnlySpan<Vector3> face, List<int> triangles)
    {
        if (face.Length != 4)
        {
            ObjTriangulator.Triangulate(face, triangles);
            return;
        }

        Vector3 across = face[2] - face[0];
        bool folds = Vector3.Dot(Vector3.Cross(face[1] - face[0], across), Vector3.Cross(across, face[3] - face[0])) < 0;
        triangles.AddRange(folds ? [0, 1, 3, 1, 2, 3] : [0, 1, 2, 0, 2, 3]);
    }

    /// <summary>The material of a face.</summary>
    internal int MaterialOf(int face) => FaceMaterials.Length == 0 ? 0 : FaceMaterials.Span[face];

    /// <summary>A direction or place with Z up as one with Y up.</summary>
    internal static Vector3 YUp(Vector3 v) => new(v.X, v.Z, -v.Y);

    private static ModelNode ToModelNode(PolygonNode node)
    {
        Vector3 axis = YUp(new Vector3(node.Turn.X, node.Turn.Y, node.Turn.Z));
        var rest = new NodeTransform(YUp(node.Place), new Quaternion(axis, node.Turn.W), new Vector3(node.Scale));
        return new ModelNode
        {
            Name = node.Name,
            Parent = 0,
            LocalTransform = rest.ToMatrix(),
            Rest = rest,
        };
    }

    private MeshPrimitive? PrimitiveOf(int material, CancellationToken cancellationToken)
    {
        ReadOnlySpan<int> sizes = Sizes.Span;
        ReadOnlySpan<Vector3> points = Points.Span;
        var kept = new List<int>();
        var indices = new List<uint>();
        var split = new List<int>();
        var place = new List<Vector3>();
        int first = 0;
        for (int face = 0; face < sizes.Length; first += sizes[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (MaterialOf(face) != material)
                continue;
            place.Clear();
            split.Clear();
            foreach (int point in Corners.Span.Slice(first, sizes[face]))
                place.Add(points[point]);
            Cut(CollectionsMarshal.AsSpan(place), split);
            foreach (int corner in split)
                indices.Add((uint)(kept.Count + corner));
            for (int i = 0; i < sizes[face]; i++)
                kept.Add(first + i);
        }

        if (kept.Count == 0)
            return null;
        return new MeshPrimitive
        {
            Positions = Pick(corner => YUp(Points.Span[Corners.Span[corner]])),
            Normals = Normals.Length == 0 ? default : Pick(corner => YUp(Normals.Span[corner])),
            TexCoords =
            [
                .. Uvs.Select(layer =>
                    (ReadOnlyMemory<Vector2>)
                        Pick(corner => new Vector2(layer.Values.Span[corner].X, 1 - layer.Values.Span[corner].Y))
                ),
            ],
            Colors = Colours.Count == 0 ? default : Pick(corner => Colours[0].Values.Span[corner]),
            Indices = indices.ToArray(),
            Material = material,
        };

        T[] Pick<T>(Func<int, T> of)
        {
            var values = new T[kept.Count];
            for (int i = 0; i < values.Length; i++)
                values[i] = of(kept[i]);
            return values;
        }
    }
}

/// <summary>A material of a <see cref="PolygonMesh"/>.</summary>
/// <param name="Name">Its name, by which another program finds it.</param>
/// <param name="Colour">Its colour, linear red, green and blue from 0 to 1.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonMaterial(string Name, Vector3 Colour);

/// <summary>A layer of a <see cref="PolygonMesh"/>: a value for each corner.</summary>
/// <typeparam name="T">The kind of value.</typeparam>
/// <param name="Name">Its name.</param>
/// <param name="Values">The values, in the order of <see cref="PolygonMesh.Corners"/>.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonLayer<T>(string Name, ReadOnlyMemory<T> Values)
    where T : unmanaged;

/// <summary>A named mark on some faces of a <see cref="PolygonMesh"/>.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Faces">Whether each face has it.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonMark(string Name, ReadOnlyMemory<bool> Faces);

/// <summary>An empty node that hangs on a <see cref="PolygonMesh"/>, such as a socket.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Place">Where it is, in the mesh's metres.</param>
/// <param name="Turn">How it is turned.</param>
/// <param name="Scale">Its size.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonNode(string Name, Vector3 Place, Quaternion Turn, float Scale);
