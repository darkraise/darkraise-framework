using System.Numerics;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Models.Rendering;

/// <summary>
/// A model flattened for the software renderer: every drawn instance of every primitive in model space, its vertices
/// in parallel arrays and its triangles in batches that share a material and a set of attributes.
/// </summary>
internal sealed class SoftwareScene : IPreparedModel
{
    private SoftwareScene(SceneBuilder builder, SceneMaterial[] materials, ModelLoadReport report)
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
        Bounds = builder.Bounds;
        Report = report;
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
        return new SoftwareScene(builder, materials, notes.Count == 0 ? ModelLoadReport.Empty : new ModelLoadReport(notes));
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

        public ModelBounds Bounds { get; private set; } = ModelBounds.Empty;

        public void AddScene()
        {
            IEnumerable<int> roots =
                model.SceneRoots.Count > 0
                    ? model.SceneRoots
                    : Enumerable.Range(0, model.Nodes.Count).Where(node => model.Nodes[node].Parent < 0);
            var visited = new bool[model.Nodes.Count];
            var pending = new Stack<(int Node, Matrix4x4 Parent)>();
            foreach (int root in roots.Reverse())
                pending.Push((root, Matrix4x4.Identity));
            while (pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                (int index, Matrix4x4 parent) = pending.Pop();
                if ((uint)index >= (uint)visited.Length || visited[index])
                    continue;
                visited[index] = true;
                ModelNode node = model.Nodes[index];
                Matrix4x4 world = node.LocalTransform * parent;
                if (node.Mesh is int mesh && (uint)mesh < (uint)model.Meshes.Count)
                    AddMesh(model.Meshes[mesh], world);
                for (int child = node.Children.Count - 1; child >= 0; child--)
                    pending.Push((node.Children[child], world));
            }
        }

        private void AddMesh(ModelMesh mesh, Matrix4x4 world)
        {
            Matrix4x4 normalTransform = Matrix4x4.Invert(world, out Matrix4x4 inverse) ? Matrix4x4.Transpose(inverse) : world;
            bool mirrored = world.GetDeterminant() < 0;
            foreach (MeshPrimitive primitive in mesh.Primitives)
            {
                int triangles = primitive.Indices.Length / 3;
                if (triangles == 0)
                    continue;
                if ((Indices.Count / 3) + (long)triangles > maxTriangles)
                    throw new ModelLimitExceededException($"The scene draws more than {maxTriangles} triangles.");
                AddPrimitive(primitive, world, normalTransform, mirrored, triangles);
            }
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
                GenerateTangents(first, positions.Length, Indices.Count - (triangles * 3), triangles, normalMap.TexCoord == 0 ? TexCoords0 : TexCoords1);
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

        private static Vector3 SafeNormalize(Vector3 value)
        {
            float length = value.Length();
            return length > 0 && float.IsFinite(length) ? value / length : default;
        }
    }
}

/// <summary>Consecutive triangles of one primitive instance.</summary>
internal readonly record struct SceneBatch(
    int FirstTriangle,
    int TriangleCount,
    int Material,
    bool HasNormals,
    bool HasTangents,
    bool HasColors,
    int TexCoordSets
);
