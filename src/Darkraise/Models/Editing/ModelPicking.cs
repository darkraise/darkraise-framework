using System.Numerics;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Editing;

/// <summary>A ray in the model's space.</summary>
/// <param name="Origin">Where the ray starts.</param>
/// <param name="Direction">Where it goes, a unit vector.</param>
public readonly record struct Ray(Vector3 Origin, Vector3 Direction);

/// <summary>What a ray hit on a posed model.</summary>
/// <param name="Node">The node that places the mesh.</param>
/// <param name="Mesh">The mesh's index.</param>
/// <param name="Primitive">The primitive's index in the mesh.</param>
/// <param name="Triangle">The triangle's index in the primitive.</param>
/// <param name="Barycentric">The weights of the triangle's three vertices at the hit.</param>
/// <param name="Position">The hit, in the model's space, on the posed surface.</param>
/// <param name="Normal">The posed triangle's unit normal, by its winding.</param>
/// <param name="Distance">The distance from the ray's origin.</param>
/// <param name="TexCoord0">The first texture coordinate set at the hit, or zero when the primitive has none.</param>
/// <param name="Vertices">The triangle's three vertex indices in the primitive.</param>
public readonly record struct PickHit(
    int Node,
    int Mesh,
    int Primitive,
    int Triangle,
    Vector3 Barycentric,
    Vector3 Position,
    Vector3 Normal,
    float Distance,
    Vector2 TexCoord0,
    (uint A, uint B, uint C) Vertices
);

/// <summary>The morph target weights a model is shown with: one array per mesh, one weight per target.</summary>
public sealed class ModelMorphState
{
    private readonly float[][] _weights;

    /// <summary>Makes the state of <paramref name="model"/> with every mesh at its own rest weights.</summary>
    /// <param name="model">The model.</param>
    public ModelMorphState(Model model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _weights = new float[model.Meshes.Count][];
        for (int m = 0; m < _weights.Length; m++)
        {
            ModelMesh mesh = model.Meshes[m];
            _weights[m] = new float[mesh.TargetCount];
            for (int t = 0; t < _weights[m].Length && t < mesh.Weights.Count; t++)
                _weights[m][t] = mesh.Weights[t];
        }
    }

    /// <summary>The number of meshes.</summary>
    public int MeshCount => _weights.Length;

    /// <summary>The weights of one mesh's targets, in the mesh's target order; change them in place.</summary>
    /// <param name="mesh">The mesh's index.</param>
    public float[] this[int mesh] => _weights[mesh];

    /// <summary>Sets the weight of the target with a name on every mesh that has it.</summary>
    /// <param name="model">The model the state was made for.</param>
    /// <param name="targetName">The target's name.</param>
    /// <param name="weight">The weight.</param>
    /// <returns>The number of meshes that have the target.</returns>
    public int Set(Model model, string targetName, float weight)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(targetName);
        int found = 0;
        for (int m = 0; m < _weights.Length && m < model.Meshes.Count; m++)
        {
            int target = model.Meshes[m].TargetIndex(targetName);
            if (target >= 0 && target < _weights[m].Length)
            {
                _weights[m][target] = weight;
                found++;
            }
        }

        return found;
    }

    internal ReadOnlySpan<float> Of(int mesh) => (uint)mesh < (uint)_weights.Length ? _weights[mesh] : default;
}

/// <summary>One primitive of a posed model as a <see cref="ModelPicker"/> holds it.</summary>
/// <param name="Node">The node that places the mesh.</param>
/// <param name="Mesh">The mesh's index.</param>
/// <param name="Primitive">The primitive's index in the mesh.</param>
/// <param name="Positions">The primitive's vertices in the model's space, morphed and posed.</param>
public sealed record PosedPrimitive(int Node, int Mesh, int Primitive, ReadOnlyMemory<Vector3> Positions);

/// <summary>
/// A model morphed and posed once, ready for many picks: make one per pose and reuse it while a brush is dragged.
/// </summary>
public sealed class ModelPicker
{
    private readonly Model _model;
    private readonly MeshSurfaceIndex _index;
    private readonly PosedPrimitive[] _primitives;

    /// <summary>Morphs and poses <paramref name="model"/> and indexes its surface.</summary>
    /// <param name="model">The model.</param>
    /// <param name="world">Every node's world transform in the pose (<see cref="ModelPose.World"/>).</param>
    /// <param name="morphs">The morph weights, or null for each mesh's rest weights.</param>
    public ModelPicker(Model model, ReadOnlySpan<Matrix4x4> world, ModelMorphState? morphs = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentOutOfRangeException.ThrowIfLessThan(world.Length, model.Nodes.Count, nameof(world));
        _model = model;
        var primitives = new List<PosedPrimitive>();
        var geometry = new List<SurfaceGeometry>();
        foreach (int node in EditTools.MeshNodes(model))
        {
            int mesh = model.Nodes[node].Mesh!.Value;
            Placement placement = Placement.Of(model, node, world);
            ReadOnlySpan<float> weights = morphs is not null ? morphs.Of(mesh) : model.Meshes[mesh].Weights.ToArray();
            for (int p = 0; p < model.Meshes[mesh].Primitives.Count; p++)
            {
                MeshPrimitive primitive = model.Meshes[mesh].Primitives[p];
                Vector3[] positions = placement.Positions(primitive, weights);
                primitives.Add(new PosedPrimitive(node, mesh, p, positions));
                geometry.Add(new SurfaceGeometry(positions, primitive.Indices));
            }
        }

        _primitives = [.. primitives];
        _index = MeshSurfaceIndex.Build(geometry);
    }

    /// <summary>The posed primitives, in the order the scene draws them.</summary>
    public IReadOnlyList<PosedPrimitive> Primitives => _primitives;

    /// <summary>The index over the posed surface; a hit's primitive is a position in <see cref="Primitives"/>.</summary>
    public MeshSurfaceIndex Surface => _index;

    /// <summary>The posed vertices of one primitive of a node, or empty when the node does not draw it.</summary>
    /// <param name="node">The node.</param>
    /// <param name="primitive">The primitive's index in the node's mesh.</param>
    public ReadOnlyMemory<Vector3> Positions(int node, int primitive)
    {
        foreach (PosedPrimitive posed in _primitives)
            if (posed.Node == node && posed.Primitive == primitive)
                return posed.Positions;
        return default;
    }

    /// <summary>The first triangle a ray meets, from either side.</summary>
    /// <param name="ray">The ray.</param>
    /// <param name="maxDistance">How far along the ray to look.</param>
    /// <returns>The hit, or null.</returns>
    public PickHit? Pick(Ray ray, float maxDistance = float.PositiveInfinity)
    {
        if (_index.Raycast(ray.Origin, ray.Direction, maxDistance) is not { } hit)
            return null;
        PosedPrimitive posed = _primitives[hit.Primitive];
        MeshPrimitive primitive = _model.Meshes[posed.Mesh].Primitives[posed.Primitive];
        ReadOnlySpan<uint> indices = primitive.Indices.Span;
        uint a = indices[hit.Triangle * 3];
        uint b = indices[(hit.Triangle * 3) + 1];
        uint c = indices[(hit.Triangle * 3) + 2];
        Vector2 texCoord = default;
        if (primitive.TexCoords.Count > 0 && primitive.TexCoords[0].Length == primitive.Positions.Length)
        {
            ReadOnlySpan<Vector2> uv = primitive.TexCoords[0].Span;
            texCoord = (uv[(int)a] * hit.Barycentric.X) + (uv[(int)b] * hit.Barycentric.Y) + (uv[(int)c] * hit.Barycentric.Z);
        }

        return new PickHit(
            posed.Node,
            posed.Mesh,
            posed.Primitive,
            hit.Triangle,
            hit.Barycentric,
            hit.Position,
            hit.Normal,
            hit.Distance,
            texCoord,
            (a, b, c)
        );
    }
}

/// <summary>Finds what is under a point of the view: a triangle of the posed model, or a joint.</summary>
public static class ModelPicking
{
    /// <summary>The ray from the camera through a point of its image.</summary>
    /// <param name="camera">The camera.</param>
    /// <param name="x">The point's distance from the image's left edge.</param>
    /// <param name="y">The point's distance from the image's top edge.</param>
    /// <param name="width">The image's width, in the unit of <paramref name="x"/>.</param>
    /// <param name="height">The image's height, in the unit of <paramref name="y"/>.</param>
    /// <returns>
    /// The ray: from the camera's position, or for a parallel camera from the point beside it that this place of the image shows.
    /// </returns>
    public static Ray RayThrough(ModelCamera camera, float x, float y, float width, float height)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if (!(width > 0) || !float.IsFinite(width))
            throw new ArgumentOutOfRangeException(nameof(width), "The width must be positive.");
        if (!(height > 0) || !float.IsFinite(height))
            throw new ArgumentOutOfRangeException(nameof(height), "The height must be positive.");
        Vector3 forward = EditTools.SafeNormalize(camera.Target - camera.Position, -Vector3.UnitZ);
        Vector3 right = EditTools.SafeNormalize(Vector3.Cross(forward, camera.Up));
        if (right == default)
            right = EditTools.SafeNormalize(
                Vector3.Cross(forward, MathF.Abs(forward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX),
                Vector3.UnitX
            );
        Vector3 up = Vector3.Cross(right, forward);
        float half = camera.ParallelHeight is float shown ? shown / 2 : MathF.Tan(camera.VerticalFieldOfView / 2);
        float across = ((2 * x / width) - 1) * half * (width / height);
        float along = (1 - (2 * y / height)) * half;
        if (camera.ParallelHeight is not null)
            return new Ray(camera.Position + (right * across) + (up * along), forward);
        return new Ray(camera.Position, Vector3.Normalize(forward + (right * across) + (up * along)));
    }

    /// <summary>
    /// The first triangle of the morphed and posed model a ray meets. This poses the whole model for one pick; keep a
    /// <see cref="ModelPicker"/> for several picks in one pose.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="world">Every node's world transform in the pose.</param>
    /// <param name="ray">The ray.</param>
    /// <param name="morphs">The morph weights, or null for each mesh's rest weights.</param>
    /// <returns>The hit, or null.</returns>
    public static PickHit? Pick(Model model, ReadOnlySpan<Matrix4x4> world, Ray ray, ModelMorphState? morphs = null) =>
        new ModelPicker(model, world, morphs).Pick(ray);

    /// <summary>
    /// The joint a ray passes closest to, seen from the ray's origin: each joint is a bone from its position to each
    /// child joint's, or a point when it has no child joint.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="world">Every node's world transform in the pose.</param>
    /// <param name="ray">The ray.</param>
    /// <param name="toleranceRadians">The widest angle between the ray and a bone that still picks it.</param>
    /// <returns>The joint's node index, or -1 when no bone is within the tolerance.</returns>
    public static int PickJoint(Model model, ReadOnlySpan<Matrix4x4> world, Ray ray, float toleranceRadians)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentOutOfRangeException.ThrowIfLessThan(world.Length, model.Nodes.Count, nameof(world));
        if (!(toleranceRadians >= 0))
            throw new ArgumentOutOfRangeException(nameof(toleranceRadians), "The tolerance must be zero or more.");
        Vector3 direction = EditTools.SafeNormalize(ray.Direction);
        if (direction == default)
            return -1;
        bool[] isJoint = new bool[model.Nodes.Count];
        foreach (ModelSkin skin in model.Skins)
        foreach (int joint in skin.Joints)
            if ((uint)joint < (uint)isJoint.Length)
                isJoint[joint] = true;

        int best = -1;
        float bestAngle = toleranceRadians;
        float bestDistance = float.PositiveInfinity;
        for (int node = 0; node < isJoint.Length; node++)
        {
            if (!isJoint[node])
                continue;
            Vector3 head = world[node].Translation;
            bool any = false;
            foreach (int child in model.Nodes[node].Children)
            {
                if ((uint)child >= (uint)isJoint.Length || !isJoint[child])
                    continue;
                any = true;
                Consider(node, head, world[child].Translation);
            }

            if (!any)
                Consider(node, head, head);
        }

        return best;

        void Consider(int node, Vector3 from, Vector3 to)
        {
            (float angle, float distance) = AngleToSegment(ray.Origin, direction, from, to);
            if (angle < bestAngle || (angle <= bestAngle && distance < bestDistance))
            {
                best = node;
                bestAngle = angle;
                bestDistance = distance;
            }
        }
    }

    // The smallest angle, seen from the origin, between the ray and a point of the segment, and that point's distance.
    private static (float Angle, float Distance) AngleToSegment(Vector3 origin, Vector3 direction, Vector3 from, Vector3 to)
    {
        float bestAngle = float.PositiveInfinity;
        float bestDistance = float.PositiveInfinity;
        // The angle along a segment has one minimum: sample it, then refine around the best sample.
        float low = 0;
        float high = 1;
        for (int pass = 0; pass < 4; pass++)
        {
            const int Steps = 8;
            float bestAt = low;
            for (int i = 0; i <= Steps; i++)
            {
                float at = low + ((high - low) * i / Steps);
                Vector3 offset = Vector3.Lerp(from, to, at) - origin;
                float distance = offset.Length();
                float along = Vector3.Dot(offset, direction);
                float angle = distance > 0 ? MathF.Acos(Math.Clamp(along / distance, -1, 1)) : 0;
                if (angle < bestAngle)
                {
                    bestAngle = angle;
                    bestDistance = distance;
                    bestAt = at;
                }
            }

            float step = (high - low) / Steps;
            low = MathF.Max(0, bestAt - step);
            high = MathF.Min(1, bestAt + step);
            if (from == to)
                break;
        }

        return (bestAngle, bestDistance);
    }
}
