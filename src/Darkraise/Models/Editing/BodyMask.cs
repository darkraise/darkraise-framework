using System.Numerics;

namespace Darkraise.Models.Editing;

/// <summary>How <see cref="BodyMask.HideCovered(Model, Model, BodyMaskOptions?, out int)"/> decides that a body vertex is under a part.</summary>
public sealed record BodyMaskOptions
{
    /// <summary>
    /// How far under the part's surface a vertex must be to count as covered. A larger margin keeps more skin near the
    /// part's surface, where it could show through a thin or loose part.
    /// </summary>
    public float Margin { get; init; }

    /// <summary>The farthest under the part's surface a vertex may be and still count as covered.</summary>
    public float MaxDepth { get; init; } = 0.05f;

    /// <summary>
    /// How squarely under the surface a vertex must be, 0 to 1: the cosine of the widest angle between the surface's
    /// inward normal and the line from the surface to the vertex. This is what keeps the skin that leaves a sleeve or
    /// a collar: it is near the part's rim but beside it, not under it. A vertex that fails this, as under a fold of
    /// the part, still counts as covered when the part is straight above it along the body's own normal.
    /// </summary>
    public float MinAlignment { get; init; } = 0.7f;

    /// <summary>The indices of the body's meshes to remove triangles from, or null for every drawn mesh.</summary>
    public IReadOnlyCollection<int>? OnlyMeshes { get; init; }
}

/// <summary>Hides the skin a garment covers, so that it cannot poke through.</summary>
public static class BodyMask
{
    /// <summary>
    /// Removes the triangles of <paramref name="body"/> whose three vertices all lie under the surface of
    /// <paramref name="part"/>: the closest point of the part is within <see cref="BodyMaskOptions.MaxDepth"/>, and the
    /// vertex is behind that point's triangle by at least <see cref="BodyMaskOptions.Margin"/>, squarely enough or
    /// with the part straight above it (<see cref="BodyMaskOptions.MinAlignment"/>). A triangle with any vertex
    /// outside stays. Both models must be in the same space in their rest poses, and the part's triangles must
    /// face outwards.
    /// </summary>
    /// <param name="body">The model to remove covered triangles from.</param>
    /// <param name="part">The model that covers it.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <param name="removedTriangles">The number of triangles removed.</param>
    /// <returns>The body without the covered triangles; <paramref name="body"/> itself when none is covered.</returns>
    public static Model HideCovered(Model body, Model part, BodyMaskOptions? options, out int removedTriangles)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(part);
        options ??= new BodyMaskOptions();
        if (!(options.MaxDepth >= 0))
            throw new ArgumentOutOfRangeException(nameof(options), "The depth must be zero or more.");
        if (!float.IsFinite(options.Margin))
            throw new ArgumentOutOfRangeException(nameof(options), "The margin must be finite.");
        if (!(options.MinAlignment >= 0 && options.MinAlignment <= 1))
            throw new ArgumentOutOfRangeException(nameof(options), "The alignment is from 0 to 1.");
        removedTriangles = 0;
        MeshSurfaceIndex surface = ModelGeometry.Surface(part).Index;
        if (surface.TriangleCount == 0)
            return body;

        Matrix4x4[] world = EditTools.RestWorld(body);
        ModelMesh[] meshes = [.. body.Meshes];
        var seen = new HashSet<int>();
        foreach (int node in EditTools.MeshNodes(body))
        {
            int meshIndex = body.Nodes[node].Mesh!.Value;
            // A mesh placed by several nodes is judged where the first one draws it.
            if (!seen.Add(meshIndex) || (options.OnlyMeshes is not null && !options.OnlyMeshes.Contains(meshIndex)))
                continue;
            ModelMesh mesh = body.Meshes[meshIndex];
            Placement placement = Placement.Of(body, node, world);
            MeshPrimitive[] primitives = [.. mesh.Primitives];
            int removedHere = 0;
            Vector3[][]? normals = null;
            for (int p = 0; p < primitives.Length; p++)
            {
                MeshPrimitive primitive = primitives[p];
                Vector3[] positions = placement.Positions(primitive);
                SurfaceHit?[] hits = surface.ClosestMany(positions, options.MaxDepth);
                bool[] covered = new bool[positions.Length];
                bool any = false;
                for (int v = 0; v < covered.Length; v++)
                {
                    if (hits[v] is not { } hit)
                        continue;
                    float depth = -Vector3.Dot(positions[v] - hit.Position, hit.Normal);
                    // A vertex on the surface is not under it: there is no telling which side it is on.
                    if (!(hit.Distance > 0) || !(depth > 0) || depth < options.Margin)
                        continue;
                    if (depth >= options.MinAlignment * hit.Distance)
                    {
                        covered[v] = true;
                    }
                    else
                    {
                        // Beside the closest point rather than under it: at the part's rim, where the skin shows, or
                        // under a fold, where it does not. Looking out along the skin's normal tells them apart.
                        normals ??= WorldNormals(mesh, placement);
                        Vector3 outward = normals[p][v];
                        covered[v] =
                            surface.Raycast(positions[v], outward, options.MaxDepth) is { } above
                            && Vector3.Dot(outward, above.Normal) > 0
                            && above.Distance >= options.Margin;
                    }

                    any |= covered[v];
                }

                if (!any)
                    continue;
                uint[] indices = primitive.Indices.ToArray();
                primitives[p] = EditTools.RemoveTriangles(
                    primitive,
                    triangle =>
                        covered[indices[triangle * 3]]
                        && covered[indices[(triangle * 3) + 1]]
                        && covered[indices[(triangle * 3) + 2]],
                    out int removed
                );
                removedHere += removed;
            }

            if (removedHere > 0)
            {
                meshes[meshIndex] = EditTools.WithPrimitives(mesh, primitives);
                removedTriangles += removedHere;
            }
        }

        return removedTriangles > 0 ? new ModelEdit(body) { Meshes = meshes }.Build() : body;
    }

    /// <summary>Removes the triangles of <paramref name="body"/> that lie under <paramref name="part"/>.</summary>
    /// <param name="body">The model to remove covered triangles from.</param>
    /// <param name="part">The model that covers it.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <returns>The body without the covered triangles.</returns>
    public static Model HideCovered(Model body, Model part, BodyMaskOptions? options = null) =>
        HideCovered(body, part, options, out _);

    // The mesh's smooth normals where the node draws it, one array per primitive.
    private static Vector3[][] WorldNormals(ModelMesh mesh, Placement placement)
    {
        ReadOnlyMemory<Vector3>[] positions =
        [
            .. mesh.Primitives.Select(primitive => (ReadOnlyMemory<Vector3>)placement.Positions(primitive)),
        ];
        ReadOnlyMemory<uint>[] indices = [.. mesh.Primitives.Select(primitive => primitive.Indices)];
        return EditTools.Normals(positions, indices, Topology.Build(positions, indices));
    }
}
