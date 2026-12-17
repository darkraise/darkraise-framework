using System.Numerics;

namespace Darkraise.Models.Editing;

/// <summary>What a <see cref="Deformer"/> does to the vertices it reaches.</summary>
public enum DeformerKind
{
    /// <summary>Moves each vertex along its normal by <see cref="Deformer.Amount"/>'s X; negative deflates.</summary>
    Inflate,

    /// <summary>Moves each vertex by <see cref="Deformer.Amount"/>.</summary>
    Move,

    /// <summary>Scales each vertex about <see cref="Deformer.Center"/> by <see cref="Deformer.Amount"/>, a factor per axis.</summary>
    Scale,

    /// <summary>
    /// Scales each vertex away from the line through <see cref="Deformer.Center"/> along <see cref="Deformer.Axis"/>
    /// by <see cref="Deformer.Amount"/>'s X: thicker or thinner, never longer.
    /// </summary>
    Radial,

    /// <summary>
    /// Moves each vertex toward the plane through <see cref="Deformer.Center"/> across <see cref="Deformer.Axis"/> by
    /// <see cref="Deformer.Amount"/>'s X, a share of its distance (1 puts it on the plane): an eyelid closing on its line.
    /// </summary>
    Flatten,
}

/// <summary>
/// One shape change in the model's space in its rest pose: it acts in full at <see cref="Center"/> and fades smoothly
/// to nothing at <see cref="Radius"/>.
/// </summary>
public sealed record Deformer
{
    /// <summary>What the deformer does.</summary>
    public DeformerKind Kind { get; init; }

    /// <summary>The centre of the deformer's reach.</summary>
    public Vector3 Center { get; init; }

    /// <summary>The distance from the centre at which the deformer no longer acts.</summary>
    public float Radius { get; init; } = 1;

    /// <summary>How much: a distance, an offset or a factor, as <see cref="Kind"/> says.</summary>
    public Vector3 Amount { get; init; }

    /// <summary>The axis of a <see cref="DeformerKind.Radial"/> deformer.</summary>
    public Vector3 Axis { get; init; } = Vector3.UnitY;

    /// <summary>
    /// True to also apply the deformer mirrored across the plane x = 0, for a body's left and right. A deformer centred
    /// on that plane then acts twice.
    /// </summary>
    public bool Mirror { get; init; }

    /// <summary>
    /// The reach on each axis as a share of <see cref="Radius"/>: (1, 1, 1) reaches a sphere, (1.5, 0.6, 1) a wide, low
    /// ellipsoid such as an eye's or a mouth's.
    /// </summary>
    public Vector3 Reach { get; init; } = Vector3.One;

    /// <summary>
    /// The share of the reach, 0 to 1, within which the deformer acts in full before it fades: 0 fades from the
    /// centre; 0.7 keeps a lid closed over the whole eye.
    /// </summary>
    public float Core { get; init; }
}

/// <summary>Which meshes <see cref="MorphBuilder.Add"/> gives the target.</summary>
public sealed record MorphBuilderOptions
{
    /// <summary>The indices of the meshes to give the target, or null for every drawn mesh.</summary>
    public IReadOnlyCollection<int>? OnlyMeshes { get; init; }
}

/// <summary>Builds, bakes and removes morph targets. Each operation returns a new model that shares the buffers it did not change.</summary>
public static class MorphBuilder
{
    /// <summary>
    /// Adds a named morph target to every drawn mesh, replacing one of that name: what the deformers, applied one
    /// after another, do to the mesh in its rest pose. A mesh the deformers do not reach still gets the target, empty,
    /// so that one slider drives every mesh. Normal deltas are computed from the deformed mesh where it has normals.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="targetName">The target's name.</param>
    /// <param name="deformers">The shape changes, in the model's space.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <returns>The model with the target.</returns>
    public static Model Add(
        Model model,
        string targetName,
        IReadOnlyList<Deformer> deformers,
        MorphBuilderOptions? options = null
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrEmpty(targetName);
        ArgumentNullException.ThrowIfNull(deformers);
        foreach (Deformer deformer in deformers)
        {
            ArgumentNullException.ThrowIfNull(deformer, nameof(deformers));
            if (!(deformer.Radius > 0) || !EditTools.IsFinite(deformer.Center) || !EditTools.IsFinite(deformer.Amount))
                throw new ArgumentException(
                    "A deformer needs a positive radius and a finite centre and amount.",
                    nameof(deformers)
                );
            if (!Enum.IsDefined(deformer.Kind))
                throw new ArgumentException("A deformer's kind is not known.", nameof(deformers));
        }

        Matrix4x4[] world = EditTools.RestWorld(model);
        ModelMesh[] meshes = [.. model.Meshes];
        var baseNormals = new Dictionary<int, (Topology Topology, Vector3[][] Normals)>();
        var seen = new HashSet<int>();
        bool changed = false;
        foreach (int node in EditTools.MeshNodes(model))
        {
            int meshIndex = model.Nodes[node].Mesh!.Value;
            if (!seen.Add(meshIndex) || (options?.OnlyMeshes is { } only && !only.Contains(meshIndex)))
                continue;
            ModelMesh mesh = model.Meshes[meshIndex];
            if (mesh.Primitives.Count == 0)
                continue;
            Placement placement = Placement.Of(model, node, world);
            Vector3[][] rest = [.. mesh.Primitives.Select(primitive => placement.Positions(primitive))];
            Vector3[][] moved = [.. rest.Select(positions => (Vector3[])positions.Clone())];
            ReadOnlyMemory<uint>[] indices = [.. mesh.Primitives.Select(primitive => primitive.Indices)];
            // Vertices at one place share a normal, so that inflating does not open the mesh along its seams.
            Topology topology = Topology.Build([.. rest.Select(positions => (ReadOnlyMemory<Vector3>)positions)], indices);
            foreach (Deformer deformer in deformers)
            {
                Vector3[][]? normals =
                    deformer.Kind == DeformerKind.Inflate
                        ? EditTools.Normals([.. moved.Select(positions => (ReadOnlyMemory<Vector3>)positions)], indices, topology)
                        : null;
                for (int p = 0; p < moved.Length; p++)
                {
                    for (int v = 0; v < moved[p].Length; v++)
                    {
                        Vector3 normal = normals is null ? default : normals[p][v];
                        Vector3 offset = Offset(deformer, moved[p][v], normal, false);
                        if (deformer.Mirror)
                            offset += Offset(deformer, moved[p][v], normal, true);
                        if (EditTools.IsFinite(offset))
                            moved[p][v] += offset;
                    }
                }
            }

            var targets = new MorphTarget[mesh.Primitives.Count];
            for (int p = 0; p < targets.Length; p++)
            {
                MeshPrimitive primitive = mesh.Primitives[p];
                ReadOnlySpan<JointInfluences> influences = placement.Influences(primitive);
                var deltas = new Vector3[rest[p].Length];
                // The delta is stored in the space the vertex is stored in; an unskinned primitive has one such space.
                Matrix4x4 shared = Matrix4x4.Invert(placement.World, out Matrix4x4 worldInverse)
                    ? worldInverse
                    : Matrix4x4.Identity;
                for (int v = 0; v < deltas.Length; v++)
                {
                    Vector3 delta = moved[p][v] - rest[p][v];
                    if (delta == Vector3.Zero)
                        continue;
                    Matrix4x4 toLocal = shared;
                    if (!influences.IsEmpty)
                        toLocal = Matrix4x4.Invert(placement.At(influences, v), out Matrix4x4 inverse)
                            ? inverse
                            : Matrix4x4.Identity;
                    deltas[v] = Vector3.TransformNormal(delta, toLocal);
                }

                targets[p] = new MorphTarget { PositionDeltas = deltas };
            }

            mesh = EditTools.SetTarget(meshes[meshIndex], targetName, targets);
            if (
                mesh.Primitives.Any(primitive =>
                    primitive.Normals.Length == primitive.Positions.Length && primitive.Positions.Length > 0
                )
            )
                mesh = MorphTransfer.WithNormalDeltas(mesh, meshIndex, targetName, baseNormals);
            meshes[meshIndex] = mesh;
            changed = true;
        }

        return changed ? new ModelEdit(model) { Meshes = meshes }.Build() : model;
    }

    private static Vector3 Offset(Deformer deformer, Vector3 at, Vector3 normal, bool mirrored)
    {
        Vector3 flip = mirrored ? new Vector3(-1, 1, 1) : Vector3.One;
        Vector3 center = deformer.Center * flip;
        Vector3 from = at - center;
        Vector3 reach = deformer.Reach;
        float distance =
            reach == Vector3.One || reach.X <= 0 || reach.Y <= 0 || reach.Z <= 0 ? from.Length() : (from / reach).Length();
        float weight = 1 - EditTools.SmoothStep(deformer.Radius * Math.Clamp(deformer.Core, 0, 0.99f), deformer.Radius, distance);
        if (weight <= 0)
            return default;
        switch (deformer.Kind)
        {
            case DeformerKind.Inflate:
                return normal * (deformer.Amount.X * weight);
            case DeformerKind.Move:
                return deformer.Amount * flip * weight;
            case DeformerKind.Scale:
                return from * (deformer.Amount - Vector3.One) * weight;
            case DeformerKind.Flatten:
            {
                Vector3 across = EditTools.SafeNormalize(deformer.Axis * flip, Vector3.UnitY);
                return -across * (Vector3.Dot(from, across) * Math.Clamp(deformer.Amount.X, 0, 1) * weight);
            }
            default:
                Vector3 axis = EditTools.SafeNormalize(deformer.Axis * flip, Vector3.UnitY);
                Vector3 away = from - (axis * Vector3.Dot(from, axis));
                return away * ((deformer.Amount.X - 1) * weight);
        }
    }

    /// <summary>
    /// Applies morph targets at the given weights to the base positions, normals and tangents, and removes those
    /// targets: the shape stays, the sliders go.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="weights">The weight of each target to bake, by name; a name no mesh has is ignored.</param>
    /// <returns>The baked model.</returns>
    public static Model Bake(Model model, IReadOnlyDictionary<string, float> weights)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(weights);
        foreach ((string name, float weight) in weights)
            if (!float.IsFinite(weight))
                throw new ArgumentException($"The weight of '{name}' is not finite.", nameof(weights));
        var meshes = new ModelMesh[model.Meshes.Count];
        bool changed = false;
        for (int m = 0; m < meshes.Length; m++)
        {
            ModelMesh mesh = model.Meshes[m];
            meshes[m] = mesh;
            List<string> names = EditTools.TargetNames(mesh);
            if (!names.Any(weights.ContainsKey))
                continue;
            var primitives = new MeshPrimitive[mesh.Primitives.Count];
            for (int p = 0; p < primitives.Length; p++)
                primitives[p] = BakePrimitive(mesh.Primitives[p], names, weights);
            meshes[m] = EditTools.RemoveTargets(EditTools.WithPrimitives(mesh, primitives), weights.ContainsKey);
            changed = true;
        }

        return changed ? new ModelEdit(model) { Meshes = meshes }.Build() : model;
    }

    private static MeshPrimitive BakePrimitive(
        MeshPrimitive primitive,
        List<string> names,
        IReadOnlyDictionary<string, float> weights
    )
    {
        int count = primitive.Positions.Length;
        Vector3[] positions = primitive.Positions.ToArray();
        Vector3[]? normals = null;
        Vector3[]? tangents = null;
        for (int t = 0; t < names.Count && t < primitive.Targets.Count; t++)
        {
            if (!weights.TryGetValue(names[t], out float weight) || weight == 0)
                continue;
            MorphTarget target = primitive.Targets[t];
            if (target.PositionDeltas.Length == count)
                AddScaled(positions, target.PositionDeltas.Span, weight);
            if (target.NormalDeltas.Length == count && primitive.Normals.Length == count)
                AddScaled(normals ??= primitive.Normals.ToArray(), target.NormalDeltas.Span, weight);
            if (target.TangentDeltas.Length == count && primitive.Tangents.Length == count)
                AddScaled(
                    tangents ??= [.. primitive.Tangents.ToArray().Select(tangent => tangent.AsVector3())],
                    target.TangentDeltas.Span,
                    weight
                );
        }

        var edit = new PrimitiveEdit(primitive) { Positions = positions };
        if (normals is not null)
        {
            ReadOnlySpan<Vector3> old = primitive.Normals.Span;
            for (int v = 0; v < count; v++)
                normals[v] = EditTools.SafeNormalize(normals[v], old[v]);
            edit.Normals = normals;
        }

        if (tangents is not null)
        {
            ReadOnlySpan<Vector4> old = primitive.Tangents.Span;
            var result = new Vector4[count];
            for (int v = 0; v < count; v++)
                result[v] = new Vector4(EditTools.SafeNormalize(tangents[v], old[v].AsVector3()), old[v].W);
            edit.Tangents = result;
        }

        return edit.Build();
    }

    private static void AddScaled(Vector3[] values, ReadOnlySpan<Vector3> deltas, float weight)
    {
        for (int v = 0; v < values.Length; v++)
            values[v] += deltas[v] * weight;
    }

    /// <summary>Removes the morph targets with the given names from every mesh.</summary>
    /// <param name="model">The model.</param>
    /// <param name="names">The names of the targets to remove.</param>
    /// <returns>The model without those targets; the model itself when no mesh has one.</returns>
    public static Model Remove(Model model, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(names);
        var remove = new HashSet<string>(names, StringComparer.Ordinal);
        var meshes = new ModelMesh[model.Meshes.Count];
        bool changed = false;
        for (int m = 0; m < meshes.Length; m++)
        {
            meshes[m] = EditTools.RemoveTargets(model.Meshes[m], remove.Contains);
            changed |= !ReferenceEquals(meshes[m], model.Meshes[m]);
        }

        return changed ? new ModelEdit(model) { Meshes = meshes }.Build() : model;
    }

    /// <summary>
    /// Adds a named morph target that turns <paramref name="baseModel"/> into <paramref name="shaped"/>: each vertex's
    /// delta is its position in the shaped model less its position in the base, and likewise its normal where both
    /// have normals. This is how a body sculpted elsewhere becomes a slider.
    /// </summary>
    /// <param name="baseModel">The model that gets the target.</param>
    /// <param name="shaped">The same model with other vertex positions.</param>
    /// <param name="name">The target's name; a target of that name is replaced.</param>
    /// <returns>The base model with the target on every mesh.</returns>
    /// <exception cref="ArgumentException">The models do not have the same meshes, primitives and vertex counts.</exception>
    public static Model FromDifference(Model baseModel, Model shaped, string name)
    {
        ArgumentNullException.ThrowIfNull(baseModel);
        ArgumentNullException.ThrowIfNull(shaped);
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (baseModel.Meshes.Count != shaped.Meshes.Count)
            throw new ArgumentException("The models do not have the same number of meshes.", nameof(shaped));
        var meshes = new ModelMesh[baseModel.Meshes.Count];
        for (int m = 0; m < meshes.Length; m++)
        {
            ModelMesh mesh = baseModel.Meshes[m];
            ModelMesh other = shaped.Meshes[m];
            if (mesh.Primitives.Count != other.Primitives.Count)
                throw new ArgumentException(
                    $"Mesh {m} does not have the same number of primitives in both models.",
                    nameof(shaped)
                );
            var targets = new MorphTarget[mesh.Primitives.Count];
            for (int p = 0; p < targets.Length; p++)
            {
                MeshPrimitive from = mesh.Primitives[p];
                MeshPrimitive to = other.Primitives[p];
                if (from.Positions.Length != to.Positions.Length)
                    throw new ArgumentException(
                        $"Primitive {p} of mesh {m} does not have the same number of vertices in both models.",
                        nameof(shaped)
                    );
                bool withNormals = from.Normals.Length == from.Positions.Length && to.Normals.Length == from.Positions.Length;
                targets[p] = new MorphTarget
                {
                    PositionDeltas = Difference(to.Positions.Span, from.Positions.Span),
                    NormalDeltas = withNormals ? Difference(to.Normals.Span, from.Normals.Span) : default,
                };
            }

            meshes[m] = mesh.Primitives.Count == 0 ? mesh : EditTools.SetTarget(mesh, name, targets);
        }

        return new ModelEdit(baseModel) { Meshes = meshes }.Build();
    }

    private static Vector3[] Difference(ReadOnlySpan<Vector3> to, ReadOnlySpan<Vector3> from)
    {
        var result = new Vector3[from.Length];
        for (int v = 0; v < result.Length; v++)
            result[v] = to[v] - from[v];
        return result;
    }
}
