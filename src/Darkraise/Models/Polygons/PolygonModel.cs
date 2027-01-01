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
    /// of their colour and bumps, and so do the bones of its skins with the weights of each point. Clips come along when
    /// <paramref name="options"/> ask for them; nodes that are no bones and have no mesh do not.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="name">The mesh's name.</param>
    /// <param name="limits">The limits to hold; <see cref="PolygonLimits.Default"/> when null.</param>
    /// <param name="options">How it is opened; as the text above says when null.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The mesh.</returns>
    /// <exception cref="ModelLimitExceededException">The model has more than is allowed.</exception>
    /// <exception cref="MalformedFileException">
    /// The model has no face, a vertex or a bone that is nowhere, no mesh of a name that is to stay out, no clip of a name that
    /// is asked for, or clips and no bones.
    /// </exception>
    public static PolygonMesh Open(
        Model model,
        string name = "mesh",
        PolygonLimits? limits = null,
        PolygonModelOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrEmpty(name);
        cancellationToken.ThrowIfCancellationRequested();
        return new Opening(model, limits ?? PolygonLimits.Default, options ?? new PolygonModelOptions(), cancellationToken).Run(
            name
        );
    }

    /// <summary>A name as a mesh file takes one, or <paramref name="other"/> when nothing is left of it.</summary>
    internal static string CleanName(string? name, string other)
    {
        string clean = string.Concat((name ?? "").Where(letter => !char.IsControl(letter)));
        clean = Cut(clean, PolygonMeshFile.LongestName);
        return clean.Length > 0 ? clean : other;
    }

    /// <summary>
    /// A name that none before it has: the clean one itself, or with a number behind it, still no longer than a file takes.
    /// </summary>
    /// <param name="own">The clean name.</param>
    /// <param name="names">Those there are; the new one is added.</param>
    /// <param name="numbers">The last number each name has got, so that many of one name take no longer than others.</param>
    internal static string OwnName(string own, HashSet<string> names, Dictionary<string, int> numbers)
    {
        string name = own;
        int number = numbers.GetValueOrDefault(own);
        while (!names.Add(name))
        {
            string end = string.Create(CultureInfo.InvariantCulture, $".{++number}");
            name = Cut(own, PolygonMeshFile.LongestName - end.Length) + end;
        }

        numbers[own] = number;
        return name;
    }

    /// <summary>The first names in <paramref name="leave"/> that no drawn mesh nor its node has, or -1.</summary>
    internal static int Missing(
        Model model,
        IReadOnlyList<string> leave,
        out HashSet<string> names,
        CancellationToken cancellation
    )
    {
        names = (leave.Count == 0 ? [] : ModelScene.Instances(model, cancellation))
            .SelectMany(one => new[] { model.Nodes[one.Node].Name, one.Mesh.Name })
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        for (int i = 0; i < leave.Count; i++)
        {
            if (!names.Contains(leave[i]))
                return i;
        }

        return -1;
    }

    // Never between the two halves of a letter that takes two.
    private static string Cut(string name, int most) =>
        name.Length <= most ? name
        : char.IsHighSurrogate(name[most - 1]) ? name[..(most - 1)]
        : name[..most];

    /// <summary>A primitive where the model draws it.</summary>
    // Its influences are none when the node's transform places the vertices.
    private readonly record struct Drawn(
        MeshPrimitive Primitive,
        Placement Placement,
        ReadOnlyMemory<JointInfluences> Influences,
        int Mesh,
        int Node
    );

    private sealed class Opening(Model model, PolygonLimits limits, PolygonModelOptions options, CancellationToken cancellation)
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
        private readonly Dictionary<string, int> _materialNumbers = new(StringComparer.Ordinal);
        private readonly List<int> _used = [];
        private readonly HashSet<string> _leave = new(options.Leave, StringComparer.Ordinal);

        // Null for a model without bones. Then for each vertex that became a point, or part of one, that point and its weights.
        private ModelBones? _bones;

        // The nodes that a clip has elsewhere than they were bound, though it does not move them; null when none is.
        private bool[]? _apart;
        private readonly Dictionary<int, int[]> _boneOfJoint = [];
        private readonly List<(int Point, JointInfluences Weights)> _weights = [];
        private readonly SkinMix _mix = new();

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
                Skin = _bones is null
                    ? null
                    : new PolygonSkin
                    {
                        Bones = _bones.Bones,
                        Armature = _bones.Armature,
                        Weights = WeightsOfPoints(),
                    },
                Clips = ModelClips.Open(model, _bones, options.Clips, limits, cancellation, _apart),
            };
        }

        /// <summary>What the model draws, counted before anything is made of it.</summary>
        private List<Drawn> Collect()
        {
            if (Missing(model, options.Leave, out _, cancellation) is >= 0 and int missing)
                throw new MalformedFileException(
                    $"the model draws no mesh of the name '{options.Leave[missing]}', which is to stay out"
                );
            Matrix4x4[] world = options.Bound ? BoundPose.World(model, out _apart) : EditTools.RestWorld(model);
            var drawn = new List<Drawn>();
            long corners = 0;
            int meshes = 0;
            // Asked once, however many nodes a skin or a mesh has: both answers go over all its joints or vertices.
            var jointsOf = new Dictionary<int, Matrix4x4[]?>();
            var jointsAskedBy = new Dictionary<MeshPrimitive, int>();
            foreach ((int node, ModelMesh mesh, _) in ModelScene.Instances(model, cancellation))
            {
                if (IsLeft(model.Nodes[node].Name) || IsLeft(mesh.Name))
                    continue;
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
                    drawn.Add(new Drawn(primitive, placement, moves ? primitive.Influences : default, meshes, node));
                }

                meshes++;
            }

            int[] skins = [.. jointsOf.Where(one => one.Value is not null).Select(one => one.Key)];
            if (skins.Length > 0 && ModelBones.Find(model, skins, world, limits) is { Bones.Count: > 0 } bones)
                _bones = bones;
            return drawn;

            bool IsLeft(string? name) => name is not null && _leave.Contains(name);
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
                        _colours.Add(
                            EditTools.Has(primitive.Colors, vertices)
                                ? Within(primitive.Colors.Span[vertex], -PolygonMeshFile.Largest, PolygonMeshFile.Largest)
                                : Vector4.One
                        );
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
            var far = new Vector2(PolygonMeshFile.Largest);
            return float.IsFinite(uv.X) && float.IsFinite(uv.Y) ? Vector2.Clamp(new Vector2(uv.X, 1 - uv.Y), -far, far) : default;
        }

        /// <summary>A colour whose numbers a mesh file takes; what is no number becomes 1.</summary>
        private static Vector4 Within(Vector4 colour, float least, float most)
        {
            return new Vector4(
                One(colour.X, least, most),
                One(colour.Y, least, most),
                One(colour.Z, least, most),
                One(colour.W, least, most)
            );
        }

        private static float One(float value, float least, float most) => float.IsNaN(value) ? 1 : Math.Clamp(value, least, most);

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

            Func<int, JointInfluences>? weigh = _bones is null ? null : WeightsBy(drawn, _bones);
            _used.Sort();
            foreach (int vertex in _used)
            {
                if (_pointOf[vertex] != Shown)
                    continue;
                _pointOf[vertex] = PointAt(_places[vertex]);
                if (weigh is not null)
                    _weights.Add((_pointOf[vertex], weigh(vertex)));
            }
        }

        private int PointAt(Vector3 place)
        {
            if (!options.Apart)
            {
                ref int point = ref CollectionsMarshal.GetValueRefOrAddDefault(_pointAt, place, out bool there);
                if (there)
                    return point;
                point = _points.Count;
            }

            _points.Add(place);
            return _points.Count - 1;
        }

        /// <summary>
        /// The weights of a vertex in the bones of the mesh. One that its node places goes with the bone that node hangs on.
        /// </summary>
        private Func<int, JointInfluences> WeightsBy(Drawn drawn, ModelBones bones)
        {
            if (drawn.Influences.IsEmpty)
            {
                int bone = bones.Of(drawn.Node);
                JointInfluences whole = bone < 0 ? default : new JointInfluences((ushort)bone, 0, 0, 0, Vector4.UnitX);
                return _ => whole;
            }

            int skin = model.Nodes[drawn.Node].Skin!.Value;
            if (!_boneOfJoint.TryGetValue(skin, out int[]? boneOf))
                _boneOfJoint[skin] = boneOf = [
                    .. model.Skins[skin].Joints.Select(joint => ModelBones.IsItsMesh(model, joint, skin) ? -1 : bones.Of(joint)),
                ];
            return vertex =>
            {
                JointInfluences at = drawn.Influences.Span[vertex];
                (int a, int b, int c, int d) = (boneOf[at.Joint0], boneOf[at.Joint1], boneOf[at.Joint2], boneOf[at.Joint3]);
                if ((a | b | c | d) >= 0)
                {
                    var here = new JointInfluences((ushort)a, (ushort)b, (ushort)c, (ushort)d, at.Weights);
                    if (PolygonSkin.WrongWeights(here, bones.Bones.Count) is null)
                        return here;
                }

                Add(a, at.Weights.X);
                Add(b, at.Weights.Y);
                Add(c, at.Weights.Z);
                Add(d, at.Weights.W);
                return _mix.Take();
            };

            void Add(int bone, float weight)
            {
                if (bone >= 0)
                    _mix.Add((ushort)bone, weight);
            }
        }

        /// <summary>The weights of each point: those of its vertices, or their mean where they are not the same.</summary>
        private JointInfluences[] WeightsOfPoints()
        {
            var weights = new JointInfluences[_points.Count];
            int[] vertices = new int[_points.Count];
            var other = new Dictionary<int, List<JointInfluences>>();
            foreach ((int point, JointInfluences at) in _weights)
            {
                if (vertices[point]++ == 0)
                    weights[point] = at;
                else if (other.TryGetValue(point, out List<JointInfluences>? more))
                    more.Add(at);
                else if (at != weights[point])
                    other[point] = [.. Enumerable.Repeat(weights[point], vertices[point] - 1), at];
            }

            foreach ((int point, List<JointInfluences> all) in other)
            {
                foreach (JointInfluences at in all)
                    _mix.Add(at);
                weights[point] = _mix.Take();
            }

            return weights;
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
            string name = OwnName(own, _materialNames, _materialNumbers);
            Vector4 colour = Within(material.BaseColorFactor, 0, 1);
            _materials.Add(
                new PolygonMaterial(name, colour.AsVector3())
                {
                    ColourPicture = PictureOf(material.BaseColorTexture, 1),
                    // A reader may have made infinity of a number that no single one can hold.
                    NormalPicture = PictureOf(
                        material.NormalTexture,
                        One(material.NormalScale, -PolygonMeshFile.Largest, PolygonMeshFile.Largest)
                    ),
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
