using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Models.Editing;

namespace Darkraise.Models.Polygons;

/// <summary>Opens a finished <see cref="Model"/> as a <see cref="PolygonMesh"/>.</summary>
[Experimental("DRMODEL001")]
public static class PolygonModel
{
    /// <summary>
    /// Makes one mesh of all that the model draws at rest: metres, Z up, in triangles. Vertices on one place become one
    /// point; their UVs, colours and normals stay with the corners. Materials that a face has come along, with the pictures
    /// of their colour and bumps. Skeletons, clips and nodes without a mesh do not.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="name">The mesh's name.</param>
    /// <param name="limits">The limits to hold; <see cref="PolygonLimits.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The mesh.</returns>
    /// <exception cref="ModelLimitExceededException">The model has more than is allowed.</exception>
    /// <exception cref="MalformedFileException">The model has no face, or a vertex that is nowhere.</exception>
    public static PolygonMesh Open(
        Model model,
        string name = "mesh",
        PolygonLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrEmpty(name);
        cancellationToken.ThrowIfCancellationRequested();
        return new Opening(model, limits ?? PolygonLimits.Default, cancellationToken).Run(name);
    }

    /// <summary>A name as a mesh file takes one, or <paramref name="other"/> when nothing is left of it.</summary>
    internal static string CleanName(string? name, string other)
    {
        string clean = string.Concat((name ?? "").Where(letter => !char.IsControl(letter)));
        if (clean.Length > PolygonMeshFile.LongestName)
            clean = clean[..PolygonMeshFile.LongestName];
        return clean.Length > 0 ? clean : other;
    }

    /// <summary>A primitive where the model draws it.</summary>
    // Its influences are none when the node's transform places the vertices.
    private readonly record struct Drawn(
        MeshPrimitive Primitive,
        Placement Placement,
        ReadOnlyMemory<JointInfluences> Influences,
        int Mesh
    );

    private sealed class Opening(Model model, PolygonLimits limits, CancellationToken cancellation)
    {
        private readonly Dictionary<Vector3, int> _pointAt = [];
        private readonly List<Vector3> _points = [];
        private readonly List<int> _corners = [];
        private readonly List<Vector3> _normals = [];
        private readonly List<Vector4> _colours = [];
        private readonly List<int> _faceMaterials = [];
        private readonly List<int> _faceMeshes = [];
        private readonly Dictionary<int, int> _materialOf = [];
        private readonly List<PolygonMaterial> _materials = [];
        private readonly HashSet<string> _materialNames = new(StringComparer.Ordinal);
        private readonly List<int> _used = [];

        // For each vertex of the primitive in hand its place, and its point; only those of its faces are written and cleared.
        private Vector3[] _places = [];
        private int[] _pointOf = [];
        private List<Vector2>[] _uvs = [];

        public PolygonMesh Run(string name)
        {
            List<Drawn> drawn = Collect();
            int layers = drawn.Select(one => one.Primitive.TexCoords.Count).DefaultIfEmpty().Max();
            if (layers > limits.MaxUvLayers)
                throw new ModelLimitExceededException($"the model has {layers} UV layers, allowed are {limits.MaxUvLayers}");
            _uvs = [.. Enumerable.Range(0, layers).Select(_ => new List<Vector2>())];
            bool normals = drawn.Any(one => one.Primitive.Normals.Length > 0);
            bool colours = drawn.Any(one => one.Primitive.Colors.Length > 0) && limits.MaxColourLayers > 0;
            foreach (Drawn one in drawn)
                Take(one, normals, colours);
            if (_faceMaterials.Count == 0)
                throw new MalformedFileException("the model has no face");

            int[] sizes = new int[_faceMaterials.Count];
            Array.Fill(sizes, 3);
            return new PolygonMesh
            {
                Name = name,
                Points = _points.ToArray(),
                Sizes = sizes,
                Corners = _corners.ToArray(),
                Materials = _materials,
                FaceMaterials = _faceMaterials.ToArray(),
                FaceMeshes = _faceMeshes.ToArray(),
                Uvs = [.. _uvs.Select((values, i) => new PolygonLayer<Vector2>(i == 0 ? "UVMap" : $"UV{i}", values.ToArray()))],
                Colours = colours ? [new PolygonLayer<Vector4>("Colour", _colours.ToArray())] : [],
                Normals = _normals.ToArray(),
            };
        }

        /// <summary>What the model draws, counted before anything is made of it.</summary>
        private List<Drawn> Collect()
        {
            Matrix4x4[] world = EditTools.RestWorld(model);
            var drawn = new List<Drawn>();
            long corners = 0;
            int meshes = 0;
            // Asked once, however many nodes a skin or a mesh has: both answers go over all its joints or vertices.
            var jointsOf = new Dictionary<int, Matrix4x4[]?>();
            var jointsAskedBy = new Dictionary<MeshPrimitive, int>();
            foreach ((int node, ModelMesh mesh, _) in ModelScene.Instances(model, cancellation))
            {
                int skin = model.Nodes[node].Skin ?? -1;
                if (!jointsOf.TryGetValue(skin, out Matrix4x4[]? joints))
                    jointsOf[skin] = joints = Placement.Of(model, node, world).Joints;
                var placement = new Placement(world[node], joints);
                foreach (MeshPrimitive primitive in mesh.Primitives)
                {
                    corners += primitive.Indices.Length;
                    limits.CheckPoints(corners, "the corners of the model");
                    int asked = 0;
                    if (joints is not null && !jointsAskedBy.TryGetValue(primitive, out asked))
                        jointsAskedBy[primitive] = asked = JointsAskedBy(primitive);
                    bool moves = joints is not null && asked <= joints.Length;
                    drawn.Add(new Drawn(primitive, placement, moves ? primitive.Influences : default, meshes));
                }

                meshes++;
            }

            return drawn;
        }

        /// <summary>How many joints a skin needs for a primitive's influences; more than any has when they do not fit it.</summary>
        private static int JointsAskedBy(MeshPrimitive primitive)
        {
            ReadOnlySpan<JointInfluences> influences = primitive.Influences.Span;
            if (influences.Length != primitive.Positions.Length || influences.Length == 0)
                return int.MaxValue;
            int largest = 0;
            foreach (JointInfluences at in influences)
                largest = Math.Max(largest, Math.Max(Math.Max(at.Joint0, at.Joint1), Math.Max(at.Joint2, at.Joint3)));
            return largest + 1;
        }

        private void Take(Drawn drawn, bool normals, bool colours)
        {
            MeshPrimitive primitive = drawn.Primitive;
            int vertices = primitive.Positions.Length;
            FindPoints(drawn);
            bool hasNormals = normals && EditTools.Has(primitive.Normals, vertices);
            Matrix4x4 turn = hasNormals ? EditTools.NormalTransform(drawn.Placement.World) : default;
            bool mirrored = drawn.Placement.World.GetDeterminant() < 0 && drawn.Influences.IsEmpty;
            ReadOnlySpan<uint> indices = primitive.Indices.Span;
            int material = -1;
            Span<int> face = stackalloc int[3];
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                if (i % 3072 == 0)
                    cancellation.ThrowIfCancellationRequested();
                (uint a, uint b, uint c) = (indices[i], indices[i + 1], indices[i + 2]);
                (face[0], face[1], face[2]) = mirrored ? ((int)a, (int)c, (int)b) : ((int)a, (int)b, (int)c);
                if (!HasSurface(face[0], face[1], face[2]))
                    continue;
                (int p, int q, int r) = (_pointOf[face[0]], _pointOf[face[1]], _pointOf[face[2]]);
                if (material < 0)
                    material = MaterialOf(primitive.Material);
                _faceMaterials.Add(material);
                _faceMeshes.Add(drawn.Mesh);
                _corners.AddRange([p, q, r]);
                Vector3 across = normals
                    ? EditTools.SafeNormalize(Vector3.Cross(_points[q] - _points[p], _points[r] - _points[p]), Vector3.UnitZ)
                    : default;
                foreach (int vertex in face)
                {
                    if (normals)
                        _normals.Add(hasNormals ? EditTools.SafeNormalize(NormalOf(drawn, turn, vertex), across) : across);
                    if (colours)
                        _colours.Add(EditTools.Has(primitive.Colors, vertices) ? primitive.Colors.Span[vertex] : Vector4.One);
                    for (int layer = 0; layer < _uvs.Length; layer++)
                        _uvs[layer].Add(UvOf(primitive, layer, vertex, vertices));
                }
            }
        }

        private static Vector2 UvOf(MeshPrimitive primitive, int layer, int vertex, int vertices)
        {
            if (layer >= primitive.TexCoords.Count || !EditTools.Has(primitive.TexCoords[layer], vertices))
                return default;
            Vector2 uv = primitive.TexCoords[layer].Span[vertex];
            return float.IsFinite(uv.X) && float.IsFinite(uv.Y) ? new Vector2(uv.X, 1 - uv.Y) : default;
        }

        /// <summary>
        /// Finds the point of each vertex that a face with a surface has; vertices on one place share it, over all meshes. What
        /// no face shows is no part of the mesh, and nothing is done for it: many nodes may draw a little of one long list.
        /// </summary>
        private void FindPoints(Drawn drawn)
        {
            ReadOnlySpan<Vector3> positions = drawn.Primitive.Positions.Span;
            ReadOnlySpan<JointInfluences> influences = drawn.Influences.Span;
            ReadOnlySpan<uint> indices = drawn.Primitive.Indices.Span;
            foreach (int vertex in _used)
                _pointOf[vertex] = 0;
            _used.Clear();
            if (_pointOf.Length < positions.Length)
                (_pointOf, _places) = (new int[positions.Length], new Vector3[positions.Length]);

            // 0 is a vertex nobody asked for yet, -1 one whose place is known.
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                if (i % 3072 == 0)
                    cancellation.ThrowIfCancellationRequested();
                for (int corner = i; corner < i + 3; corner++)
                {
                    if (indices[corner] >= (uint)positions.Length)
                        throw new MalformedFileException("a face of the model names a vertex that is not there");
                    int vertex = (int)indices[corner];
                    if (_pointOf[vertex] != 0)
                        continue;
                    Vector3 place = Vector3.Transform(positions[vertex], drawn.Placement.At(influences, vertex));
                    Vector3 far = Vector3.Abs(place);
                    if (!(MathF.Max(far.X, MathF.Max(far.Y, far.Z)) <= PolygonMeshFile.Largest))
                        throw new MalformedFileException($"vertex {vertex} of the model lies nowhere, or too far out");
                    _places[vertex] = PolygonMesh.ZUp(place);
                    _pointOf[vertex] = -1;
                    _used.Add(vertex);
                }
            }

            const int Shown = -2;
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                (int a, int b, int c) = ((int)indices[i], (int)indices[i + 1], (int)indices[i + 2]);
                if (HasSurface(a, b, c))
                    _pointOf[a] = _pointOf[b] = _pointOf[c] = Shown;
            }

            _used.Sort();
            foreach (int vertex in _used)
            {
                if (_pointOf[vertex] != Shown)
                    continue;
                ref int point = ref CollectionsMarshal.GetValueRefOrAddDefault(_pointAt, _places[vertex], out bool there);
                if (!there)
                {
                    point = _points.Count;
                    _points.Add(_places[vertex]);
                }

                _pointOf[vertex] = point;
            }
        }

        private bool HasSurface(int a, int b, int c) =>
            _places[a] != _places[b] && _places[b] != _places[c] && _places[c] != _places[a];

        private static Vector3 NormalOf(Drawn drawn, Matrix4x4 whole, int vertex)
        {
            ReadOnlySpan<JointInfluences> influences = drawn.Influences.Span;
            Matrix4x4 by = influences.IsEmpty ? whole : EditTools.NormalTransform(drawn.Placement.At(influences, vertex));
            return PolygonMesh.ZUp(Vector3.TransformNormal(drawn.Primitive.Normals.Span[vertex], by));
        }

        /// <summary>The mesh's number of a material of the model, which comes along with its first face.</summary>
        private int MaterialOf(int? given)
        {
            int key = given is int at && (uint)at < (uint)model.Materials.Count ? at : -1;
            if (_materialOf.TryGetValue(key, out int number))
                return number;
            if (_materials.Count >= limits.MaxMaterials)
                throw new ModelLimitExceededException($"the model has more than {limits.MaxMaterials} materials");
            ModelMaterial material = key < 0 ? new ModelMaterial() : model.Materials[key];
            string own = CleanName(material.Name, "material");
            string name = own;
            for (int i = 1; !_materialNames.Add(name); i++)
                name = string.Create(CultureInfo.InvariantCulture, $"{own}.{i}");
            Vector4 colour = Vector4.Clamp(material.BaseColorFactor, Vector4.Zero, Vector4.One);
            _materials.Add(
                new PolygonMaterial(name, colour.AsVector3())
                {
                    ColourPicture = PictureOf(material.BaseColorTexture, 1),
                    NormalPicture = PictureOf(material.NormalTexture, material.NormalScale),
                }
            );
            return _materialOf[key] = _materials.Count - 1;
        }

        private PolygonPicture? PictureOf(TextureSlot? slot, float strength)
        {
            if (
                slot is not TextureSlot at
                || (uint)at.Texture >= (uint)model.Textures.Count
                || model.Textures[at.Texture] is not { Image: int image } texture
                || (uint)image >= (uint)model.Images.Count
                || model.Images[image].Data.Length == 0
                || (uint)at.TexCoord >= (uint)_uvs.Length
            )
                return null;
            return new PolygonPicture(model.Images[image].Data, texture.Sampler, at.TexCoord, strength);
        }
    }
}
