using System.Numerics;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Models.Rendering;

/// <summary>
/// A model flattened for the software renderer: every drawn instance of every primitive in model space, its vertices
/// in parallel arrays and its triangles in batches that share a material and a set of attributes. A model with skins or
/// clips keeps its instances' rest vertices too, so <see cref="Pose"/> can move them.
/// </summary>
internal sealed class SoftwareScene : IPreparedModel
{
    // Set when the model can be posed: the rest vertices (a skinned instance's in its bind space), the instances and
    // the skins with one joint matrix each, reused by every pose.
    private readonly Vector3[]? _restPositions;
    private readonly Vector3[]? _restNormals;
    private readonly Vector4[]? _restTangents;
    private readonly PoseInstance[] _instances = [];
    private readonly PoseSkin[] _skins = [];
    private readonly int _nodeCount;

    private SoftwareScene(Model model, SceneBuilder builder, SceneMaterial[] materials, ModelLoadReport report)
    {
        Positions = [.. builder.Positions];
        Normals = [.. builder.Normals];
        Tangents = [.. builder.Tangents];
        TexCoords0 = [.. builder.TexCoords0];
        TexCoords1 = [.. builder.TexCoords1];
        Colors = [.. builder.Colors];
        Indices = [.. builder.Indices];
        Batches = [.. builder.Batches];
        Materials = materials;
        Report = report;
        if (model.Skins.Count == 0 && model.Animations.Count == 0)
        {
            Bounds = builder.Bounds;
            return;
        }

        _restPositions = [.. Positions];
        _restNormals = [.. Normals];
        _restTangents = [.. Tangents];
        _instances = [.. builder.Instances];
        _skins = [.. model.Skins.Select(skin => new PoseSkin(skin, new Matrix4x4[skin.Joints.Count]))];
        _nodeCount = model.Nodes.Count;
        if (_instances.Any(instance => instance.Skin >= 0))
        {
            // Skinned instances were laid out in their bind space: draw them in the rest pose.
            var local = new Matrix4x4[_nodeCount];
            var world = new Matrix4x4[_nodeCount];
            ModelPose.Sample(model, null, 0, local);
            ModelPose.World(model, local, world);
            Pose(world);
        }

        ModelBounds bounds = ModelBounds.Empty;
        foreach (Vector3 position in Positions)
            bounds = bounds.Include(position);
        Bounds = bounds;
    }

    public Vector3[] Positions { get; }

    public Vector3[] Normals { get; }

    public Vector4[] Tangents { get; }

    public Vector2[] TexCoords0 { get; }

    public Vector2[] TexCoords1 { get; }

    public Vector4[] Colors { get; }

    public int[] Indices { get; }

    public SceneBatch[] Batches { get; }

    /// <summary>The model's materials, then the default material, which batches without a material use.</summary>
    public SceneMaterial[] Materials { get; }

    public ModelBounds Bounds { get; }

    public long TriangleCount => Indices.Length / 3;

    public ModelLoadReport Report { get; }

    // The buffers of the last frame drawn, which the next frame reuses.
    internal SoftwareFrame.FrameBuffers? SpareFrameBuffers;

    public void Dispose() => SpareFrameBuffers = null;

    public void Pose(ReadOnlySpan<Matrix4x4> world)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(world.Length, _nodeCount, nameof(world));
        if (_restPositions is null || _restNormals is null || _restTangents is null)
            return;
        foreach (PoseSkin skin in _skins)
            ModelPose.JointMatrices(skin.Skin, world, skin.Joints);
        foreach (PoseInstance instance in _instances)
        {
            if (instance.Skin >= 0)
                Skin(instance, _skins[instance.Skin].Joints);
            else
                Move(instance, world[instance.Node]);
        }
    }

    // A mesh instance moves by the change from its rest transform; a change that mirrors flips the tangents' sign, but
    // the triangles keep the winding they were prepared with.
    private void Move(PoseInstance instance, Matrix4x4 world)
    {
        if (!Matrix4x4.Invert(instance.RestWorld, out Matrix4x4 restInverse))
            return;
        Matrix4x4 change = restInverse * world;
        Matrix4x4 normalChange = Matrix4x4.Invert(change, out Matrix4x4 inverse) ? Matrix4x4.Transpose(inverse) : change;
        float sign = change.GetDeterminant() < 0 ? -1 : 1;
        for (int v = instance.FirstVertex; v < instance.FirstVertex + instance.VertexCount; v++)
        {
            Positions[v] = Vector3.Transform(_restPositions![v], change);
            Normals[v] = SafeNormalize(Vector3.TransformNormal(_restNormals![v], normalChange));
            Vector4 tangent = _restTangents![v];
            Tangents[v] = new Vector4(SafeNormalize(Vector3.TransformNormal(tangent.AsVector3(), change)), tangent.W * sign);
        }
    }

    private void Skin(PoseInstance instance, ReadOnlySpan<Matrix4x4> joints)
    {
        ReadOnlySpan<JointInfluences> influences = instance.Influences;
        for (int i = 0; i < instance.VertexCount; i++)
        {
            int v = instance.FirstVertex + i;
            Matrix4x4 blend = ModelPose.Blend(influences[i], joints);
            Positions[v] = Vector3.Transform(_restPositions![v], blend);
            Normals[v] = SafeNormalize(Vector3.TransformNormal(_restNormals![v], blend));
            Vector4 tangent = _restTangents![v];
            Tangents[v] = new Vector4(SafeNormalize(Vector3.TransformNormal(tangent.AsVector3(), blend)), tangent.W);
        }
    }

    private static Vector3 SafeNormalize(Vector3 value)
    {
        float length = value.Length();
        return length > 0 && float.IsFinite(length) ? value / length : default;
    }

    /// <summary>
    /// One instance of a primitive: its node, its skin or -1, its vertices in the scene, the transform it was laid out
    /// with, and a skinned instance's joint influences.
    /// </summary>
    private sealed record PoseInstance(
        int Node,
        int Skin,
        int FirstVertex,
        int VertexCount,
        Matrix4x4 RestWorld,
        JointInfluences[] Influences
    );

    private sealed record PoseSkin(ModelSkin Skin, Matrix4x4[] Joints);

    public static SoftwareScene Build(
        Model model,
        long maxTriangles,
        CodecRegistry codecs,
        DecodeLimits textureLimits,
        CancellationToken cancellationToken
    )
    {
        var builder = new SceneBuilder(model, maxTriangles, cancellationToken);
        builder.AddScene();
        var notes = new List<ModelLoadNote>();
        SceneMaterial[] materials = SceneMaterial.Build(model, codecs, textureLimits, notes, cancellationToken);
        return new SoftwareScene(
            model,
            builder,
            materials,
            notes.Count == 0 ? ModelLoadReport.Empty : new ModelLoadReport(notes)
        );
    }

    private sealed class SceneBuilder(Model model, long maxTriangles, CancellationToken cancellationToken)
    {
        public List<Vector3> Positions { get; } = [];

        public List<Vector3> Normals { get; } = [];

        public List<Vector4> Tangents { get; } = [];

        public List<Vector2> TexCoords0 { get; } = [];

        public List<Vector2> TexCoords1 { get; } = [];

        public List<Vector4> Colors { get; } = [];

        public List<int> Indices { get; } = [];

        public List<SceneBatch> Batches { get; } = [];

        public List<PoseInstance> Instances { get; } = [];

        public ModelBounds Bounds { get; private set; } = ModelBounds.Empty;

        public void AddScene()
        {
            foreach ((int node, ModelMesh mesh, Matrix4x4 world) in ModelScene.Instances(model, cancellationToken))
                AddMesh(node, mesh, world);
        }

        private void AddMesh(int node, ModelMesh mesh, Matrix4x4 world)
        {
            Matrix4x4 normalTransform = Matrix4x4.Invert(world, out Matrix4x4 inverse) ? Matrix4x4.Transpose(inverse) : world;
            bool mirrored = world.GetDeterminant() < 0;
            int skin = SkinOf(model.Nodes[node]);
            foreach (MeshPrimitive primitive in mesh.Primitives)
            {
                int triangles = primitive.Indices.Length / 3;
                if (triangles == 0)
                    continue;
                if ((Indices.Count / 3) + (long)triangles > maxTriangles)
                    throw new ModelLimitExceededException($"The scene draws more than {maxTriangles} triangles.");
                int first = Positions.Count;
                if (skin >= 0 && IsSkinned(primitive, model.Skins[skin]))
                {
                    // Skinning replaces the node's transform: lay the primitive out in its bind space.
                    AddPrimitive(primitive, Matrix4x4.Identity, Matrix4x4.Identity, false, triangles);
                    Instances.Add(
                        new PoseInstance(
                            node,
                            skin,
                            first,
                            Positions.Count - first,
                            Matrix4x4.Identity,
                            primitive.Influences.ToArray()
                        )
                    );
                }
                else
                {
                    AddPrimitive(primitive, world, normalTransform, mirrored, triangles);
                    Instances.Add(new PoseInstance(node, -1, first, Positions.Count - first, world, []));
                }
            }
        }

        // The node's skin when every joint is a node and has an inverse bind matrix, else -1.
        private int SkinOf(ModelNode node)
        {
            if (node.Skin is not int skin || (uint)skin >= (uint)model.Skins.Count)
                return -1;
            ModelSkin found = model.Skins[skin];
            return
                found.InverseBindMatrices.Count >= found.Joints.Count
                && found.Joints.All(joint => (uint)joint < (uint)model.Nodes.Count)
                ? skin
                : -1;
        }

        private static bool IsSkinned(MeshPrimitive primitive, ModelSkin skin)
        {
            ReadOnlySpan<JointInfluences> influences = primitive.Influences.Span;
            if (influences.Length != primitive.Positions.Length || influences.Length == 0)
                return false;
            int joints = skin.Joints.Count;
            foreach (JointInfluences at in influences)
                if (at.Joint0 >= joints || at.Joint1 >= joints || at.Joint2 >= joints || at.Joint3 >= joints)
                    return false;
            return true;
        }

        private void AddPrimitive(
            MeshPrimitive primitive,
            Matrix4x4 world,
            Matrix4x4 normalTransform,
            bool mirrored,
            int triangles
        )
        {
            int first = Positions.Count;
            ReadOnlySpan<Vector3> positions = primitive.Positions.Span;
            ReadOnlySpan<Vector3> normals = primitive.Normals.Span;
            ReadOnlySpan<Vector4> tangents = primitive.Tangents.Span;
            ReadOnlySpan<Vector4> colors = primitive.Colors.Span;
            ReadOnlySpan<Vector2> uv0 = primitive.TexCoords.Count > 0 ? primitive.TexCoords[0].Span : default;
            ReadOnlySpan<Vector2> uv1 = primitive.TexCoords.Count > 1 ? primitive.TexCoords[1].Span : default;
            for (int i = 0; i < positions.Length; i++)
            {
                Vector3 position = Vector3.Transform(positions[i], world);
                Positions.Add(position);
                Bounds = Bounds.Include(position);
                Normals.Add(normals.Length > i ? SafeNormalize(Vector3.TransformNormal(normals[i], normalTransform)) : default);
                Tangents.Add(
                    tangents.Length > i
                        ? new Vector4(
                            SafeNormalize(Vector3.TransformNormal(tangents[i].AsVector3(), world)),
                            mirrored ? -tangents[i].W : tangents[i].W
                        )
                        : default
                );
                TexCoords0.Add(uv0.Length > i ? uv0[i] : default);
                TexCoords1.Add(uv1.Length > i ? uv1[i] : default);
                Colors.Add(colors.Length > i ? colors[i] : Vector4.One);
            }

            ReadOnlySpan<uint> indices = primitive.Indices.Span;
            for (int t = 0; t < triangles * 3; t += 3)
            {
                Indices.Add(first + (int)indices[t]);
                Indices.Add(first + (int)indices[t + (mirrored ? 2 : 1)]);
                Indices.Add(first + (int)indices[t + (mirrored ? 1 : 2)]);
            }

            int material = primitive.Material is int m && (uint)m < (uint)model.Materials.Count ? m : model.Materials.Count;
            bool hasTangents = tangents.Length == positions.Length && positions.Length > 0;
            if (
                !hasTangents
                && material < model.Materials.Count
                && model.Materials[material].NormalTexture is { TexCoord: >= 0 and <= 1 } normalMap
                && primitive.TexCoords.Count > normalMap.TexCoord
            )
            {
                GenerateTangents(
                    first,
                    positions.Length,
                    Indices.Count - (triangles * 3),
                    triangles,
                    normalMap.TexCoord == 0 ? TexCoords0 : TexCoords1
                );
                hasTangents = true;
            }

            Batches.Add(
                new SceneBatch(
                    (Indices.Count / 3) - triangles,
                    triangles,
                    material,
                    HasNormals: normals.Length == positions.Length && positions.Length > 0,
                    HasTangents: hasTangents,
                    HasColors: colors.Length == positions.Length && positions.Length > 0,
                    TexCoordSets: primitive.TexCoords.Count
                )
            );
        }

        // Per-vertex tangents from the triangles' UV gradients: T follows growing U, and W orients N × T along the
        // image's up (shrinking V, glTF's UV origin being the top-left), as MikkTSpace tangents in glTF files do.
        private void GenerateTangents(int first, int count, int firstIndex, int triangles, List<Vector2> uvs)
        {
            var alongU = new Vector3[count];
            var alongV = new Vector3[count];
            var faceNormals = new Vector3[count];
            for (int t = 0; t < triangles; t++)
            {
                int i0 = Indices[firstIndex + (t * 3)];
                int i1 = Indices[firstIndex + (t * 3) + 1];
                int i2 = Indices[firstIndex + (t * 3) + 2];
                Vector3 e1 = Positions[i1] - Positions[i0];
                Vector3 e2 = Positions[i2] - Positions[i0];
                Vector2 d1 = uvs[i1] - uvs[i0];
                Vector2 d2 = uvs[i2] - uvs[i0];
                float r = (d1.X * d2.Y) - (d2.X * d1.Y);
                if (!(MathF.Abs(r) > 1e-20f))
                    continue;
                Vector3 u = ((e1 * d2.Y) - (e2 * d1.Y)) / r;
                Vector3 v = ((e2 * d1.X) - (e1 * d2.X)) / r;
                Vector3 face = Vector3.Cross(e1, e2);
                foreach (int i in (ReadOnlySpan<int>)[i0, i1, i2])
                {
                    alongU[i - first] += u;
                    alongV[i - first] += v;
                    faceNormals[i - first] += face;
                }
            }

            for (int i = 0; i < count; i++)
            {
                Vector3 tangent = SafeNormalize(alongU[i]);
                if (tangent == default)
                    continue;
                Vector3 normal = Normals[first + i] != default ? Normals[first + i] : SafeNormalize(faceNormals[i]);
                float handedness = Vector3.Dot(Vector3.Cross(normal, tangent), alongV[i]) > 0 ? -1 : 1;
                Tangents[first + i] = new Vector4(tangent, handedness);
            }
        }
    }
}

/// <summary>Consecutive triangles of one primitive instance.</summary>
/// <param name="FirstTriangle">The batch's first triangle in <see cref="RenderScene.Indices"/>, counted in triangles.</param>
/// <param name="TriangleCount">The number of triangles.</param>
/// <param name="Material">The index into <see cref="RenderScene.Materials"/>.</param>
/// <param name="HasNormals">Whether the vertices carry normals; without them a face's normal is turned to the eye.</param>
/// <param name="HasTangents">Whether the vertices carry tangents, read or generated for the normal map.</param>
/// <param name="HasColors">Whether the vertices carry colours; without them the colour is white.</param>
/// <param name="TexCoordSets">The number of texture coordinate sets the primitive had; missing sets read (0, 0).</param>
public readonly record struct SceneBatch(
    int FirstTriangle,
    int TriangleCount,
    int Material,
    bool HasNormals,
    bool HasTangents,
    bool HasColors,
    int TexCoordSets
);
