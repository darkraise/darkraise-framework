using System.Numerics;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Editing;

/// <summary>What a model's meshes hold, each mesh counted once however many nodes place it.</summary>
/// <param name="Nodes">The nodes.</param>
/// <param name="MeshNodes">The nodes that draw a mesh.</param>
/// <param name="Meshes">The meshes.</param>
/// <param name="Primitives">The primitives of every mesh.</param>
/// <param name="Vertices">The vertices of every primitive.</param>
/// <param name="Triangles">The triangles of every primitive.</param>
/// <param name="DegenerateTriangles">The triangles without area or with an index out of range.</param>
/// <param name="SkinnedVertices">The vertices that have joint influences.</param>
/// <param name="Joints">The distinct joint nodes of every skin.</param>
/// <param name="MorphTargets">The distinct morph target names of every mesh.</param>
/// <param name="Materials">The materials.</param>
/// <param name="Animations">The animation clips.</param>
/// <param name="Bounds">The box around the drawn meshes in the rest pose.</param>
public sealed record ModelStatistics(
    int Nodes,
    int MeshNodes,
    int Meshes,
    int Primitives,
    long Vertices,
    long Triangles,
    long DegenerateTriangles,
    long SkinnedVertices,
    int Joints,
    int MorphTargets,
    int Materials,
    int Animations,
    ModelBounds Bounds
);

/// <summary>A model's surface in its rest pose, indexed, and where each indexed primitive comes from.</summary>
/// <param name="Index">The index; a hit's primitive is a position in <paramref name="Sources"/>.</param>
/// <param name="Sources">The node, mesh and primitive of each indexed primitive.</param>
public sealed record ModelSurface(MeshSurfaceIndex Index, IReadOnlyList<SurfaceSource> Sources);

/// <summary>One primitive of a model's surface as a node draws it.</summary>
/// <param name="Node">The node that places the mesh.</param>
/// <param name="Mesh">The mesh's index.</param>
/// <param name="Primitive">The primitive's index in the mesh.</param>
/// <param name="Positions">The primitive's vertices in the model's space, in the rest pose.</param>
public sealed record SurfaceSource(int Node, int Mesh, int Primitive, ReadOnlyMemory<Vector3> Positions);

/// <summary>
/// Geometry helpers over a whole model. Each returns a new model that shares the buffers it did not change.
/// </summary>
public static class ModelGeometry
{
    /// <summary>The nodes the scene draws a mesh at, each once, depth first from the scene roots.</summary>
    /// <param name="model">The model.</param>
    /// <returns>Each node's index and its mesh.</returns>
    public static IEnumerable<(int Node, ModelMesh Mesh)> MeshNodes(Model model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return ModelScene.Instances(model).Select(instance => (instance.Node, instance.Mesh));
    }

    /// <summary>
    /// The vertices of a mesh node in the model's space in the rest pose, one array per primitive. An unskinned node's
    /// vertices are moved by the node's world transform; a skinned node's by its joints at rest, which replaces the
    /// node's transform as the renderer does, so they are the stored positions when the rest pose is the bind pose.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="node">A node that places a mesh.</param>
    /// <returns>One array of positions per primitive of the node's mesh; none when the node has no mesh.</returns>
    public static Vector3[][] WorldPositions(Model model, int node)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentOutOfRangeException.ThrowIfNegative(node);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(node, model.Nodes.Count);
        if (model.Nodes[node].Mesh is not int mesh || (uint)mesh >= (uint)model.Meshes.Count)
            return [];
        Placement placement = Placement.Of(model, node, EditTools.RestWorld(model));
        return [.. model.Meshes[mesh].Primitives.Select(primitive => placement.Positions(primitive))];
    }

    /// <summary>The model's drawn surface in its rest pose, indexed for closest-point and ray queries.</summary>
    /// <param name="model">The model.</param>
    /// <param name="include">Which mesh nodes to index, or null for all.</param>
    /// <returns>The index and the origin of each indexed primitive.</returns>
    public static ModelSurface Surface(Model model, Func<int, bool>? include = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        Matrix4x4[] world = EditTools.RestWorld(model);
        var sources = new List<SurfaceSource>();
        var geometry = new List<SurfaceGeometry>();
        foreach (int node in EditTools.MeshNodes(model))
        {
            if (include is not null && !include(node))
                continue;
            int mesh = model.Nodes[node].Mesh!.Value;
            Placement placement = Placement.Of(model, node, world);
            for (int p = 0; p < model.Meshes[mesh].Primitives.Count; p++)
            {
                MeshPrimitive primitive = model.Meshes[mesh].Primitives[p];
                Vector3[] positions = placement.Positions(primitive);
                sources.Add(new SurfaceSource(node, mesh, p, positions));
                geometry.Add(new SurfaceGeometry(positions, primitive.Indices));
            }
        }

        return new ModelSurface(MeshSurfaceIndex.Build(geometry), sources);
    }

    /// <summary>The box around the model's drawn vertices in the rest pose.</summary>
    /// <param name="model">The model.</param>
    /// <returns>The box; empty when nothing is drawn.</returns>
    public static ModelBounds Bounds(Model model)
    {
        ArgumentNullException.ThrowIfNull(model);
        Matrix4x4[] world = EditTools.RestWorld(model);
        ModelBounds bounds = ModelBounds.Empty;
        foreach (int node in EditTools.MeshNodes(model))
        {
            Placement placement = Placement.Of(model, node, world);
            foreach (MeshPrimitive primitive in model.Meshes[model.Nodes[node].Mesh!.Value].Primitives)
            {
                foreach (Vector3 position in placement.Positions(primitive))
                    if (EditTools.IsFinite(position))
                        bounds = bounds.Include(position);
            }
        }

        return bounds;
    }

    /// <summary>Counts what the model holds.</summary>
    /// <param name="model">The model.</param>
    /// <returns>The counts.</returns>
    public static ModelStatistics Statistics(Model model)
    {
        ArgumentNullException.ThrowIfNull(model);
        int primitives = 0;
        long vertices = 0;
        long triangles = 0;
        long degenerate = 0;
        long skinned = 0;
        var targets = new HashSet<string>(StringComparer.Ordinal);
        foreach (ModelMesh mesh in model.Meshes)
        {
            foreach (string name in EditTools.TargetNames(mesh))
                targets.Add(name);
            foreach (MeshPrimitive primitive in mesh.Primitives)
            {
                primitives++;
                ReadOnlySpan<Vector3> positions = primitive.Positions.Span;
                ReadOnlySpan<uint> indices = primitive.Indices.Span;
                vertices += positions.Length;
                triangles += indices.Length / 3;
                if (primitive.Influences.Length == positions.Length)
                    skinned += positions.Length;
                for (int t = 0; t + 2 < indices.Length; t += 3)
                {
                    if (
                        indices[t] >= positions.Length
                        || indices[t + 1] >= positions.Length
                        || indices[t + 2] >= positions.Length
                    )
                    {
                        degenerate++;
                        continue;
                    }

                    Vector3 a = positions[(int)indices[t]];
                    float area = Vector3
                        .Cross(positions[(int)indices[t + 1]] - a, positions[(int)indices[t + 2]] - a)
                        .LengthSquared();
                    if (!(area > 0) || !float.IsFinite(area))
                        degenerate++;
                }
            }
        }

        return new ModelStatistics(
            model.Nodes.Count,
            EditTools.MeshNodes(model).Count,
            model.Meshes.Count,
            primitives,
            vertices,
            triangles,
            degenerate,
            skinned,
            model.Skins.SelectMany(skin => skin.Joints).Distinct().Count(),
            targets.Count,
            model.Materials.Count,
            model.Animations.Count,
            Bounds(model)
        );
    }

    /// <summary>
    /// Moves the whole model by <paramref name="transform"/>: what it draws, in any pose, is what it drew before,
    /// transformed. A rotation, a uniform scale and a translation are baked into the vertex data, the inverse bind
    /// matrices, the nodes' translations and the animations, with the translation itself left on the root nodes; so is
    /// any other transform when the model has neither skins nor animations. Otherwise, where baking would leave nodes
    /// that are no longer a translation, rotation and scale, the model is placed under one new root node named
    /// "Transform" that holds the transform.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="transform">The transform, for row vectors; it must be invertible and affine.</param>
    /// <returns>The moved model.</returns>
    public static Model Transform(Model model, Matrix4x4 transform)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (
            !Matrix4x4.Invert(transform, out _)
            || transform.M14 != 0
            || transform.M24 != 0
            || transform.M34 != 0
            || transform.M44 != 1
        )
            throw new ArgumentException("The transform must be affine and invertible.", nameof(transform));
        if (transform.IsIdentity)
            return model;

        Matrix4x4 linear = transform;
        linear.Translation = Vector3.Zero;
        Vector3 offset = transform.Translation;
        bool similar = IsSimilarity(linear, out float scale, out Quaternion rotation);
        bool rotates = similar && MathF.Abs(MathF.Abs(rotation.W) - 1) > 1e-6f;
        bool plain = model.Skins.Count == 0 && model.Animations.Count == 0;
        bool bake = similar ? !rotates || plain || !HasUnevenScale(model) : plain;
        return bake ? Bake(model, linear, offset, similar, scale, rotation) : Wrap(model, transform);
    }

    /// <summary>
    /// Scales and moves <paramref name="part"/> so that its rest-pose bounds fit <paramref name="target"/>, centre on
    /// centre.
    /// </summary>
    /// <param name="part">The model to fit.</param>
    /// <param name="target">The box to fit it to.</param>
    /// <param name="uniform">
    /// True to keep the part's proportions: it is scaled by the smallest of the three ratios, so it fits inside the box.
    /// False to stretch each axis to the box.
    /// </param>
    /// <returns>The fitted model; <paramref name="part"/> itself when it draws nothing or the box is empty.</returns>
    public static Model FitTo(Model part, ModelBounds target, bool uniform)
    {
        ArgumentNullException.ThrowIfNull(part);
        ModelBounds bounds = Bounds(part);
        if (bounds.IsEmpty || target.IsEmpty)
            return part;
        Vector3 size = bounds.Size;
        Vector3 wanted = target.Size;
        Vector3 scale = new(Ratio(wanted.X, size.X), Ratio(wanted.Y, size.Y), Ratio(wanted.Z, size.Z));
        if (uniform)
        {
            float smallest = float.PositiveInfinity;
            if (size.X > 0)
                smallest = MathF.Min(smallest, wanted.X / size.X);
            if (size.Y > 0)
                smallest = MathF.Min(smallest, wanted.Y / size.Y);
            if (size.Z > 0)
                smallest = MathF.Min(smallest, wanted.Z / size.Z);
            scale = new Vector3(float.IsFinite(smallest) && smallest > 0 ? smallest : 1);
        }

        return Transform(
            part,
            Matrix4x4.CreateTranslation(-bounds.Center)
                * Matrix4x4.CreateScale(scale)
                * Matrix4x4.CreateTranslation(target.Center)
        );
    }

    private static float Ratio(float wanted, float size) => size > 0 && wanted > 0 ? wanted / size : 1;

    private static bool IsSimilarity(Matrix4x4 linear, out float scale, out Quaternion rotation)
    {
        scale = 1;
        rotation = Quaternion.Identity;
        if (!Matrix4x4.Decompose(linear, out Vector3 scales, out rotation, out _))
            return false;
        scale = scales.X;
        float tolerance = 1e-5f * MathF.Abs(scale);
        return scale > 0 && MathF.Abs(scales.Y - scale) <= tolerance && MathF.Abs(scales.Z - scale) <= tolerance;
    }

    // Whether a node or a scale channel scales unevenly: rotating such a node leaves no translation, rotation and scale.
    private static bool HasUnevenScale(Model model)
    {
        foreach (ModelNode node in model.Nodes)
        {
            if (node.Rest is { } rest && !IsEven(rest.Scale))
                return true;
        }

        return model.Animations.Any(clip => clip.Channels.Any(channel => channel.Path == AnimationPath.Scale));
    }

    private static bool IsEven(Vector3 scale) =>
        MathF.Abs(scale.X - scale.Y) <= 1e-5f * MathF.Abs(scale.X) && MathF.Abs(scale.X - scale.Z) <= 1e-5f * MathF.Abs(scale.X);

    private static Model Wrap(Model model, Matrix4x4 transform)
    {
        int root = model.Nodes.Count;
        var roots = new List<int>();
        var nodes = new List<ModelNode>(root + 1);
        for (int i = 0; i < root; i++)
        {
            ModelNode node = model.Nodes[i];
            if (node.Parent < 0)
            {
                roots.Add(i);
                nodes.Add(new NodeEdit(node) { Parent = root }.Build());
            }
            else
            {
                nodes.Add(node);
            }
        }

        nodes.Add(
            new ModelNode
            {
                Name = "Transform",
                Children = roots,
                LocalTransform = transform,
                Rest = TryDecompose(transform),
            }
        );
        // The scene keeps the roots it drew; those without a parent are now drawn through the new root.
        IReadOnlyList<int> sceneRoots =
            model.SceneRoots.Count == 0
                ? []
                : [.. model.SceneRoots.Where(node => (uint)node < (uint)root && model.Nodes[node].Parent >= 0), root];
        if (model.SceneRoots.Count > 0 && roots.Any(node => !model.SceneRoots.Contains(node)))
        {
            // Some parentless nodes were not drawn: keep them out of the scene by leaving them without a parent.
            for (int i = 0; i < root; i++)
            {
                if (model.Nodes[i].Parent < 0 && !model.SceneRoots.Contains(i))
                    nodes[i] = model.Nodes[i];
            }

            nodes[root] = new NodeEdit(nodes[root]) { Children = [.. roots.Where(model.SceneRoots.Contains)] }.Build();
        }

        return new ModelEdit(model) { Nodes = nodes, SceneRoots = sceneRoots }.Build();
    }

    internal static NodeTransform? TryDecompose(Matrix4x4 matrix)
    {
        if (!Matrix4x4.Decompose(matrix, out Vector3 scale, out Quaternion rotation, out Vector3 translation))
            return null;
        var rest = new NodeTransform(translation, Quaternion.Normalize(rotation), scale);
        Matrix4x4 back = rest.ToMatrix();
        float size = 0;
        float error = 0;
        for (int row = 0; row < 4; row++)
        {
            for (int column = 0; column < 4; column++)
            {
                size = MathF.Max(size, MathF.Abs(matrix[row, column]));
                error = MathF.Max(error, MathF.Abs(matrix[row, column] - back[row, column]));
            }
        }

        return error <= 1e-4f * MathF.Max(size, 1e-6f) ? rest : null;
    }

    private static Model Bake(Model model, Matrix4x4 linear, Vector3 offset, bool similar, float scale, Quaternion rotation)
    {
        Matrix4x4.Invert(linear, out Matrix4x4 inverse);
        bool mirrored = linear.GetDeterminant() < 0;
        // Normals and normal deltas keep their length under a rotation with a uniform scale.
        float unit = MathF.Cbrt(MathF.Abs(linear.GetDeterminant()));
        Matrix4x4 normalTransform = Matrix4x4.Transpose(inverse) * unit;
        Matrix4x4 tangentTransform = linear * (1 / unit);

        var meshes = new ModelMesh[model.Meshes.Count];
        for (int m = 0; m < meshes.Length; m++)
        {
            ModelMesh mesh = model.Meshes[m];
            meshes[m] = EditTools.WithPrimitives(
                mesh,
                [
                    .. mesh.Primitives.Select(primitive =>
                        BakePrimitive(primitive, linear, normalTransform, tangentTransform, mirrored)
                    ),
                ]
            );
        }

        var nodes = new ModelNode[model.Nodes.Count];
        for (int i = 0; i < nodes.Length; i++)
        {
            ModelNode node = model.Nodes[i];
            Matrix4x4 local = inverse * node.LocalTransform * linear;
            if (node.Parent < 0)
                local.Translation += offset;
            NodeTransform? rest = null;
            if (node.Rest is { } old)
            {
                if (similar)
                {
                    // Exact for a rotation with a uniform scale: only the translation and the rotation's frame change.
                    Quaternion turned = Quaternion.Concatenate(
                        Quaternion.Concatenate(Quaternion.Inverse(rotation), old.Rotation),
                        rotation
                    );
                    Vector3 translation =
                        Vector3.TransformNormal(old.Translation, linear) + (node.Parent < 0 ? offset : Vector3.Zero);
                    var kept = new NodeTransform(translation, Quaternion.Normalize(turned), old.Scale);
                    rest = IsEven(old.Scale) || MathF.Abs(MathF.Abs(rotation.W) - 1) <= 1e-6f ? kept : TryDecompose(local);
                    if (rest == kept)
                        local = kept.ToMatrix();
                }
                else
                {
                    rest = TryDecompose(local);
                }
            }

            nodes[i] = new NodeEdit(node) { LocalTransform = local, Rest = rest }.Build();
        }

        var skins = new ModelSkin[model.Skins.Count];
        for (int s = 0; s < skins.Length; s++)
        {
            ModelSkin skin = model.Skins[s];
            skins[s] = new ModelSkin
            {
                Name = skin.Name,
                Joints = skin.Joints,
                InverseBindMatrices = [.. skin.InverseBindMatrices.Select(matrix => inverse * matrix * linear)],
                Skeleton = skin.Skeleton,
            };
        }

        IReadOnlyList<ModelAnimation> animations = model.Animations;
        if (similar && animations.Count > 0)
            animations = [.. animations.Select(clip => BakeClip(model, clip, linear, offset, rotation))];
        return new ModelEdit(model)
        {
            Nodes = nodes,
            Meshes = meshes,
            Skins = skins,
            Animations = animations,
        }.Build();
    }

    private static ModelAnimation BakeClip(
        Model model,
        ModelAnimation clip,
        Matrix4x4 linear,
        Vector3 offset,
        Quaternion rotation
    )
    {
        var channels = new AnimationChannel[clip.Channels.Count];
        Quaternion back = Quaternion.Inverse(rotation);
        for (int c = 0; c < channels.Length; c++)
        {
            AnimationChannel channel = clip.Channels[c];
            channels[c] = channel;
            if (channel.Path == AnimationPath.Scale)
                continue;
            bool root = (uint)channel.Node < (uint)model.Nodes.Count && model.Nodes[channel.Node].Parent < 0;
            bool cubic = channel.Interpolation == AnimationInterpolation.CubicSpline;
            float[] values = channel.Values.ToArray();
            if (channel.Path == AnimationPath.Translation)
            {
                for (int i = 0; i + 2 < values.Length; i += 3)
                {
                    Vector3 value = Vector3.TransformNormal(new Vector3(values[i], values[i + 1], values[i + 2]), linear);
                    // Of a cubic key's three vectors only the middle one is a position; tangents are not moved.
                    if (root && (!cubic || (i / 3) % 3 == 1))
                        value += offset;
                    (values[i], values[i + 1], values[i + 2]) = (value.X, value.Y, value.Z);
                }
            }
            else
            {
                for (int i = 0; i + 3 < values.Length; i += 4)
                {
                    var value = new Quaternion(values[i], values[i + 1], values[i + 2], values[i + 3]);
                    value = Quaternion.Concatenate(Quaternion.Concatenate(back, value), rotation);
                    (values[i], values[i + 1], values[i + 2], values[i + 3]) = (value.X, value.Y, value.Z, value.W);
                }
            }

            channels[c] = new AnimationChannel
            {
                Node = channel.Node,
                Path = channel.Path,
                Interpolation = channel.Interpolation,
                Times = channel.Times,
                Values = values,
            };
        }

        return new ModelAnimation
        {
            Name = clip.Name,
            Channels = channels,
            Rate = clip.Rate,
        };
    }

    private static MeshPrimitive BakePrimitive(
        MeshPrimitive primitive,
        Matrix4x4 linear,
        Matrix4x4 normalTransform,
        Matrix4x4 tangentTransform,
        bool mirrored
    )
    {
        var edit = new PrimitiveEdit(primitive) { Positions = Map(primitive.Positions, linear) };
        if (primitive.Normals.Length > 0)
        {
            Vector3[] normals = Map(primitive.Normals, normalTransform);
            ReadOnlySpan<Vector3> old = primitive.Normals.Span;
            for (int v = 0; v < normals.Length; v++)
                normals[v] = EditTools.SafeNormalize(normals[v], old[v]);
            edit.Normals = normals;
        }

        if (primitive.Tangents.Length > 0)
        {
            ReadOnlySpan<Vector4> old = primitive.Tangents.Span;
            var tangents = new Vector4[old.Length];
            for (int v = 0; v < tangents.Length; v++)
            {
                Vector3 direction = EditTools.SafeNormalize(
                    Vector3.TransformNormal(old[v].AsVector3(), linear),
                    old[v].AsVector3()
                );
                tangents[v] = new Vector4(direction, mirrored ? -old[v].W : old[v].W);
            }

            edit.Tangents = tangents;
        }

        if (mirrored)
        {
            // A mirror turns every triangle inside out: swap two corners to keep the front faces in front.
            uint[] indices = primitive.Indices.ToArray();
            for (int t = 0; t + 2 < indices.Length; t += 3)
                (indices[t + 1], indices[t + 2]) = (indices[t + 2], indices[t + 1]);
            edit.Indices = indices;
        }

        if (primitive.Targets.Count > 0)
        {
            edit.Targets =
            [
                .. primitive.Targets.Select(target => new MorphTarget
                {
                    PositionDeltas = target.PositionDeltas.Length > 0 ? Map(target.PositionDeltas, linear) : default,
                    NormalDeltas = target.NormalDeltas.Length > 0 ? Map(target.NormalDeltas, normalTransform) : default,
                    TangentDeltas = target.TangentDeltas.Length > 0 ? Map(target.TangentDeltas, tangentTransform) : default,
                }),
            ];
        }

        return edit.Build();
    }

    private static Vector3[] Map(ReadOnlyMemory<Vector3> source, Matrix4x4 linear)
    {
        ReadOnlySpan<Vector3> span = source.Span;
        var result = new Vector3[span.Length];
        for (int i = 0; i < result.Length; i++)
            result[i] = Vector3.TransformNormal(span[i], linear);
        return result;
    }

    /// <summary>
    /// Replaces every primitive's normals with smooth ones computed from its triangles, each weighted by its area.
    /// Vertices at the same position share a normal, across UV seams and primitives of one mesh, unless their faces
    /// meet at more than the crease angle. Morph targets' normal deltas are recomputed to match.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="creaseAngleDegrees">The angle between two faces above which their edge stays sharp; 180 smooths everything.</param>
    /// <returns>The model with new normals.</returns>
    public static Model RecomputeNormals(Model model, float creaseAngleDegrees = 180)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!(creaseAngleDegrees >= 0 && creaseAngleDegrees <= 180))
            throw new ArgumentOutOfRangeException(nameof(creaseAngleDegrees), "The crease angle is from 0 to 180 degrees.");
        var meshes = new ModelMesh[model.Meshes.Count];
        for (int m = 0; m < meshes.Length; m++)
            meshes[m] = RecomputeNormals(model.Meshes[m], creaseAngleDegrees);
        return new ModelEdit(model) { Meshes = meshes }.Build();
    }

    internal static ModelMesh RecomputeNormals(ModelMesh mesh, float creaseAngleDegrees)
    {
        if (mesh.Primitives.Count == 0)
            return mesh;
        ReadOnlyMemory<Vector3>[] positions = [.. mesh.Primitives.Select(p => p.Positions)];
        ReadOnlyMemory<uint>[] indices = [.. mesh.Primitives.Select(p => p.Indices)];
        Topology topology = Topology.Build(positions, indices);
        Vector3[][] normals = EditTools.Normals(positions, indices, topology, creaseAngleDegrees);
        var edits = new PrimitiveEdit[mesh.Primitives.Count];
        for (int p = 0; p < edits.Length; p++)
            edits[p] = new PrimitiveEdit(mesh.Primitives[p]) { Normals = normals[p] };

        for (int t = 0; t < mesh.TargetCount; t++)
        {
            if (!mesh.Primitives.Any(p => t < p.Targets.Count && p.Targets[t].NormalDeltas.Length > 0))
                continue;
            Vector3[][] deltas = TargetNormalDeltas(mesh, t, topology, normals, creaseAngleDegrees);
            for (int p = 0; p < edits.Length; p++)
            {
                MorphTarget[] targets = [.. edits[p].Targets];
                if (t >= targets.Length)
                    continue;
                targets[t] = new MorphTarget
                {
                    PositionDeltas = targets[t].PositionDeltas,
                    NormalDeltas = deltas[p],
                    TangentDeltas = targets[t].TangentDeltas,
                };
                edits[p].Targets = targets;
            }
        }

        return EditTools.WithPrimitives(mesh, [.. edits.Select(edit => edit.Build())]);
    }

    /// <summary>
    /// The normal deltas of one target of a mesh: the smooth normals of the mesh with the target fully applied, less
    /// <paramref name="baseNormals"/>. One array per primitive.
    /// </summary>
    internal static Vector3[][] TargetNormalDeltas(
        ModelMesh mesh,
        int target,
        Topology topology,
        Vector3[][] baseNormals,
        float creaseAngleDegrees = 180
    )
    {
        var moved = new ReadOnlyMemory<Vector3>[mesh.Primitives.Count];
        for (int p = 0; p < moved.Length; p++)
        {
            MeshPrimitive primitive = mesh.Primitives[p];
            Vector3[] positions = primitive.Positions.ToArray();
            if (target < primitive.Targets.Count && primitive.Targets[target].PositionDeltas.Length == positions.Length)
            {
                ReadOnlySpan<Vector3> deltas = primitive.Targets[target].PositionDeltas.Span;
                for (int v = 0; v < positions.Length; v++)
                    positions[v] += deltas[v];
            }

            moved[p] = positions;
        }

        // The base mesh's joins are kept: a target must not tear the vertices it moves apart.
        Vector3[][] normals = EditTools.Normals(moved, [.. mesh.Primitives.Select(p => p.Indices)], topology, creaseAngleDegrees);
        for (int p = 0; p < normals.Length; p++)
        for (int v = 0; v < normals[p].Length; v++)
            normals[p][v] -= baseNormals[p][v];
        return normals;
    }

    /// <summary>
    /// Computes every primitive's tangents from its normals and first texture coordinate set: XYZ is the direction U
    /// grows in, and W is 1 or -1, the sign of the bitangent. A primitive without texture coordinates is left as it
    /// is; one without normals is given tangents against smooth normals, which are not stored.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <returns>The model with tangents.</returns>
    public static Model ComputeTangents(Model model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var meshes = new ModelMesh[model.Meshes.Count];
        for (int m = 0; m < meshes.Length; m++)
        {
            ModelMesh mesh = model.Meshes[m];
            meshes[m] = EditTools.WithPrimitives(mesh, [.. mesh.Primitives.Select(TangentsOf)]);
        }

        return new ModelEdit(model) { Meshes = meshes }.Build();
    }

    private static MeshPrimitive TangentsOf(MeshPrimitive primitive)
    {
        int count = primitive.Positions.Length;
        if (count == 0 || primitive.TexCoords.Count == 0 || primitive.TexCoords[0].Length != count)
            return primitive;
        ReadOnlySpan<Vector3> positions = primitive.Positions.Span;
        ReadOnlySpan<Vector2> uv = primitive.TexCoords[0].Span;
        ReadOnlySpan<uint> indices = primitive.Indices.Span;
        ReadOnlySpan<Vector3> normals =
            primitive.Normals.Length == count
                ? primitive.Normals.Span
                : EditTools.Normals([primitive.Positions], [primitive.Indices], Topology.Build([primitive]))[0];
        var along = new Vector3[count];
        var across = new Vector3[count];
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            if (indices[t] >= count || indices[t + 1] >= count || indices[t + 2] >= count)
                continue;
            int a = (int)indices[t];
            int b = (int)indices[t + 1];
            int c = (int)indices[t + 2];
            Vector3 e1 = positions[b] - positions[a];
            Vector3 e2 = positions[c] - positions[a];
            Vector2 d1 = uv[b] - uv[a];
            Vector2 d2 = uv[c] - uv[a];
            float determinant = (d1.X * d2.Y) - (d2.X * d1.Y);
            if (determinant == 0 || !float.IsFinite(determinant))
                continue;
            float r = 1 / determinant;
            Vector3 tangent = ((e1 * d2.Y) - (e2 * d1.Y)) * r;
            Vector3 bitangent = ((e2 * d1.X) - (e1 * d2.X)) * r;
            if (!EditTools.IsFinite(tangent) || !EditTools.IsFinite(bitangent))
                continue;
            along[a] += tangent;
            along[b] += tangent;
            along[c] += tangent;
            across[a] += bitangent;
            across[b] += bitangent;
            across[c] += bitangent;
        }

        var tangents = new Vector4[count];
        for (int v = 0; v < count; v++)
        {
            Vector3 normal = normals[v];
            Vector3 tangent = EditTools.SafeNormalize(along[v] - (normal * Vector3.Dot(normal, along[v])));
            if (tangent == default)
            {
                // No usable UV direction: any direction at right angles to the normal.
                Vector3 axis = MathF.Abs(normal.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
                tangent = EditTools.SafeNormalize(Vector3.Cross(axis, normal), Vector3.UnitX);
            }

            float sign = Vector3.Dot(Vector3.Cross(normal, tangent), across[v]) < 0 ? -1 : 1;
            tangents[v] = new Vector4(tangent, sign);
        }

        return new PrimitiveEdit(primitive) { Tangents = tangents }.Build();
    }

    /// <summary>
    /// Joins the vertices of each primitive that are within <paramref name="epsilon"/> of each other and agree in
    /// texture coordinates, colour and joint influences, then drops the triangles left without area and the vertices
    /// no triangle uses. Joined vertices take the average normal and tangent; UV seams stay. This is what turns
    /// unindexed triangles into a connected mesh.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="epsilon">The largest distance between two vertices joined; 0 joins equal positions only.</param>
    /// <param name="keepNormalSeams">True to also keep apart vertices whose normals differ, which keeps hard edges.</param>
    /// <returns>The welded model.</returns>
    public static Model Weld(Model model, float epsilon, bool keepNormalSeams = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!(epsilon >= 0) || !float.IsFinite(epsilon))
            throw new ArgumentOutOfRangeException(nameof(epsilon), "The distance must be zero or more.");
        var meshes = new ModelMesh[model.Meshes.Count];
        for (int m = 0; m < meshes.Length; m++)
        {
            ModelMesh mesh = model.Meshes[m];
            meshes[m] = EditTools.WithPrimitives(mesh, [.. mesh.Primitives.Select(p => Weld(p, epsilon, keepNormalSeams))]);
        }

        return new ModelEdit(model) { Meshes = meshes }.Build();
    }

    private static MeshPrimitive Weld(MeshPrimitive primitive, float epsilon, bool keepNormalSeams)
    {
        int count = primitive.Positions.Length;
        if (count == 0)
            return primitive;
        ReadOnlySpan<Vector3> positions = primitive.Positions.Span;
        ReadOnlySpan<Vector3> normals = primitive.Normals.Length == count ? primitive.Normals.Span : default;
        ReadOnlySpan<Vector4> colors = primitive.Colors.Length == count ? primitive.Colors.Span : default;
        ReadOnlySpan<JointInfluences> influences = primitive.Influences.Length == count ? primitive.Influences.Span : default;
        float cell = MathF.Max(epsilon, 1e-12f);
        float limit = epsilon * epsilon;
        var cells = new Dictionary<(long, long, long), List<int>>();
        int[] keptOf = new int[count];
        for (int v = 0; v < count; v++)
        {
            keptOf[v] = v;
            Vector3 at = positions[v];
            if (!EditTools.IsFinite(at))
                continue;
            (long x, long y, long z) = epsilon > 0 ? Cell(at, cell) : ExactCell(at);
            int match = -1;
            int reach = epsilon > 0 ? 1 : 0;
            for (long dx = -reach; dx <= reach && match < 0; dx++)
            {
                for (long dy = -reach; dy <= reach && match < 0; dy++)
                {
                    for (long dz = -reach; dz <= reach && match < 0; dz++)
                    {
                        if (!cells.TryGetValue((x + dx, y + dy, z + dz), out List<int>? candidates))
                            continue;
                        foreach (int other in candidates)
                        {
                            if (Vector3.DistanceSquared(positions[other], at) > limit)
                                continue;
                            if (keepNormalSeams && !normals.IsEmpty && Vector3.Dot(normals[other], normals[v]) < 0.999f)
                                continue;
                            if (!colors.IsEmpty && Vector4.DistanceSquared(colors[other], colors[v]) > 1e-6f)
                                continue;
                            if (!influences.IsEmpty && influences[other] != influences[v])
                                continue;
                            if (!SameTexCoords(primitive, other, v))
                                continue;
                            match = other;
                            break;
                        }
                    }
                }
            }

            if (match >= 0)
            {
                keptOf[v] = match;
                continue;
            }

            if (!cells.TryGetValue((x, y, z), out List<int>? own))
                cells[(x, y, z)] = own = [];
            own.Add(v);
        }

        ReadOnlySpan<uint> indices = primitive.Indices.Span;
        var kept = new List<uint>(indices.Length);
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            if (indices[t] >= count || indices[t + 1] >= count || indices[t + 2] >= count)
                continue;
            int a = keptOf[(int)indices[t]];
            int b = keptOf[(int)indices[t + 1]];
            int c = keptOf[(int)indices[t + 2]];
            if (a == b || b == c || a == c)
                continue;
            kept.Add((uint)a);
            kept.Add((uint)b);
            kept.Add((uint)c);
        }

        var edit = new PrimitiveEdit(primitive);
        if (!normals.IsEmpty)
        {
            var sum = new Vector3[count];
            for (int v = 0; v < count; v++)
                sum[keptOf[v]] += normals[v];
            for (int v = 0; v < count; v++)
                sum[v] = EditTools.SafeNormalize(sum[v], normals[v]);
            edit.Normals = sum;
        }

        if (primitive.Tangents.Length == count)
        {
            ReadOnlySpan<Vector4> tangents = primitive.Tangents.Span;
            var sum = new Vector3[count];
            for (int v = 0; v < count; v++)
                sum[keptOf[v]] += tangents[v].AsVector3();
            var result = new Vector4[count];
            for (int v = 0; v < count; v++)
                result[v] = new Vector4(EditTools.SafeNormalize(sum[v], tangents[v].AsVector3()), tangents[v].W);
            edit.Tangents = result;
        }

        return EditTools.Compact(edit.Build(), kept);
    }

    private static (long, long, long) Cell(Vector3 at, float cell) =>
        ((long)MathF.Floor(at.X / cell), (long)MathF.Floor(at.Y / cell), (long)MathF.Floor(at.Z / cell));

    // Equal positions share a cell; adding 0 makes -0 the same as 0.
    private static (long, long, long) ExactCell(Vector3 at) =>
        (
            BitConverter.SingleToInt32Bits(at.X + 0f),
            BitConverter.SingleToInt32Bits(at.Y + 0f),
            BitConverter.SingleToInt32Bits(at.Z + 0f)
        );

    private static bool SameTexCoords(MeshPrimitive primitive, int a, int b)
    {
        foreach (ReadOnlyMemory<Vector2> set in primitive.TexCoords)
        {
            if (set.Length != primitive.Positions.Length)
                continue;
            ReadOnlySpan<Vector2> span = set.Span;
            if (Vector2.DistanceSquared(span[a], span[b]) > 1e-10f)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Removes triangles from one primitive, and the vertices no remaining triangle uses, with their influences and
    /// morph deltas.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="mesh">The mesh's index.</param>
    /// <param name="primitive">The primitive's index in the mesh.</param>
    /// <param name="removeTriangle">Given a triangle's index, whether to remove it.</param>
    /// <returns>The model without those triangles; the model itself when none is removed.</returns>
    public static Model RemoveTriangles(Model model, int mesh, int primitive, Func<int, bool> removeTriangle)
    {
        EditTools.CheckMesh(model, mesh, nameof(mesh));
        ArgumentNullException.ThrowIfNull(removeTriangle);
        ArgumentOutOfRangeException.ThrowIfNegative(primitive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(primitive, model.Meshes[mesh].Primitives.Count);
        MeshPrimitive old = model.Meshes[mesh].Primitives[primitive];
        MeshPrimitive changed = EditTools.RemoveTriangles(old, removeTriangle, out _);
        if (ReferenceEquals(old, changed))
            return model;
        MeshPrimitive[] primitives = [.. model.Meshes[mesh].Primitives];
        primitives[primitive] = changed;
        return EditTools.WithMesh(model, mesh, EditTools.WithPrimitives(model.Meshes[mesh], primitives));
    }
}
