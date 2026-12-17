using System.Numerics;
using System.Text.Json;
using Darkraise.Imaging.Testing;
using Darkraise.Models;
using Xunit;

namespace Darkraise.Tests.Models;

/// <summary>
/// The Khronos sample models of <c>conformance/gltf</c> against the counts <c>tools/assets/gltf_conformance.py</c>
/// computes from their JSON (<c>expected.json</c>).
/// </summary>
public sealed class GltfConformanceTests
{
    private static readonly Lazy<Dictionary<string, JsonElement>> Cases = new(LoadCases);

    private static readonly Lazy<float> PoseTolerance = new(LoadPoseTolerance);

    public static TheoryData<string> CaseIds => [.. Cases.Value.Keys.Order(StringComparer.Ordinal)];

    public static TheoryData<string> PosedCaseIds =>
        [.. Cases.Value.Where(c => Has(c.Value, "poses")).Select(c => c.Key).Order(StringComparer.Ordinal)];

    [Fact]
    public void The_set_is_registered_and_covers_the_required_behaviours()
    {
        var register = AssetRegister.Load(VerificationAssets.Path("register.json"));
        Assert.Contains(register.Assets, asset => asset.Id == "conformance.gltf" && asset.PathGlob == "conformance/gltf/**");

        var cases = Cases.Value.Values.ToList();
        Assert.True(cases.Count >= 15, $"{cases.Count} cases");
        Assert.Contains(cases, c => c.GetProperty("outcome").GetString() == "refuse");
        Assert.Contains(cases, c => c.GetProperty("file").GetString()!.EndsWith(".glb", StringComparison.Ordinal));
        Assert.Contains(cases, c => Has(c, "texCoordSets") && c.GetProperty("texCoordSets").GetInt32() > 1);
        Assert.Contains(cases, c => Has(c, "colouredPrimitives") && c.GetProperty("colouredPrimitives").GetInt32() > 0);
        Assert.Contains(cases, c => Has(c, "images") && c.GetProperty("images").GetInt32() > 0);
        Assert.Contains(cases, c => Has(c, "poses") && c.GetProperty("poses")[0].TryGetProperty("skinnedBounds", out _));
    }

    [Theory]
    [MemberData(nameof(PosedCaseIds))]
    public void A_case_poses_as_its_reference_poses(string id)
    {
        JsonElement expected = Cases.Value[id];
        string path = VerificationAssets.Path(Path.Combine("conformance", "gltf", expected.GetProperty("file").GetString()!));
        Model model = ModelReaderRegistry.CreateDefault().ReadFile(path);
        var local = new Matrix4x4[model.Nodes.Count];
        var world = new Matrix4x4[model.Nodes.Count];

        foreach (JsonElement pose in expected.GetProperty("poses").EnumerateArray())
        {
            int clip = pose.GetProperty("clip").GetInt32();
            float time = pose.GetProperty("time").GetSingle();
            ModelPose.Sample(model, model.Animations[clip], time, local);
            ModelPose.World(model, local, world);
            string at = $"clip {clip} at {time}s";

            int node = 0;
            foreach (JsonElement want in pose.GetProperty("worlds").EnumerateArray())
            {
                Matrix4x4 got = world[node];
                float[] values =
                [
                    got.M11,
                    got.M12,
                    got.M13,
                    got.M14,
                    got.M21,
                    got.M22,
                    got.M23,
                    got.M24,
                    got.M31,
                    got.M32,
                    got.M33,
                    got.M34,
                    got.M41,
                    got.M42,
                    got.M43,
                    got.M44,
                ];
                AssertClose(want, values, $"{at}, node {node}");
                node++;
            }

            if (pose.TryGetProperty("skinnedBounds", out JsonElement bounds))
                AssertClose(bounds, SkinnedBounds(model, world), $"{at}, skinned bounds");
        }
    }

    private static float[] SkinnedBounds(Model model, Matrix4x4[] world)
    {
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        foreach (ModelNode node in model.Nodes)
        {
            if (node is not { Skin: int skinIndex, Mesh: int mesh })
                continue;
            ModelSkin skin = model.Skins[skinIndex];
            var joints = new Matrix4x4[skin.Joints.Count];
            ModelPose.JointMatrices(skin, world, joints);
            foreach (MeshPrimitive primitive in model.Meshes[mesh].Primitives)
            {
                if (primitive.Influences.IsEmpty)
                    continue;
                var positions = new Vector3[primitive.Positions.Length];
                ModelPose.Deform(primitive, joints, positions, new Vector3[primitive.Normals.Length]);
                foreach (Vector3 position in positions)
                {
                    low = Vector3.Min(low, position);
                    high = Vector3.Max(high, position);
                }
            }
        }

        return [low.X, low.Y, low.Z, high.X, high.Y, high.Z];
    }

    private static void AssertClose(JsonElement want, float[] got, string what)
    {
        float[] expected = [.. want.EnumerateArray().Select(value => value.GetSingle())];
        Assert.Equal(expected.Length, got.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.True(
                MathF.Abs(expected[i] - got[i]) <= PoseTolerance.Value * MathF.Max(1, MathF.Abs(expected[i])),
                $"{what}, value {i}: {got[i]}, expected {expected[i]}"
            );
    }

    [Theory]
    [MemberData(nameof(CaseIds))]
    public void A_case_reads_as_expected(string id)
    {
        JsonElement expected = Cases.Value[id];
        string path = VerificationAssets.Path(Path.Combine("conformance", "gltf", expected.GetProperty("file").GetString()!));
        var registry = ModelReaderRegistry.CreateDefault();

        if (expected.GetProperty("outcome").GetString() == "refuse")
        {
            var refused = Assert.Throws<UnsupportedModelExtensionException>(() => registry.ReadFile(path));
            Assert.Equal(expected.GetProperty("extension").GetString(), refused.Extension);
            return;
        }

        Model model = registry.ReadFile(path);
        MeshPrimitive[] primitives = [.. model.Meshes.SelectMany(mesh => mesh.Primitives)];

        Assert.Equal(expected.GetProperty("nodes").GetInt32(), model.Nodes.Count);
        Assert.Equal(expected.GetProperty("meshes").GetInt32(), model.Meshes.Count);
        Assert.Equal(expected.GetProperty("primitives").GetInt32(), primitives.Length);
        Assert.Equal(expected.GetProperty("vertices").GetInt32(), primitives.Sum(p => p.Positions.Length));
        Assert.Equal(expected.GetProperty("triangles").GetInt32(), primitives.Sum(p => p.Indices.Length / 3));
        Assert.Equal(expected.GetProperty("materials").GetInt32(), model.Materials.Count);
        Assert.Equal(expected.GetProperty("textures").GetInt32(), model.Textures.Count);
        Assert.Equal(expected.GetProperty("images").GetInt32(), model.Images.Count);
        Assert.All(model.Images, image => Assert.False(image.Data.IsEmpty, $"image {image.Name ?? image.Uri} has no data"));
        Assert.Equal(
            expected.GetProperty("texCoordSets").GetInt32(),
            primitives.Select(p => p.TexCoords.Count).DefaultIfEmpty().Max()
        );
        Assert.Equal(expected.GetProperty("colouredPrimitives").GetInt32(), primitives.Count(p => !p.Colors.IsEmpty));
        Assert.All(primitives, p => Assert.All(p.TexCoords, set => Assert.Equal(p.Positions.Length, set.Length)));
        Assert.Equal(
            [.. expected.GetProperty("notes").EnumerateArray().Select(note => note.GetString()!)],
            model.Report.Notes.Select(note => note.Kind.ToString()).Distinct().Order(StringComparer.Ordinal).ToArray()
        );
        AssertBounds(expected.GetProperty("bounds"), primitives);
    }

    private static void AssertBounds(JsonElement bounds, MeshPrimitive[] primitives)
    {
        float[] want = [.. bounds.EnumerateArray().Select(value => value.GetSingle())];
        if (want.Length == 0)
            return;
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        foreach (var primitive in primitives)
        {
            foreach (var position in primitive.Positions.Span)
            {
                low = Vector3.Min(low, position);
                high = Vector3.Max(high, position);
            }
        }

        float[] got = [low.X, low.Y, low.Z, high.X, high.Y, high.Z];
        for (int i = 0; i < 6; i++)
            Assert.True(
                MathF.Abs(want[i] - got[i]) <= 1e-4f * MathF.Max(1, MathF.Abs(want[i])),
                $"bound {i}: {got[i]}, expected {want[i]}"
            );
    }

    private static bool Has(JsonElement element, string name) => element.TryGetProperty(name, out _);

    private static float LoadPoseTolerance()
    {
        using var document = JsonDocument.Parse(
            File.ReadAllBytes(VerificationAssets.Path(Path.Combine("conformance", "gltf", "expected.json")))
        );
        return document.RootElement.GetProperty("poseTolerance").GetSingle();
    }

    private static Dictionary<string, JsonElement> LoadCases()
    {
        using var document = JsonDocument.Parse(
            File.ReadAllBytes(VerificationAssets.Path(Path.Combine("conformance", "gltf", "expected.json")))
        );
        return document
            .RootElement.GetProperty("cases")
            .EnumerateArray()
            .ToDictionary(c => c.GetProperty("id").GetString()!, c => c.Clone(), StringComparer.Ordinal);
    }
}
