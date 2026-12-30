using System.Numerics;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Models;
using Xunit;

namespace Darkraise.Tests.Models;

/// <summary>
/// The FBX set of <c>conformance/fbx</c>: each Blender scene's FBX read as the glTF reader reads the same scene's GLB
/// (world-space vertices with their attributes, surface area per material, materials and their images), and each
/// generated file's node worlds and mesh positions as <c>tools/assets/fbx_conformance.py</c> computes them from the
/// FBX SDK's formula.
/// </summary>
public sealed class FbxConformanceTests
{
    private const float Tolerance = 1e-4f;
    private const float ColourTolerance = 2e-3f;

    private static readonly string Set = VerificationAssets.Path(Path.Combine("conformance", "fbx"));

    private static readonly Lazy<Dictionary<string, JsonElement>> Generated = new(LoadGenerated);

    public static TheoryData<string> BlenderCases =>
        [
            .. Directory
                .GetDirectories(Path.Combine(Set, "blender"))
                .Select(folder => Path.GetFileName(folder)!)
                .Order(StringComparer.Ordinal),
        ];

    public static TheoryData<string> GeneratedCases => [.. Generated.Value.Keys.Order(StringComparer.Ordinal)];

    [Fact]
    public void The_set_is_registered_and_covers_the_required_behaviours()
    {
        var register = AssetRegister.Load(VerificationAssets.Path("register.json"));
        Assert.Contains(register.Assets, asset => asset.Id == "conformance.fbx" && asset.PathGlob == "conformance/fbx/**");
        Assert.True(BlenderCases.Count >= 10, $"{BlenderCases.Count} Blender cases");
        Assert.Contains("pivots", Generated.Value.Keys);
        Assert.Contains("wide-compressed", Generated.Value.Keys);
    }

    [Theory]
    [MemberData(nameof(BlenderCases))]
    public void A_Blender_scene_reads_as_its_glTF_export(string name)
    {
        string folder = Path.Combine(Set, "blender", name);
        Model fbx = ModelReaderRegistry.CreateDefault().ReadFile(Path.Combine(folder, name + ".fbx"));
        Model glb = ModelReaderRegistry.CreateDefault().ReadFile(Path.Combine(folder, name + ".glb"));

        Assert.DoesNotContain(fbx.Report.Notes, note => note.Kind == ModelLoadNoteKind.MissingFile);
        Dictionary<string, int> fbxNodes = Named(fbx);
        Dictionary<string, int> glbNodes = Named(glb);
        Assert.Equal(glbNodes.Keys.Order(StringComparer.Ordinal), fbxNodes.Keys.Order(StringComparer.Ordinal));

        foreach ((string node, int index) in glbNodes)
        {
            // Blender writes a node's frame in its own axes to FBX and in glTF's to GLB: the origins agree, and the vertices
            // agree in world space.
            Vector3 origin = glb.WorldTransform(index).Translation;
            Vector3 fbxOrigin = fbx.WorldTransform(fbxNodes[node]).Translation;
            Assert.True(
                Vector3.Distance(origin, fbxOrigin) < Tolerance * MathF.Max(1, origin.Length()),
                $"{name}: '{node}' is at {fbxOrigin}, not {origin}"
            );
            List<Vertex> expected = Vertices(glb, index);
            List<Vertex> actual = Vertices(fbx, fbxNodes[node]);
            Assert.Equal(expected.Count > 0, actual.Count > 0);
            foreach (Vertex vertex in actual)
                Assert.True(
                    expected.Any(other => vertex.Matches(other)),
                    $"{name}: '{node}' has {vertex}, which the GLB has not"
                );
            foreach (Vertex vertex in expected)
                Assert.True(actual.Any(other => vertex.Matches(other)), $"{name}: '{node}' lacks {vertex}");
            AssertAreas(Areas(glb, index), Areas(fbx, fbxNodes[node]), $"{name}: '{node}'");
        }

        foreach (ModelMaterial want in glb.Materials)
        {
            ModelMaterial got = Assert.Single(fbx.Materials, material => material.Name == want.Name);
            string at = $"{name}: material '{want.Name}'";
            Assert.True(
                Vector4.Distance(want.BaseColorFactor, got.BaseColorFactor) < ColourTolerance,
                $"{at}: base {got.BaseColorFactor}, not {want.BaseColorFactor}"
            );
            Assert.True(
                MathF.Abs(want.MetallicFactor - got.MetallicFactor) < ColourTolerance,
                $"{at}: metallic {got.MetallicFactor}"
            );
            Assert.True(
                MathF.Abs(want.RoughnessFactor - got.RoughnessFactor) < ColourTolerance,
                $"{at}: roughness {got.RoughnessFactor}"
            );
            Assert.True(
                Vector3.Distance(want.EmissiveFactor, got.EmissiveFactor) < ColourTolerance,
                $"{at}: emissive {got.EmissiveFactor}"
            );
            Assert.Equal(want.AlphaMode, got.AlphaMode);
            Assert.Equal(want.NormalTexture is null, got.NormalTexture is null);
            Assert.Equal(want.BaseColorTexture is null, got.BaseColorTexture is null);
            if (want.BaseColorTexture is { } slot)
                AssertSameImage(Image(glb, slot), Image(fbx, got.BaseColorTexture!.Value), at);
        }
    }

    [Theory]
    [InlineData("Bend")]
    [InlineData("Twist")]
    public void The_skinned_Blender_scene_deforms_as_its_glTF_export(string action)
    {
        string folder = Path.Combine(Set, "blender", "skinned");
        Model fbx = ModelReaderRegistry.CreateDefault().ReadFile(Path.Combine(folder, "skinned.fbx"));
        Model glb = ModelReaderRegistry.CreateDefault().ReadFile(Path.Combine(folder, "skinned.glb"));
        ModelAnimation fbxClip = Assert.Single(
            fbx.Animations,
            clip => clip.Name?.EndsWith(action, StringComparison.Ordinal) == true
        );
        ModelAnimation glbClip = Assert.Single(glb.Animations, clip => clip.Name == action);
        // Blender's glTF clip keeps the scene's first frame as its first key time; the FBX clip starts at 0.
        float glbStart = glbClip.Channels.Min(channel => channel.Times.Span[0]);
        Assert.Equal(glbClip.Duration - glbStart, fbxClip.Duration, 3);
        Assert.Single(fbx.Skins);
        int fbxColumn = Named(fbx)["Column"];
        int glbColumn = Named(glb)["Column"];

        foreach (float time in new[] { 0f, 5 / 24f, 10 / 24f, 15 / 24f, 20 / 24f })
        {
            List<Vertex> expected = Vertices(glb, glbColumn, glbClip, glbStart + time);
            List<Vertex> actual = Vertices(fbx, fbxColumn, fbxClip, time);
            foreach (Vertex vertex in actual)
                Assert.True(
                    expected.Any(other => vertex.Near(other)),
                    $"{action} at {time}s: the FBX has {vertex}, which the GLB has not"
                );
            foreach (Vertex vertex in expected)
                Assert.True(actual.Any(other => vertex.Near(other)), $"{action} at {time}s: the FBX lacks {vertex}");
        }
    }

    [Theory]
    [MemberData(nameof(GeneratedCases))]
    public void A_generated_file_has_the_worlds_and_positions_of_the_SDK_formula(string id)
    {
        JsonElement expected = Generated.Value[id];
        Model model = ModelReaderRegistry.CreateDefault().ReadFile(Path.Combine(Set, expected.GetProperty("file").GetString()!));
        Dictionary<string, int> nodes = Named(model);

        foreach (JsonProperty world in expected.GetProperty("worlds").EnumerateObject())
            AssertMatrix(Matrix(world.Value), model.WorldTransform(nodes[world.Name]), $"{id}: the world of '{world.Name}'");

        if (expected.TryGetProperty("poses", out JsonElement poses))
        {
            foreach (JsonElement pose in poses.EnumerateArray())
            {
                ModelAnimation clip = Assert.Single(model.Animations, c => c.Name == pose.GetProperty("clip").GetString());
                float time = pose.GetProperty("time").GetSingle();
                Matrix4x4[] worlds = Worlds(model, clip, time);
                foreach (JsonProperty world in pose.GetProperty("worlds").EnumerateObject())
                    AssertMatrix(Matrix(world.Value), worlds[nodes[world.Name]], $"{id}: '{world.Name}' at {time}s");
            }
        }

        foreach (JsonProperty mesh in expected.GetProperty("positions").EnumerateObject())
        {
            int node = MeshNode(model, nodes[mesh.Name]);
            Matrix4x4 world = model.WorldTransform(node);
            Vector3[] positions = model.Meshes[model.Nodes[node].Mesh!.Value].Primitives[0].Positions.ToArray();
            Vector3[] want =
            [
                .. mesh.Value.EnumerateArray().Select(p => new Vector3(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle())),
            ];
            Assert.Equal(want.Length, positions.Length);
            for (int i = 0; i < want.Length; i++)
            {
                Vector3 got = Vector3.Transform(positions[i], world);
                Assert.True(
                    Vector3.Distance(want[i], got) < Tolerance * MathF.Max(1, want[i].Length()),
                    $"{id}: '{mesh.Name}' vertex {i} is {got}, not {want[i]}"
                );
            }
        }
    }

    private static Dictionary<string, int> Named(Model model) =>
        model
            .Nodes.Select((node, index) => (node.Name, index))
            .Where(pair => pair.Name is not null)
            .ToDictionary(pair => pair.Name!, pair => pair.index, StringComparer.Ordinal);

    // The node that places the mesh: the node itself, or the unnamed child a geometric transform made.
    private static int MeshNode(Model model, int node) =>
        model.Nodes[node].Mesh is not null
            ? node
            : model.Nodes[node].Children.Single(child => model.Nodes[child].Mesh is not null && model.Nodes[child].Name is null);

    private static List<Vertex> Vertices(Model model, int node, ModelAnimation? clip = null, float time = 0)
    {
        var vertices = new List<Vertex>();
        foreach ((MeshPrimitive primitive, Vector3[] positions, Vector3[] normals) in Placed(model, node, clip, time))
        {
            Vector4[] colours = primitive.Colors.ToArray();
            Vector2[][] uvs = [.. primitive.TexCoords.Select(set => set.ToArray())];
            for (int i = 0; i < positions.Length; i++)
                vertices.Add(
                    new Vertex(
                        positions[i],
                        normals.Length > 0 ? normals[i] : null,
                        colours.Length > 0 ? colours[i] : null,
                        [.. uvs.Select(set => set[i])]
                    )
                );
        }

        return vertices;
    }

    // Each primitive the node places, with its positions and normals in the model's space: skinned primitives deformed
    // by their joints (their node's transform does not apply), others moved by their node's world transform.
    private static IEnumerable<(MeshPrimitive Primitive, Vector3[] Positions, Vector3[] Normals)> Placed(
        Model model,
        int node,
        ModelAnimation? clip,
        float time
    )
    {
        Matrix4x4[] worlds = Worlds(model, clip, time);
        foreach (int placed in Placing(model, node))
        {
            if (model.Nodes[placed].Mesh is not int mesh)
                continue;
            Matrix4x4 world = worlds[placed];
            Matrix4x4[]? joints = null;
            if (model.Nodes[placed].Skin is int skin)
            {
                joints = new Matrix4x4[model.Skins[skin].Joints.Count];
                ModelPose.JointMatrices(model.Skins[skin], worlds, joints);
            }

            Matrix4x4.Invert(world, out Matrix4x4 inverse);
            Matrix4x4 normalMatrix = Matrix4x4.Transpose(inverse);
            foreach (MeshPrimitive primitive in model.Meshes[mesh].Primitives)
            {
                Vector3[] positions = primitive.Positions.ToArray();
                Vector3[] normals = primitive.Normals.ToArray();
                if (joints is not null && primitive.Influences.Length > 0)
                {
                    ModelPose.Deform(primitive, joints, positions, normals);
                }
                else
                {
                    for (int i = 0; i < positions.Length; i++)
                    {
                        positions[i] = Vector3.Transform(positions[i], world);
                        if (normals.Length > 0)
                            normals[i] = Vector3.Normalize(Vector3.TransformNormal(normals[i], normalMatrix));
                    }
                }

                yield return (primitive, positions, normals);
            }
        }
    }

    private static IEnumerable<int> Placing(Model model, int node) =>
        new[] { node }.Concat(model.Nodes[node].Children.Where(child => model.Nodes[child].Name is null));

    private static Matrix4x4[] Worlds(Model model, ModelAnimation? clip, float time)
    {
        var local = new Matrix4x4[model.Nodes.Count];
        var world = new Matrix4x4[model.Nodes.Count];
        ModelPose.Sample(model, clip, time, local);
        ModelPose.World(model, local, world);
        return world;
    }

    private static Dictionary<string, float> Areas(Model model, int node)
    {
        var areas = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach ((MeshPrimitive primitive, Vector3[] positions, Vector3[] _) in Placed(model, node, null, 0))
        {
            string material = primitive.Material is int index ? model.Materials[index].Name ?? "" : "";
            uint[] indices = primitive.Indices.ToArray();
            float area = 0;
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                Vector3 a = positions[indices[i]];
                area += Vector3.Cross(positions[indices[i + 1]] - a, positions[indices[i + 2]] - a).Length() / 2;
            }

            areas[material] = areas.GetValueOrDefault(material) + area;
        }

        return areas;
    }

    private static void AssertAreas(Dictionary<string, float> expected, Dictionary<string, float> actual, string at)
    {
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), actual.Keys.Order(StringComparer.Ordinal));
        foreach ((string material, float area) in expected)
            Assert.True(
                MathF.Abs(area - actual[material]) < Tolerance * MathF.Max(1, area),
                $"{at}: material '{material}' covers {actual[material]}, not {area}"
            );
    }

    private static void AssertMatrix(Matrix4x4 expected, Matrix4x4 actual, string at)
    {
        for (int row = 0; row < 4; row++)
        {
            for (int column = 0; column < 4; column++)
            {
                float want = expected[row, column];
                Assert.True(
                    MathF.Abs(want - actual[row, column]) < Tolerance * MathF.Max(1, MathF.Abs(want)),
                    $"{at}: [{row},{column}] is {actual[row, column]}, not {want}\n{actual}\n{expected}"
                );
            }
        }
    }

    private static ReadOnlyMemory<byte> Image(Model model, TextureSlot slot) =>
        model.Images[model.Textures[slot.Texture].Image!.Value].Data;

    private static void AssertSameImage(ReadOnlyMemory<byte> expected, ReadOnlyMemory<byte> actual, string at)
    {
        CodecRegistry codecs = CodecRegistry.CreateDefault();
        using IByteSource wantSource = ByteSource.FromMemory(expected.ToArray());
        using IByteSource gotSource = ByteSource.FromMemory(actual.ToArray());
        using Darkraise.Imaging.Pixels.PixelBuffer want = codecs.DecodeToBuffer(wantSource);
        using Darkraise.Imaging.Pixels.PixelBuffer got = codecs.DecodeToBuffer(gotSource);
        Assert.Equal((want.Width, want.Height), (got.Width, got.Height));
        for (int y = 0; y < want.Height; y++)
        {
            ReadOnlySpan<byte> a = want.GetRow(0, y);
            ReadOnlySpan<byte> b = got.GetRow(0, y);
            for (int x = 0; x < Math.Min(a.Length, b.Length); x++)
                Assert.True(Math.Abs(a[x] - b[x]) <= 1, $"{at}: the image differs at byte {x} of row {y}");
        }
    }

    private static Matrix4x4 Matrix(JsonElement values)
    {
        float[] v = [.. values.EnumerateArray().Select(value => value.GetSingle())];
        return new Matrix4x4(
            v[0],
            v[1],
            v[2],
            v[3],
            v[4],
            v[5],
            v[6],
            v[7],
            v[8],
            v[9],
            v[10],
            v[11],
            v[12],
            v[13],
            v[14],
            v[15]
        );
    }

    private static Dictionary<string, JsonElement> LoadGenerated()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Set, "expected.json")));
        return document
            .RootElement.GetProperty("cases")
            .EnumerateArray()
            .ToDictionary(c => c.GetProperty("id").GetString()!, c => c.Clone());
    }

    private sealed record Vertex(Vector3 Position, Vector3? Normal, Vector4? Colour, Vector2[] TexCoords)
    {
        public bool Matches(Vertex other) =>
            Vector3.Distance(Position, other.Position) < Tolerance * MathF.Max(1, Position.Length())
            && (Normal is null || other.Normal is null || Vector3.Distance(Normal.Value, other.Normal.Value) < 1e-3f)
            && (Colour is null) == (other.Colour is null)
            && (Colour is null || Vector4.Distance(Colour.Value, other.Colour!.Value) < ColourTolerance)
            && TexCoords.Length == other.TexCoords.Length
            && TexCoords.Zip(other.TexCoords).All(pair => Vector2.Distance(pair.First, pair.Second) < Tolerance);

        /// <summary>The same place within a skinned mesh's tolerance: Blender samples both exports per frame.</summary>
        public bool Near(Vertex other) => Vector3.Distance(Position, other.Position) < 1e-3f * MathF.Max(1, Position.Length());

        public override string ToString() =>
            $"position {Position}, normal {Normal}, colour {Colour}, uv [{string.Join(", ", TexCoords)}]";
    }
}
