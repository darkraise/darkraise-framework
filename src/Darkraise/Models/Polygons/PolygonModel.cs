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
    private readonly record struct Drawn(MeshPrimitive Primitive, Placement Placement, int Mesh);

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
            foreach ((int node, ModelMesh mesh, _) in ModelScene.Instances(model, cancellation))
            {
                Placement placement = Placement.Of(model, node, world);
                foreach (MeshPrimitive primitive in mesh.Primitives)
                {
                    corners += primitive.Indices.Length;
                    limits.CheckPoints(corners, "the corners of the model");
                    drawn.Add(new Drawn(primitive, placement, meshes));
                }

                meshes++;
            }

            return drawn;
        }

        private void Take(Drawn drawn, bool normals, bool colours)
        {
            MeshPrimitive primitive = drawn.Primitive;
            int[] pointOf = Points(drawn);
            Vector3[] normalOf = normals && EditTools.Has(primitive.Normals, pointOf.Length) ? Normals(drawn) : [];
            bool mirrored = drawn.Placement.World.GetDeterminant() < 0 && drawn.Placement.Influences(primitive).IsEmpty;
            ReadOnlySpan<uint> indices = primitive.Indices.Span;
            int material = -1;
            Span<int> face = stackalloc int[3];
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                if (i % 3072 == 0)
                    cancellation.ThrowIfCancellationRequested();
                (uint a, uint b, uint c) = (indices[i], indices[i + 1], indices[i + 2]);
                if (Math.Max(a, Math.Max(b, c)) >= (uint)pointOf.Length)
                    throw new MalformedFileException("a face of the model names a vertex that is not there");
                (face[0], face[1], face[2]) = mirrored ? ((int)a, (int)c, (int)b) : ((int)a, (int)b, (int)c);
                (int p, int q, int r) = (pointOf[face[0]], pointOf[face[1]], pointOf[face[2]]);
                if (p == q || q == r || r == p)
                    continue;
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
                        _normals.Add(normalOf.Length > 0 ? EditTools.SafeNormalize(normalOf[vertex], across) : across);
                    if (colours)
                        _colours.Add(
                            EditTools.Has(primitive.Colors, pointOf.Length) ? primitive.Colors.Span[vertex] : Vector4.One
                        );
                    for (int layer = 0; layer < _uvs.Length; layer++)
                        _uvs[layer].Add(UvOf(primitive, layer, vertex, pointOf.Length));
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

        /// <summary>The point each vertex stands on; vertices on one place share it, over all meshes.</summary>
        private int[] Points(Drawn drawn)
        {
            Vector3[] places = drawn.Placement.Positions(drawn.Primitive);
            int[] pointOf = new int[places.Length];
            for (int vertex = 0; vertex < places.Length; vertex++)
            {
                Vector3 far = Vector3.Abs(places[vertex]);
                if (!(MathF.Max(far.X, MathF.Max(far.Y, far.Z)) <= PolygonMeshFile.Largest))
                    throw new MalformedFileException($"vertex {vertex} of the model lies nowhere, or too far out");
                Vector3 place = PolygonMesh.ZUp(places[vertex]);
                ref int point = ref CollectionsMarshal.GetValueRefOrAddDefault(_pointAt, place, out bool there);
                if (!there)
                {
                    point = _points.Count;
                    _points.Add(place);
                }

                pointOf[vertex] = point;
            }

            return pointOf;
        }

        private static Vector3[] Normals(Drawn drawn)
        {
            ReadOnlySpan<JointInfluences> influences = drawn.Placement.Influences(drawn.Primitive);
            ReadOnlySpan<Vector3> normals = drawn.Primitive.Normals.Span;
            Matrix4x4 whole = EditTools.NormalTransform(drawn.Placement.World);
            var turned = new Vector3[normals.Length];
            for (int vertex = 0; vertex < turned.Length; vertex++)
            {
                Matrix4x4 by = influences.IsEmpty ? whole : EditTools.NormalTransform(drawn.Placement.At(influences, vertex));
                turned[vertex] = PolygonMesh.ZUp(Vector3.TransformNormal(normals[vertex], by));
            }

            return turned;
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
