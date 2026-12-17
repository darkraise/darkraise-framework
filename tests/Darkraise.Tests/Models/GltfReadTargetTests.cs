using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Models;

public sealed class GltfReadTargetTests
{
    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("gltf-read");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Models"], target.InstrumentPrefixes);
        Assert.Equal("gltf-read.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Models/Gltf", target.SourcePaths);
        Assert.Contains("src/Darkraise/Models/ModelLimits.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/Models/ModelBudget.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/Models/ModelFiles.cs", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/GltfReadTarget.cs", target.SourcePaths);
    }

    [Theory]
    [InlineData("glb/quad.glb")]
    [InlineData("gltf/triangle.gltf")]
    public void A_fixture_passes(string fixture)
    {
        byte[] file = File.ReadAllBytes(Path.Combine(VerificationAssets.Path("fixtures"), fixture));

        FuzzVerdict verdict = Evaluate(file);

        Assert.Equal(FuzzKind.Pass, verdict.Kind);
    }

    [Fact]
    public void A_refused_file_passes()
    {
        Assert.Equal(FuzzKind.Pass, Evaluate("{ \"asset\": 7 }"u8.ToArray()).Kind);
    }

    // The most a file can make the reader allocate under the target's limits: every attribute of the most vertices
    // and the most indices, all from accessors without views, so a few hundred bytes of JSON ask for it all.
    [Fact]
    public void The_peak_input_passes_within_its_heap_ceiling()
    {
        string sets = string.Join(", ", Enumerable.Range(0, 8).Select(set => $"\"TEXCOORD_{set}\": 3"));
        byte[] file = Encoding.UTF8.GetBytes(
            $$"""
            {
              "asset": { "version": "2.0" },
              "meshes": [ { "primitives": [ {
                "attributes": { "POSITION": 0, "NORMAL": 0, "TANGENT": 1, "COLOR_0": 1, {{sets}} },
                "indices": 2, "mode": 6
              } ] } ],
              "accessors": [
                { "componentType": 5126, "count": {{GltfReadTarget.Limits.MaxVertices}}, "type": "VEC3" },
                { "componentType": 5126, "count": {{GltfReadTarget.Limits.MaxVertices}}, "type": "VEC4" },
                { "componentType": 5125, "count": {{GltfReadTarget.Limits.MaxIndices / 4}}, "type": "SCALAR" },
                { "componentType": 5126, "count": {{GltfReadTarget.Limits.MaxVertices}}, "type": "VEC2" }
              ]
            }
            """
        );

        FuzzVerdict verdict = Evaluate(file);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.True(
            verdict.HeapBytes > GltfReadTarget.Limits.MaxVertices * 64L,
            $"the peak input allocated only {verdict.HeapBytes} bytes"
        );
    }

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(FuzzTargets.Find("gltf-read")!, input, FuzzOracle.TheoryDeadline);
    }
}
