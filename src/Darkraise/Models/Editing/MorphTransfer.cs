using System.Numerics;

namespace Darkraise.Models.Editing;

/// <summary>How <see cref="MorphTransfer.Transfer"/> copies morph targets from one model's surface to another.</summary>
public sealed record MorphTransferOptions
{
    /// <summary>The distance from the source's surface at and beyond which a vertex is not moved at all.</summary>
    public float FalloffDistance { get; init; } = float.PositiveInfinity;

    /// <summary>
    /// The distance from the source's surface up to which a vertex moves in full; between this and
    /// <see cref="FalloffDistance"/> the movement fades smoothly. Null for half the falloff distance.
    /// </summary>
    public float? FullDistance { get; init; }

    /// <summary>True to add a target even to a mesh it does not move.</summary>
    public bool KeepEmpty { get; init; }

    /// <summary>The length below which a transferred delta counts as nothing.</summary>
    public float Epsilon { get; init; } = 1e-6f;

    /// <summary>The names of the targets to transfer, or null for all.</summary>
    public IReadOnlyCollection<string>? Only { get; init; }

    /// <summary>The indices of the target model's meshes to add targets to, or null for every drawn mesh.</summary>
    public IReadOnlyCollection<int>? OnlyMeshes { get; init; }

    /// <summary>True to give each new target normal deltas computed from the deformed mesh, where the mesh has normals.</summary>
    public bool RecomputeNormals { get; init; } = true;
}

/// <summary>Makes a model follow another model's morph targets.</summary>
public static class MorphTransfer
{
    /// <summary>
    /// For every named morph target of the meshes <paramref name="source"/> draws, adds a target of the same name to
    /// each mesh <paramref name="target"/> draws, replacing one it already has: each vertex moves as the closest point
    /// of the source's surface does, blended from that triangle's three vertices, less with distance. Both models must
    /// be in the same space in their rest poses.
    /// </summary>
    /// <param name="target">The model that should follow, such as a garment.</param>
    /// <param name="source">The model with morph targets, such as a body.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <returns>The model with the transferred targets; <paramref name="target"/> itself when there is nothing to transfer.</returns>
    public static Model Transfer(Model target, Model source, MorphTransferOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        options ??= new MorphTransferOptions();
        if (!(options.FalloffDistance > 0))
            throw new ArgumentOutOfRangeException(nameof(options), "The falloff distance must be positive.");
        if (options.FullDistance is { } given && !(given >= 0))
            throw new ArgumentOutOfRangeException(nameof(options), "The full distance must be zero or more.");
        if (!(options.Epsilon >= 0))
            throw new ArgumentOutOfRangeException(nameof(options), "The epsilon must be zero or more.");

        ModelSurface surface = ModelGeometry.Surface(source);
        var names = new List<string>();
        foreach (SurfaceSource part in surface.Sources)
        {
            ModelMesh mesh = source.Meshes[part.Mesh];
            for (int t = 0; t < mesh.TargetNames.Count && t < mesh.TargetCount; t++)
            {
                string name = mesh.TargetNames[t];
                if (!names.Contains(name) && (options.Only is null || options.Only.Contains(name)))
                    names.Add(name);
            }
        }

        if (names.Count == 0 || surface.Index.TriangleCount == 0)
            return target;

        Matrix4x4[] sourceWorld = EditTools.RestWorld(source);
        Placement[] sourcePlacement = [.. surface.Sources.Select(part => Placement.Of(source, part.Node, sourceWorld))];
        float falloff = options.FalloffDistance;
        float full = float.IsPositiveInfinity(falloff) ? falloff : MathF.Min(options.FullDistance ?? (falloff / 2), falloff);

        // Each drawn mesh once, where its first node draws it: the closest source point of every vertex.
        Matrix4x4[] targetWorld = EditTools.RestWorld(target);
        var receivers = new List<Receiver>();
        var seen = new HashSet<int>();
        foreach (int node in EditTools.MeshNodes(target))
        {
            int meshIndex = target.Nodes[node].Mesh!.Value;
            if (!seen.Add(meshIndex) || (options.OnlyMeshes is not null && !options.OnlyMeshes.Contains(meshIndex)))
                continue;
            ModelMesh mesh = target.Meshes[meshIndex];
            if (mesh.Primitives.Count == 0)
                continue;
            Placement placement = Placement.Of(target, node, targetWorld);
            var hits = new SurfaceHit?[mesh.Primitives.Count][];
            var toLocal = new Matrix4x4[mesh.Primitives.Count][];
            for (int p = 0; p < hits.Length; p++)
            {
                MeshPrimitive primitive = mesh.Primitives[p];
                hits[p] = surface.Index.ClosestMany(placement.Positions(primitive), falloff);
                ReadOnlySpan<JointInfluences> influences = placement.Influences(primitive);
                // An unskinned primitive has one matrix for all its vertices.
                toLocal[p] = new Matrix4x4[influences.IsEmpty ? 1 : primitive.Positions.Length];
                for (int v = 0; v < toLocal[p].Length; v++)
                    toLocal[p][v] = Matrix4x4.Invert(placement.At(influences, v), out Matrix4x4 inverse)
                        ? inverse
                        : Matrix4x4.Identity;
            }

            receivers.Add(new Receiver(meshIndex, hits, toLocal));
        }

        if (receivers.Count == 0)
            return target;

        ModelMesh[] meshes = [.. target.Meshes];
        var baseNormals = new Dictionary<int, (Topology Topology, Vector3[][] Normals)>();
        bool changed = false;
        foreach (string name in names)
        {
            Vector3[]?[] worldDeltas = WorldDeltas(source, surface, sourcePlacement, name);
            foreach (Receiver receiver in receivers)
            {
                ModelMesh mesh = meshes[receiver.Mesh];
                var targets = new MorphTarget[mesh.Primitives.Count];
                float largest = 0;
                for (int p = 0; p < targets.Length; p++)
                {
                    var deltas = new Vector3[mesh.Primitives[p].Positions.Length];
                    SurfaceHit?[] hits = receiver.Hits[p];
                    Matrix4x4[] toLocal = receiver.ToLocal[p];
                    for (int v = 0; v < deltas.Length; v++)
                    {
                        if (hits[v] is not { } hit || worldDeltas[hit.Primitive] is not { } from)
                            continue;
                        float factor = 1 - EditTools.SmoothStep(full, falloff, hit.Distance);
                        if (factor <= 0)
                            continue;
                        SurfaceSource part = surface.Sources[hit.Primitive];
                        ReadOnlySpan<uint> indices = source.Meshes[part.Mesh].Primitives[part.Primitive].Indices.Span;
                        Vector3 delta =
                            (from[(int)indices[hit.Triangle * 3]] * hit.Barycentric.X)
                            + (from[(int)indices[(hit.Triangle * 3) + 1]] * hit.Barycentric.Y)
                            + (from[(int)indices[(hit.Triangle * 3) + 2]] * hit.Barycentric.Z);
                        delta = Vector3.TransformNormal(delta * factor, toLocal[toLocal.Length == 1 ? 0 : v]);
                        if (!EditTools.IsFinite(delta))
                            continue;
                        deltas[v] = delta;
                        largest = MathF.Max(largest, delta.LengthSquared());
                    }

                    targets[p] = new MorphTarget { PositionDeltas = deltas };
                }

                if (!options.KeepEmpty && largest <= options.Epsilon * options.Epsilon)
                    continue;
                mesh = EditTools.SetTarget(mesh, name, targets);
                if (
                    options.RecomputeNormals
                    && mesh.Primitives.Any(p => p.Normals.Length == p.Positions.Length && p.Positions.Length > 0)
                )
                    mesh = WithNormalDeltas(mesh, receiver.Mesh, name, baseNormals);
                meshes[receiver.Mesh] = mesh;
                changed = true;
            }
        }

        return changed ? new ModelEdit(target) { Meshes = meshes }.Build() : target;
    }

    private sealed record Receiver(int Mesh, SurfaceHit?[][] Hits, Matrix4x4[][] ToLocal);

    // What the named target adds to each vertex of each source primitive, in the model's space; null for a primitive
    // whose mesh has no such target.
    private static Vector3[]?[] WorldDeltas(Model source, ModelSurface surface, Placement[] placements, string name)
    {
        var result = new Vector3[]?[surface.Sources.Count];
        for (int s = 0; s < result.Length; s++)
        {
            SurfaceSource part = surface.Sources[s];
            ModelMesh mesh = source.Meshes[part.Mesh];
            int target = mesh.TargetIndex(name);
            MeshPrimitive primitive = mesh.Primitives[part.Primitive];
            if (
                target < 0
                || target >= primitive.Targets.Count
                || primitive.Targets[target].PositionDeltas.Length != primitive.Positions.Length
            )
                continue;
            ReadOnlySpan<Vector3> deltas = primitive.Targets[target].PositionDeltas.Span;
            ReadOnlySpan<JointInfluences> influences = placements[s].Influences(primitive);
            var world = new Vector3[deltas.Length];
            for (int v = 0; v < world.Length; v++)
                world[v] = Vector3.TransformNormal(deltas[v], placements[s].At(influences, v));
            result[s] = world;
        }

        return result;
    }

    /// <summary>The mesh with the named target's normal deltas computed from the mesh deformed by the target.</summary>
    internal static ModelMesh WithNormalDeltas(
        ModelMesh mesh,
        int meshIndex,
        string name,
        Dictionary<int, (Topology Topology, Vector3[][] Normals)> baseNormals
    )
    {
        int target = EditTools.TargetNames(mesh).IndexOf(name);
        if (target < 0)
            return mesh;
        if (!baseNormals.TryGetValue(meshIndex, out (Topology Topology, Vector3[][] Normals) rest))
        {
            Topology topology = Topology.Build(mesh.Primitives);
            rest = (
                topology,
                EditTools.Normals(
                    [.. mesh.Primitives.Select(p => p.Positions)],
                    [.. mesh.Primitives.Select(p => p.Indices)],
                    topology
                )
            );
            baseNormals[meshIndex] = rest;
        }

        Vector3[][] deltas = ModelGeometry.TargetNormalDeltas(mesh, target, rest.Topology, rest.Normals);
        var primitives = new MeshPrimitive[mesh.Primitives.Count];
        for (int p = 0; p < primitives.Length; p++)
        {
            MeshPrimitive primitive = mesh.Primitives[p];
            primitives[p] = primitive;
            if (primitive.Normals.Length != primitive.Positions.Length || target >= primitive.Targets.Count)
                continue;
            MorphTarget[] targets = [.. primitive.Targets];
            targets[target] = new MorphTarget
            {
                PositionDeltas = targets[target].PositionDeltas,
                NormalDeltas = deltas[p],
                TangentDeltas = targets[target].TangentDeltas,
            };
            primitives[p] = new PrimitiveEdit(primitive) { Targets = targets }.Build();
        }

        return EditTools.WithPrimitives(mesh, primitives);
    }
}
