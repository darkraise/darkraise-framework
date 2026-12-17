using System.Numerics;

namespace Darkraise.Models.Editing;

/// <summary>A primitive being changed: every member of a <see cref="MeshPrimitive"/>, settable.</summary>
internal sealed class PrimitiveEdit(MeshPrimitive source)
{
    public ReadOnlyMemory<Vector3> Positions = source.Positions;
    public ReadOnlyMemory<Vector3> Normals = source.Normals;
    public ReadOnlyMemory<Vector4> Tangents = source.Tangents;
    public IReadOnlyList<ReadOnlyMemory<Vector2>> TexCoords = source.TexCoords;
    public ReadOnlyMemory<Vector4> Colors = source.Colors;
    public ReadOnlyMemory<JointInfluences> Influences = source.Influences;
    public ReadOnlyMemory<uint> Indices = source.Indices;
    public int? Material = source.Material;
    public IReadOnlyList<MorphTarget> Targets = source.Targets;

    public MeshPrimitive Build() =>
        new()
        {
            Positions = Positions,
            Normals = Normals,
            Tangents = Tangents,
            TexCoords = TexCoords,
            Colors = Colors,
            Influences = Influences,
            Indices = Indices,
            Material = Material,
            Targets = Targets,
        };
}

/// <summary>A node being changed: every member of a <see cref="ModelNode"/>, settable.</summary>
internal sealed class NodeEdit(ModelNode source)
{
    public string? Name = source.Name;
    public int Parent = source.Parent;
    public IReadOnlyList<int> Children = source.Children;
    public Matrix4x4 LocalTransform = source.LocalTransform;
    public int? Mesh = source.Mesh;
    public NodeTransform? Rest = source.Rest;
    public int? Skin = source.Skin;

    public ModelNode Build() =>
        new()
        {
            Name = Name,
            Parent = Parent,
            Children = Children,
            LocalTransform = LocalTransform,
            Mesh = Mesh,
            Rest = Rest,
            Skin = Skin,
        };
}

/// <summary>A model being changed: every member of a <see cref="Model"/>, settable.</summary>
internal sealed class ModelEdit(Model source)
{
    public IReadOnlyList<ModelNode> Nodes = source.Nodes;
    public IReadOnlyList<int> SceneRoots = source.SceneRoots;
    public IReadOnlyList<ModelMesh> Meshes = source.Meshes;
    public IReadOnlyList<ModelMaterial> Materials = source.Materials;
    public IReadOnlyList<ModelTexture> Textures = source.Textures;
    public IReadOnlyList<ModelImage> Images = source.Images;
    public IReadOnlyList<ModelSkin> Skins = source.Skins;
    public IReadOnlyList<ModelAnimation> Animations = source.Animations;
    public ModelLoadReport Report = source.Report;

    public Model Build() =>
        new()
        {
            Nodes = Nodes,
            SceneRoots = SceneRoots,
            Meshes = Meshes,
            Materials = Materials,
            Textures = Textures,
            Images = Images,
            Skins = Skins,
            Animations = Animations,
            Report = Report,
        };
}

/// <summary>
/// Where a mesh node's vertices are in the model's space: the node's world transform, or for a skinned node its
/// joints' matrices, which replace the node's transform as in the renderer.
/// </summary>
internal readonly struct Placement(Matrix4x4 world, Matrix4x4[]? joints)
{
    public Matrix4x4 World { get; } = world;

    public Matrix4x4[]? Joints { get; } = joints;

    public static Placement Of(Model model, int node, ReadOnlySpan<Matrix4x4> world)
    {
        int skin = EditTools.ValidSkin(model, model.Nodes[node]);
        if (skin < 0)
            return new Placement(world[node], null);
        var joints = new Matrix4x4[model.Skins[skin].Joints.Count];
        ModelPose.JointMatrices(model.Skins[skin], world, joints);
        return new Placement(world[node], joints);
    }

    /// <summary>The influences that place the primitive's vertices, or none when the node's transform places them.</summary>
    public ReadOnlySpan<JointInfluences> Influences(MeshPrimitive primitive) =>
        Joints is not null && EditTools.IsSkinned(primitive, Joints.Length) ? primitive.Influences.Span : default;

    public Matrix4x4 At(ReadOnlySpan<JointInfluences> influences, int vertex) =>
        influences.IsEmpty ? World : ModelPose.Blend(influences[vertex], Joints!);

    /// <summary>The primitive's vertices in the model's space, with morph weights applied when given.</summary>
    public Vector3[] Positions(MeshPrimitive primitive, ReadOnlySpan<float> weights = default)
    {
        ReadOnlySpan<Vector3> source = primitive.Positions.Span;
        var result = new Vector3[source.Length];
        source.CopyTo(result);
        for (int t = 0; t < primitive.Targets.Count && t < weights.Length; t++)
        {
            float weight = weights[t];
            ReadOnlySpan<Vector3> deltas = primitive.Targets[t].PositionDeltas.Span;
            if (weight == 0 || deltas.Length != result.Length)
                continue;
            for (int v = 0; v < result.Length; v++)
                result[v] += deltas[v] * weight;
        }

        ReadOnlySpan<JointInfluences> influences = Influences(primitive);
        for (int v = 0; v < result.Length; v++)
            result[v] = Vector3.Transform(result[v], At(influences, v));
        return result;
    }
}

/// <summary>
/// The vertices of several primitives joined where their positions are equal, so that a UV seam or a border between
/// two primitives does not separate them: each vertex has a point, and points are neighbours when an edge joins them.
/// A vertex's number is its index in its primitive plus <see cref="Offsets"/> of that primitive.
/// </summary>
internal sealed class Topology
{
    public int[] Offsets { get; private init; } = [];
    public int[] PointOf { get; private init; } = [];
    public int PointCount { get; private init; }
    public int[] NeighbourStart { get; private init; } = [];
    public int[] Neighbours { get; private init; } = [];

    public int VertexCount => PointOf.Length;

    public ReadOnlySpan<int> NeighboursOf(int point) =>
        Neighbours.AsSpan(NeighbourStart[point], NeighbourStart[point + 1] - NeighbourStart[point]);

    public static Topology Build(IReadOnlyList<MeshPrimitive> primitives) =>
        Build([.. primitives.Select(p => p.Positions)], [.. primitives.Select(p => p.Indices)]);

    public static Topology Build(ReadOnlyMemory<Vector3>[] positions, ReadOnlyMemory<uint>[] indices)
    {
        int[] offsets = new int[positions.Length + 1];
        for (int p = 0; p < positions.Length; p++)
            offsets[p + 1] = offsets[p] + positions[p].Length;
        int[] pointOf = new int[offsets[^1]];
        var points = new Dictionary<Vector3, int>();
        for (int p = 0; p < positions.Length; p++)
        {
            ReadOnlySpan<Vector3> span = positions[p].Span;
            for (int v = 0; v < span.Length; v++)
            {
                if (!points.TryGetValue(span[v], out int point))
                {
                    point = points.Count;
                    points[span[v]] = point;
                }

                pointOf[offsets[p] + v] = point;
            }
        }

        var edges = new List<long>();
        for (int p = 0; p < positions.Length; p++)
        {
            ReadOnlySpan<uint> span = indices[p].Span;
            int count = positions[p].Length;
            for (int t = 0; t + 2 < span.Length; t += 3)
            {
                if (span[t] >= count || span[t + 1] >= count || span[t + 2] >= count)
                    continue;
                int a = pointOf[offsets[p] + (int)span[t]];
                int b = pointOf[offsets[p] + (int)span[t + 1]];
                int c = pointOf[offsets[p] + (int)span[t + 2]];
                AddEdge(edges, a, b);
                AddEdge(edges, b, c);
                AddEdge(edges, c, a);
            }
        }

        edges.Sort();
        int[] start = new int[points.Count + 1];
        var neighbours = new List<int>(edges.Count);
        long previous = -1;
        foreach (long edge in edges)
        {
            if (edge == previous)
                continue;
            previous = edge;
            start[(int)(edge >> 32) + 1]++;
            neighbours.Add((int)(edge & 0xFFFFFFFF));
        }

        for (int i = 0; i < points.Count; i++)
            start[i + 1] += start[i];
        return new Topology
        {
            Offsets = offsets,
            PointOf = pointOf,
            PointCount = points.Count,
            NeighbourStart = start,
            Neighbours = [.. neighbours],
        };
    }

    private static void AddEdge(List<long> edges, int a, int b)
    {
        if (a == b)
            return;
        edges.Add(((long)a << 32) | (uint)b);
        edges.Add(((long)b << 32) | (uint)a);
    }
}

/// <summary>Joint weights being summed for one vertex; the four strongest are kept at the end.</summary>
internal ref struct InfluenceBlend(Span<ushort> joints, Span<float> weights)
{
    public const int Capacity = 32;

    private readonly Span<ushort> _joints = joints;
    private readonly Span<float> _weights = weights;
    private int _count;

    public void Clear() => _count = 0;

    public void Add(in JointInfluences at, float scale)
    {
        Add(at.Joint0, at.Weights.X * scale);
        Add(at.Joint1, at.Weights.Y * scale);
        Add(at.Joint2, at.Weights.Z * scale);
        Add(at.Joint3, at.Weights.W * scale);
    }

    public void Add(ushort joint, float weight)
    {
        if (!(weight > 0) || !float.IsFinite(weight))
            return;
        for (int i = 0; i < _count; i++)
        {
            if (_joints[i] == joint)
            {
                _weights[i] += weight;
                return;
            }
        }

        if (_count < _joints.Length)
        {
            _joints[_count] = joint;
            _weights[_count++] = weight;
            return;
        }

        // Full: the weakest gives way to a stronger one.
        int weakest = 0;
        for (int i = 1; i < _count; i++)
            if (_weights[i] < _weights[weakest])
                weakest = i;
        if (weight > _weights[weakest])
        {
            _joints[weakest] = joint;
            _weights[weakest] = weight;
        }
    }

    public float Weight(ushort joint)
    {
        for (int i = 0; i < _count; i++)
            if (_joints[i] == joint)
                return _weights[i];
        return 0;
    }

    public void Set(ushort joint, float weight)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_joints[i] == joint)
            {
                _weights[i] = MathF.Max(weight, 0);
                return;
            }
        }

        Add(joint, weight);
    }

    /// <summary>Drops the weakest joints other than <paramref name="joint"/> until at most <paramref name="limit"/> are left.</summary>
    public void DropWeakestExcept(ushort joint, int limit)
    {
        while (_count > limit)
        {
            int weakest = -1;
            for (int i = 0; i < _count; i++)
                if (_joints[i] != joint && (weakest < 0 || _weights[i] < _weights[weakest]))
                    weakest = i;
            if (weakest < 0)
                return;
            _count--;
            _joints[weakest] = _joints[_count];
            _weights[weakest] = _weights[_count];
        }
    }

    /// <summary>Scales every joint but one so that all weights sum to 1; a lone joint takes the whole weight.</summary>
    public void BalanceAround(ushort joint)
    {
        float kept = MathF.Min(Weight(joint), 1);
        float others = 0;
        for (int i = 0; i < _count; i++)
            if (_joints[i] != joint)
                others += _weights[i];
        if (!(others > 0))
            return;
        float scale = (1 - kept) / others;
        for (int i = 0; i < _count; i++)
            _weights[i] = _joints[i] == joint ? kept : _weights[i] * scale;
    }

    /// <summary>The strongest <paramref name="limit"/> joints, strongest first, their weights summing to 1.</summary>
    public readonly JointInfluences ToInfluences(int limit = 4, ushort fallbackJoint = 0)
    {
        Span<ushort> joint = [0, 0, 0, 0];
        Span<float> weight = [0, 0, 0, 0];
        Span<bool> taken = stackalloc bool[_count];
        float total = 0;
        for (int slot = 0; slot < limit && slot < 4; slot++)
        {
            int best = -1;
            for (int i = 0; i < _count; i++)
                if (!taken[i] && _weights[i] > 0 && (best < 0 || _weights[i] > _weights[best]))
                    best = i;
            if (best < 0)
                break;
            taken[best] = true;
            joint[slot] = _joints[best];
            weight[slot] = _weights[best];
            total += _weights[best];
        }

        if (!(total > 0) || !float.IsFinite(total))
            return new JointInfluences(fallbackJoint, 0, 0, 0, new Vector4(1, 0, 0, 0));
        return new JointInfluences(
            joint[0],
            joint[1],
            joint[2],
            joint[3],
            new Vector4(weight[0], weight[1], weight[2], weight[3]) / total
        );
    }
}

/// <summary>Helpers the editing operations share.</summary>
internal static class EditTools
{
    /// <summary>Every node's world transform in the rest pose.</summary>
    public static Matrix4x4[] RestWorld(Model model)
    {
        int count = model.Nodes.Count;
        var world = new Matrix4x4[count];
        // A node is composed once its parent is; a parent out of range or in a cycle is taken as no parent.
        var state = new byte[count];
        var chain = new Stack<int>();
        for (int i = 0; i < count; i++)
        {
            for (int at = i; (uint)at < (uint)count && state[at] == 0; at = model.Nodes[at].Parent)
            {
                state[at] = 1;
                chain.Push(at);
            }

            while (chain.Count > 0)
            {
                int node = chain.Pop();
                int parent = model.Nodes[node].Parent;
                world[node] =
                    (uint)parent < (uint)count && state[parent] == 2
                        ? model.Nodes[node].LocalTransform * world[parent]
                        : model.Nodes[node].LocalTransform;
                state[node] = 2;
            }
        }

        return world;
    }

    /// <summary>The node's skin when every joint is a node and has an inverse bind matrix, else -1.</summary>
    public static int ValidSkin(Model model, ModelNode node)
    {
        if (node.Skin is not int skin || (uint)skin >= (uint)model.Skins.Count)
            return -1;
        ModelSkin found = model.Skins[skin];
        return
            found.Joints.Count > 0
            && found.InverseBindMatrices.Count >= found.Joints.Count
            && found.Joints.All(joint => (uint)joint < (uint)model.Nodes.Count)
            ? skin
            : -1;
    }

    /// <summary>Whether every vertex has influences and each names a joint below <paramref name="joints"/>.</summary>
    public static bool IsSkinned(MeshPrimitive primitive, int joints)
    {
        ReadOnlySpan<JointInfluences> influences = primitive.Influences.Span;
        if (influences.Length != primitive.Positions.Length || influences.Length == 0)
            return false;
        foreach (JointInfluences at in influences)
            if (at.Joint0 >= joints || at.Joint1 >= joints || at.Joint2 >= joints || at.Joint3 >= joints)
                return false;
        return true;
    }

    /// <summary>The drawn mesh nodes, each once, with a mesh in range.</summary>
    public static List<int> MeshNodes(Model model) => [.. ModelScene.Instances(model).Select(instance => instance.Node)];

    public static Vector3 SafeNormalize(Vector3 value, Vector3 fallback = default)
    {
        float length = value.Length();
        return length > 0 && float.IsFinite(length) ? value / length : fallback;
    }

    public static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    public static float SmoothStep(float edge0, float edge1, float x)
    {
        if (!(edge1 > edge0))
            return x < edge0 ? 0 : 1;
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - (2 * t));
    }

    /// <summary>The transform for normals that goes with <paramref name="transform"/> for positions.</summary>
    public static Matrix4x4 NormalTransform(Matrix4x4 transform) =>
        Matrix4x4.Invert(transform, out Matrix4x4 inverse) ? Matrix4x4.Transpose(inverse) : transform;

    /// <summary>
    /// The point of triangle (a, b, c) closest to <paramref name="p"/>, as barycentric weights of a, b and c. The
    /// triangle may be degenerate.
    /// </summary>
    public static Vector3 ClosestBarycentric(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a;
        Vector3 ac = c - a;
        Vector3 ap = p - a;
        float d1 = Vector3.Dot(ab, ap);
        float d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0)
            return new Vector3(1, 0, 0);
        Vector3 bp = p - b;
        float d3 = Vector3.Dot(ab, bp);
        float d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3)
            return new Vector3(0, 1, 0);
        float vc = (d1 * d4) - (d3 * d2);
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
        {
            float v = Ratio(d1, d1 - d3);
            return new Vector3(1 - v, v, 0);
        }

        Vector3 cp = p - c;
        float d5 = Vector3.Dot(ab, cp);
        float d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6)
            return new Vector3(0, 0, 1);
        float vb = (d5 * d2) - (d1 * d6);
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
        {
            float w = Ratio(d2, d2 - d6);
            return new Vector3(1 - w, 0, w);
        }

        float va = (d3 * d6) - (d5 * d4);
        if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0)
        {
            float w = Ratio(d4 - d3, (d4 - d3) + (d5 - d6));
            return new Vector3(0, 1 - w, w);
        }

        float sum = va + vb + vc;
        if (!(MathF.Abs(sum) > 0) || !float.IsFinite(sum))
            return new Vector3(1, 0, 0);
        float bv = vb / sum;
        float bw = vc / sum;
        return new Vector3(1 - bv - bw, bv, bw);
    }

    private static float Ratio(float numerator, float denominator)
    {
        float ratio = numerator / denominator;
        return float.IsFinite(ratio) ? Math.Clamp(ratio, 0, 1) : 0;
    }

    /// <summary>Whether an attribute is present: one element per vertex.</summary>
    public static bool Has<T>(ReadOnlyMemory<T> attribute, int vertices) => vertices > 0 && attribute.Length == vertices;

    /// <summary>
    /// The primitive with only the vertices listed in <paramref name="newToOld"/>, in that order, and new indices.
    /// Every per-vertex attribute follows, morph deltas and influences included; an attribute of the wrong length is
    /// dropped.
    /// </summary>
    public static MeshPrimitive Gather(MeshPrimitive primitive, ReadOnlySpan<int> newToOld, uint[] indices)
    {
        int count = primitive.Positions.Length;
        var texCoords = new ReadOnlyMemory<Vector2>[primitive.TexCoords.Count];
        for (int set = 0; set < texCoords.Length; set++)
            texCoords[set] = Gather(primitive.TexCoords[set], newToOld, count);
        var targets = new MorphTarget[primitive.Targets.Count];
        for (int t = 0; t < targets.Length; t++)
        {
            targets[t] = new MorphTarget
            {
                PositionDeltas = Gather(primitive.Targets[t].PositionDeltas, newToOld, count),
                NormalDeltas = Gather(primitive.Targets[t].NormalDeltas, newToOld, count),
                TangentDeltas = Gather(primitive.Targets[t].TangentDeltas, newToOld, count),
            };
        }

        return new MeshPrimitive
        {
            Positions = Gather(primitive.Positions, newToOld, count),
            Normals = Gather(primitive.Normals, newToOld, count),
            Tangents = Gather(primitive.Tangents, newToOld, count),
            TexCoords = texCoords,
            Colors = Gather(primitive.Colors, newToOld, count),
            Influences = Gather(primitive.Influences, newToOld, count),
            Indices = indices,
            Material = primitive.Material,
            Targets = targets,
        };
    }

    private static ReadOnlyMemory<T> Gather<T>(ReadOnlyMemory<T> source, ReadOnlySpan<int> newToOld, int count)
    {
        if (source.Length != count || count == 0)
            return default;
        ReadOnlySpan<T> span = source.Span;
        var result = new T[newToOld.Length];
        for (int i = 0; i < result.Length; i++)
            result[i] = span[newToOld[i]];
        return result;
    }

    /// <summary>
    /// The primitive without the triangles <paramref name="remove"/> names and without the vertices no kept triangle
    /// uses. A triangle with an index out of range is removed too. Returns the primitive itself when nothing changes.
    /// </summary>
    public static MeshPrimitive RemoveTriangles(MeshPrimitive primitive, Func<int, bool> remove, out int removed)
    {
        ReadOnlySpan<uint> indices = primitive.Indices.Span;
        int count = primitive.Positions.Length;
        int triangles = indices.Length / 3;
        var kept = new List<uint>(indices.Length);
        for (int t = 0; t < triangles; t++)
        {
            uint a = indices[t * 3];
            uint b = indices[(t * 3) + 1];
            uint c = indices[(t * 3) + 2];
            if (a >= count || b >= count || c >= count || remove(t))
                continue;
            kept.Add(a);
            kept.Add(b);
            kept.Add(c);
        }

        removed = triangles - (kept.Count / 3);
        if (removed == 0 && indices.Length == triangles * 3)
            return primitive;
        return Compact(primitive, kept);
    }

    /// <summary>The primitive with the given indices and only the vertices they use.</summary>
    public static MeshPrimitive Compact(MeshPrimitive primitive, List<uint> indices)
    {
        int count = primitive.Positions.Length;
        int[] oldToNew = new int[count];
        Array.Fill(oldToNew, -1);
        var newToOld = new List<int>();
        uint[] result = new uint[indices.Count];
        for (int i = 0; i < result.Length; i++)
        {
            int old = (int)indices[i];
            if (oldToNew[old] < 0)
            {
                oldToNew[old] = newToOld.Count;
                newToOld.Add(old);
            }

            result[i] = (uint)oldToNew[old];
        }

        // Keep the original order of the vertices that stay.
        int[] order = [.. newToOld];
        Array.Sort(order);
        for (int i = 0; i < order.Length; i++)
            oldToNew[order[i]] = i;
        for (int i = 0; i < result.Length; i++)
            result[i] = (uint)oldToNew[(int)indices[i]];
        return Gather(primitive, order, result);
    }

    /// <summary>The model with one mesh replaced.</summary>
    public static Model WithMesh(Model model, int mesh, ModelMesh replacement)
    {
        ModelMesh[] meshes = [.. model.Meshes];
        meshes[mesh] = replacement;
        return new ModelEdit(model) { Meshes = meshes }.Build();
    }

    /// <summary>The mesh with other primitives and, when given, other target names and weights.</summary>
    public static ModelMesh WithPrimitives(
        ModelMesh mesh,
        IReadOnlyList<MeshPrimitive> primitives,
        IReadOnlyList<string>? targetNames = null,
        IReadOnlyList<float>? weights = null
    ) =>
        new()
        {
            Name = mesh.Name,
            Primitives = primitives,
            TargetNames = targetNames ?? mesh.TargetNames,
            Weights = weights ?? mesh.Weights,
        };

    /// <summary>
    /// The names of a mesh's targets, one per target: the mesh's own, and "target{i}" for a target the file did not
    /// name.
    /// </summary>
    public static List<string> TargetNames(ModelMesh mesh)
    {
        var names = new List<string>(mesh.TargetCount);
        for (int t = 0; t < mesh.TargetCount; t++)
            names.Add(t < mesh.TargetNames.Count ? mesh.TargetNames[t] : $"target{t}");
        return names;
    }

    /// <summary>
    /// The mesh with a named target added, or replaced when it has one of that name: one target per primitive, in the
    /// primitives' order.
    /// </summary>
    public static ModelMesh SetTarget(ModelMesh mesh, string name, IReadOnlyList<MorphTarget> perPrimitive)
    {
        List<string> names = TargetNames(mesh);
        int at = names.IndexOf(name);
        var primitives = new MeshPrimitive[mesh.Primitives.Count];
        for (int p = 0; p < primitives.Length; p++)
        {
            MeshPrimitive primitive = mesh.Primitives[p];
            // A primitive short of targets is padded so that every primitive has the mesh's number.
            var targets = new List<MorphTarget>(names.Count + 1);
            for (int t = 0; t < names.Count; t++)
                targets.Add(t < primitive.Targets.Count ? primitive.Targets[t] : new MorphTarget());
            if (at >= 0)
                targets[at] = perPrimitive[p];
            else
                targets.Add(perPrimitive[p]);
            primitives[p] = new PrimitiveEdit(primitive) { Targets = targets }.Build();
        }

        IReadOnlyList<float> weights = mesh.Weights;
        if (at < 0)
        {
            names.Add(name);
            if (weights.Count > 0)
            {
                var padded = new List<float>(weights);
                while (padded.Count < names.Count)
                    padded.Add(0);
                weights = padded;
            }
        }

        return WithPrimitives(mesh, primitives, names, weights);
    }

    /// <summary>The mesh without the targets whose names <paramref name="remove"/> accepts.</summary>
    public static ModelMesh RemoveTargets(ModelMesh mesh, Func<string, bool> remove)
    {
        List<string> names = TargetNames(mesh);
        var keep = new List<int>();
        for (int t = 0; t < names.Count; t++)
            if (!remove(names[t]))
                keep.Add(t);
        if (keep.Count == names.Count)
            return mesh;
        var primitives = new MeshPrimitive[mesh.Primitives.Count];
        for (int p = 0; p < primitives.Length; p++)
        {
            MeshPrimitive primitive = mesh.Primitives[p];
            primitives[p] = new PrimitiveEdit(primitive)
            {
                Targets = [.. keep.Where(t => t < primitive.Targets.Count).Select(t => primitive.Targets[t])],
            }.Build();
        }

        return WithPrimitives(
            mesh,
            primitives,
            [.. keep.Select(t => names[t])],
            mesh.Weights.Count == 0 ? mesh.Weights : [.. keep.Select(t => t < mesh.Weights.Count ? mesh.Weights[t] : 0)]
        );
    }

    /// <summary>
    /// Smooth vertex normals for the primitives of one mesh, joined where positions are equal. A face adds its
    /// area-weighted normal to a vertex when it meets the vertex's own faces at no more than the crease angle.
    /// </summary>
    public static Vector3[][] Normals(
        ReadOnlyMemory<Vector3>[] positions,
        ReadOnlyMemory<uint>[] indices,
        Topology topology,
        float creaseAngleDegrees = 180
    )
    {
        var result = new Vector3[positions.Length][];
        var pointSum = new Vector3[topology.PointCount];
        var own = new Vector3[topology.VertexCount];
        for (int p = 0; p < positions.Length; p++)
        {
            ReadOnlySpan<Vector3> at = positions[p].Span;
            ReadOnlySpan<uint> span = indices[p].Span;
            int offset = topology.Offsets[p];
            for (int t = 0; t + 2 < span.Length; t += 3)
            {
                if (span[t] >= at.Length || span[t + 1] >= at.Length || span[t + 2] >= at.Length)
                    continue;
                int a = (int)span[t];
                int b = (int)span[t + 1];
                int c = (int)span[t + 2];
                Vector3 normal = Vector3.Cross(at[b] - at[a], at[c] - at[a]);
                if (!IsFinite(normal))
                    continue;
                own[offset + a] += normal;
                own[offset + b] += normal;
                own[offset + c] += normal;
                pointSum[topology.PointOf[offset + a]] += normal;
                pointSum[topology.PointOf[offset + b]] += normal;
                pointSum[topology.PointOf[offset + c]] += normal;
            }
        }

        bool creased = creaseAngleDegrees < 180;
        Vector3[]? creasedSum = null;
        if (creased)
        {
            // A vertex takes the faces around its point that lie within the crease angle of its own faces.
            float limit = MathF.Cos(MathF.Max(creaseAngleDegrees, 0) * MathF.PI / 180);
            creasedSum = new Vector3[topology.VertexCount];
            var verticesOfPoint = new List<int>[topology.PointCount];
            for (int v = 0; v < topology.VertexCount; v++)
                (verticesOfPoint[topology.PointOf[v]] ??= []).Add(v);
            for (int p = 0; p < positions.Length; p++)
            {
                ReadOnlySpan<Vector3> at = positions[p].Span;
                ReadOnlySpan<uint> span = indices[p].Span;
                int offset = topology.Offsets[p];
                for (int t = 0; t + 2 < span.Length; t += 3)
                {
                    if (span[t] >= at.Length || span[t + 1] >= at.Length || span[t + 2] >= at.Length)
                        continue;
                    Vector3 normal = Vector3.Cross(
                        at[(int)span[t + 1]] - at[(int)span[t]],
                        at[(int)span[t + 2]] - at[(int)span[t]]
                    );
                    Vector3 unit = SafeNormalize(normal);
                    if (unit == default)
                        continue;
                    for (int corner = 0; corner < 3; corner++)
                    {
                        foreach (int vertex in verticesOfPoint[topology.PointOf[offset + (int)span[t + corner]]])
                        {
                            Vector3 reference = SafeNormalize(own[vertex]);
                            if (reference == default || Vector3.Dot(reference, unit) >= limit - 1e-6f)
                                creasedSum[vertex] += normal;
                        }
                    }
                }
            }
        }

        for (int p = 0; p < positions.Length; p++)
        {
            int offset = topology.Offsets[p];
            var normals = new Vector3[positions[p].Length];
            for (int v = 0; v < normals.Length; v++)
            {
                Vector3 sum = creased ? creasedSum![offset + v] : pointSum[topology.PointOf[offset + v]];
                normals[v] = SafeNormalize(sum, SafeNormalize(own[offset + v], Vector3.UnitY));
            }

            result[p] = normals;
        }

        return result;
    }

    /// <summary>Checks that a mesh index is in range.</summary>
    public static void CheckMesh(Model model, int mesh, string name)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentOutOfRangeException.ThrowIfNegative(mesh, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(mesh, model.Meshes.Count, name);
    }

    /// <summary>The first drawn node that places a mesh, or -1.</summary>
    public static int NodeOfMesh(Model model, int mesh)
    {
        foreach (int node in MeshNodes(model))
            if (model.Nodes[node].Mesh == mesh)
                return node;
        return -1;
    }
}
