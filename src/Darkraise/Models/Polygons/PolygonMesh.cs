using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Models.Rendering;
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

    /// <summary>The bones and the weights of the points, or null for a mesh that nothing bends.</summary>
    public PolygonSkin? Skin { get; init; }

    /// <summary>
    /// The mesh of the opened file each face came from, or empty when all are of one. <see cref="PolygonMeasures"/> takes
    /// each by itself. A step that takes, joins or cuts faces keeps it; one that makes others, as soften and reduce, forgets it.
    /// </summary>
    internal ReadOnlyMemory<int> FaceMeshes { get; init; }

    /// <summary>How many triangles the faces make.</summary>
    public int TriangleCount => Corners.Length - (2 * Sizes.Length);

    /// <summary>
    /// The mesh as a <see cref="Model"/> to draw or to measure: triangles, Y up, a node for each node here. A material that no
    /// face has comes along without its pictures.
    /// </summary>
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
        var images = new List<ModelImage>();
        var textures = new List<ModelTexture>();
        var imageOf = new Dictionary<ReadOnlyMemory<byte>, int>();
        HashSet<int> used = UsedMaterials();
        return new Model
        {
            Nodes = [root, .. Nodes.Select(ToModelNode)],
            SceneRoots = [0],
            Meshes = [new ModelMesh { Name = Name, Primitives = primitives }],
            Materials =
            [
                .. Materials.Select(
                    (m, number) =>
                        new ModelMaterial
                        {
                            Name = m.Name,
                            BaseColorFactor = new Vector4(m.Colour, 1),
                            BaseColorTexture = Slot(m.ColourPicture, number),
                            NormalTexture = Slot(m.NormalPicture, number),
                            NormalScale = m.NormalPicture?.Strength ?? 1,
                            MetallicFactor = 0,
                            DoubleSided = true,
                        }
                ),
            ],
            Images = images,
            Textures = textures,
        };

        TextureSlot? Slot(PolygonPicture? picture, int material)
        {
            // What no face shows is left out: whoever draws the model would open it for nothing.
            if (picture is null || picture.Layer >= Uvs.Count || !used.Contains(material))
                return null;
            // One image for all materials that share it, since each is decoded by itself.
            if (!imageOf.TryGetValue(picture.Data, out int image))
            {
                imageOf[picture.Data] = image = images.Count;
                images.Add(new ModelImage { Data = picture.Data });
            }

            textures.Add(new ModelTexture(image, picture.Sampler));
            return new TextureSlot(textures.Count - 1, picture.Layer);
        }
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
        if (Skin?.Wrong(Points.Length) is string wrong)
            Need(false, nameof(Skin), wrong);

        static void Need(bool holds, string where, string what)
        {
            if (!holds)
                throw new ArgumentException($"The mesh's {where} do not fit: {what}.");
        }
    }

    /// <summary>
    /// Refuses a mesh whose pictures have more pixels together than allowed. Those of all materials that a face has are open at
    /// once while it is drawn or baked from, and a small file can hold very large ones; their sizes are read, and none is opened.
    /// </summary>
    /// <param name="limits">The limits to hold; <see cref="PolygonLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <exception cref="ModelLimitExceededException">There are more than <see cref="PolygonLimits.MaxPicturePixels"/>.</exception>
    public void CheckPictures(PolygonLimits? limits = null, CancellationToken cancellationToken = default)
    {
        limits ??= PolygonLimits.Default;
        PolygonMaterial[] shown =
        [
            .. UsedMaterials().Where(number => number < Materials.Count).Select(number => Materials[number]),
        ];
        long pixels = 0;
        // One that serves as colours and as normals is opened for each.
        foreach (
            PolygonPicture picture in Distinct(material => material.ColourPicture)
                .Concat(Distinct(material => material.NormalPicture))
        )
        {
            pixels += picture.Pixels(cancellationToken);
            if (pixels > limits.MaxPicturePixels)
                throw new ModelLimitExceededException(
                    $"the pictures of the mesh have {pixels} pixels or more together, allowed are {limits.MaxPicturePixels}"
                );
        }

        IEnumerable<PolygonPicture> Distinct(Func<PolygonMaterial, PolygonPicture?> of) =>
            shown.Select(of).OfType<PolygonPicture>().Where(p => p.Layer < Uvs.Count).DistinctBy(p => p.Data);
    }

    /// <summary>The numbers of the materials that a face has.</summary>
    private HashSet<int> UsedMaterials() => FaceMaterials.Length == 0 ? [0] : [.. FaceMaterials.ToArray()];

    /// <summary>The same faces with something else about them.</summary>
    internal PolygonMesh With(
        ReadOnlyMemory<Vector3>? normals = null,
        IReadOnlyList<PolygonLayer<Vector4>>? colours = null,
        ReadOnlyMemory<Vector3>? points = null,
        IReadOnlyList<PolygonNode>? nodes = null,
        IReadOnlyList<PolygonLayer<Vector2>>? uvs = null,
        IReadOnlyList<PolygonMaterial>? materials = null,
        PolygonSkin? skin = null
    ) =>
        new()
        {
            Name = Name,
            Points = points ?? Points,
            Sizes = Sizes,
            Corners = Corners,
            Materials = materials ?? Materials,
            FaceMaterials = FaceMaterials,
            FaceMeshes = FaceMeshes,
            Uvs = uvs ?? Uvs,
            Colours = colours ?? Colours,
            Normals = normals ?? Normals,
            Marks = Marks,
            Nodes = nodes ?? Nodes,
            Skin = skin ?? Skin,
        };

    /// <summary>
    /// The same mesh with its shape alone: no UVs, colours and normals, and one plain material of the mesh's name. Its bones stay.
    /// </summary>
    internal PolygonMesh Bare() =>
        new()
        {
            Name = Name,
            Points = Points,
            Sizes = Sizes,
            Corners = Corners,
            Materials = [new PolygonMaterial(Name, new Vector3(0.8f))],
            FaceMeshes = FaceMeshes,
            Marks = Marks,
            Nodes = Nodes,
            Skin = Skin,
        };

    /// <summary>
    /// Other faces made of this mesh's corners, each with all that belongs to its corners and to the face it is made of.
    /// Points that no face uses go; the others keep their order.
    /// </summary>
    /// <param name="corners">The corners of this mesh the new faces are made of, face after face.</param>
    /// <param name="sizes">How many corners each new face has.</param>
    /// <param name="faces">The face of this mesh each new face takes its material and marks from.</param>
    /// <param name="points">For each corner of the new faces the point it stands on, or null for the one it had.</param>
    /// <param name="places">Where those points are, or null for this mesh's own points.</param>
    /// <param name="origins">The point of this mesh whose weights each of the places has; needed beside them.</param>
    internal PolygonMesh Take(
        ReadOnlySpan<int> corners,
        int[] sizes,
        ReadOnlySpan<int> faces,
        int[]? points = null,
        IReadOnlyList<Vector3>? places = null,
        IReadOnlyList<int>? origins = null
    )
    {
        int[] from = corners.ToArray();
        int[] of = faces.ToArray();
        points ??= Array.ConvertAll(from, corner => Corners.Span[corner]);
        int[] number = new int[places?.Count ?? Points.Length];
        foreach (int point in points)
            number[point] = 1;
        var left = new List<Vector3>();
        var weights = new List<JointInfluences>();
        for (int point = 0; point < number.Length; point++)
        {
            if (number[point] == 0)
                continue;
            number[point] = left.Count;
            left.Add(places is null ? Points.Span[point] : places[point]);
            if (Skin is not null)
                weights.Add(Skin.Weights.Span[places is null ? point : origins![point]]);
        }

        return new PolygonMesh
        {
            Name = Name,
            Points = left.ToArray(),
            Sizes = sizes,
            Corners = Array.ConvertAll(points, point => number[point]),
            Materials = Materials,
            FaceMaterials = Gathered(FaceMaterials, of),
            FaceMeshes = Gathered(FaceMeshes, of),
            Uvs = [.. Uvs.Select(layer => layer with { Values = Gathered(layer.Values, from) })],
            Colours = [.. Colours.Select(layer => layer with { Values = Gathered(layer.Values, from) })],
            Normals = Gathered(Normals, from),
            Marks = [.. Marks.Select(mark => mark with { Faces = Gathered(mark.Faces, of) })],
            Nodes = Nodes,
            Skin = Skin?.With(weights.ToArray()),
        };

        static ReadOnlyMemory<T> Gathered<T>(ReadOnlyMemory<T> values, int[] at) =>
            values.Length == 0 ? values : Array.ConvertAll(at, i => values.Span[i]);
    }

    /// <summary>For a step that cannot tell yet what becomes of the bones: refuses a mesh that has some.</summary>
    internal void RefuseBones()
    {
        if (Skin is not null)
            throw new MalformedFileException("the mesh has bones, and this step cannot keep them yet");
    }

    /// <summary>The box round the points.</summary>
    internal (Vector3 From, Vector3 To) Bounds()
    {
        (Vector3 from, Vector3 to) = (Points.Span[0], Points.Span[0]);
        foreach (Vector3 point in Points.Span)
            (from, to) = (Vector3.Min(from, point), Vector3.Max(to, point));
        return (from, to);
    }

    /// <summary>The longest side of the box round the points.</summary>
    internal float Largest()
    {
        (Vector3 from, Vector3 to) = Bounds();
        Vector3 size = to - from;
        return MathF.Max(size.X, MathF.Max(size.Y, size.Z));
    }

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

    /// <summary>The corners of the triangles all faces are cut into, without those that have a point twice, and the face of each.</summary>
    internal static (List<int> Corners, List<int> Faces) Triangles(PolygonMesh mesh, CancellationToken cancellation)
    {
        var corners = new List<int>(mesh.TriangleCount * 3);
        var faces = new List<int>(mesh.TriangleCount);
        var place = new List<Vector3>();
        var cut = new List<int>();
        int first = 0;
        for (int face = 0; face < mesh.Sizes.Length; first += mesh.Sizes.Span[face++])
        {
            if ((face & 0xFFF) == 0)
                cancellation.ThrowIfCancellationRequested();
            place.Clear();
            cut.Clear();
            foreach (int point in mesh.Corners.Span.Slice(first, mesh.Sizes.Span[face]))
                place.Add(mesh.Points.Span[point]);
            Cut(CollectionsMarshal.AsSpan(place), cut);
            for (int i = 0; i + 2 < cut.Count; i += 3)
            {
                (int a, int b, int c) = (first + cut[i], first + cut[i + 1], first + cut[i + 2]);
                ReadOnlySpan<int> points = mesh.Corners.Span;
                if (points[a] == points[b] || points[b] == points[c] || points[c] == points[a])
                    continue;
                corners.AddRange([a, b, c]);
                faces.Add(face);
            }
        }

        return (corners, faces);
    }

    /// <summary>The material of a face.</summary>
    internal int MaterialOf(int face) => FaceMaterials.Length == 0 ? 0 : FaceMaterials.Span[face];

    /// <summary>A direction or place with Z up as one with Y up.</summary>
    internal static Vector3 YUp(Vector3 v) => new(v.X, v.Z, -v.Y);

    /// <summary>A direction or place with Y up as one with Z up.</summary>
    internal static Vector3 ZUp(Vector3 v) => new(v.X, -v.Z, v.Y);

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
public sealed record PolygonMaterial(string Name, Vector3 Colour)
{
    /// <summary>The picture of its colour, which <see cref="Colour"/> tints, or null for the colour alone.</summary>
    public PolygonPicture? ColourPicture { get; init; }

    /// <summary>The picture of its bumps, a normal map with green pointing up the picture, or null.</summary>
    public PolygonPicture? NormalPicture { get; init; }
}

/// <summary>A picture of a <see cref="PolygonMaterial"/>.</summary>
/// <param name="Data">The bytes of its file, such as a PNG.</param>
/// <param name="Sampler">How it is read between its texels and past its rim.</param>
/// <param name="Layer">The UV layer it lies on, from 0.</param>
/// <param name="Strength">How strong the bumps of a normal map are.</param>
[Experimental("DRMODEL001")]
public sealed record PolygonPicture(ReadOnlyMemory<byte> Data, TextureSampler Sampler, int Layer = 0, float Strength = 1)
{
    /// <summary>How many it has, or 0 for one that cannot be opened.</summary>
    internal long Pixels(CancellationToken cancellationToken)
    {
        try
        {
            ImageInfo info = CodecRegistry
                .CreateDefault()
                .Identify(ByteSource.FromMemory(Data), SoftwareRenderer.PictureLimits, cancellationToken: cancellationToken);
            return (long)info.Width * info.Height;
        }
        catch (Exception error) when (error is ImagingException or InvalidDataException or EndOfStreamException)
        {
            return 0;
        }
    }

    /// <summary>Its texels, as large as the renderer takes them at most.</summary>
    internal PixelBuffer Open(CancellationToken cancellationToken) =>
        CodecRegistry
            .CreateDefault()
            .DecodeToBuffer(
                ByteSource.FromMemory(Data),
                target: PixelFormat.Rgba8,
                limits: SoftwareRenderer.PictureLimits,
                cancellationToken: cancellationToken
            );
}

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
