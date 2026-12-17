using System.Globalization;
using System.Numerics;
using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Models;
using Xunit;

namespace Darkraise.Tests.Models;

public sealed class ObjReadTargetTests
{
    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        FuzzTarget? target = FuzzTargets.Find("obj-read");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Models"], target.InstrumentPrefixes);
        Assert.Equal("obj-read.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Models/Wavefront", target.SourcePaths);
        Assert.Contains("src/Darkraise/Models/ModelBudget.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/Models/ModelFiles.cs", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/ObjReadTarget.cs", target.SourcePaths);
    }

    [Fact]
    public void The_fixture_passes()
    {
        byte[] file = File.ReadAllBytes(Path.Combine(VerificationAssets.Path("fixtures"), "wavefront", "cube.obj"));

        FuzzVerdict verdict = Evaluate(file);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    [Fact]
    public void A_refused_file_passes()
    {
        Assert.Equal(FuzzKind.Pass, Evaluate("v 0 0 0\nf 1 2 3\n"u8.ToArray()).Kind);
    }

    [Fact]
    public void The_fixture_cube_reads_with_its_library()
    {
        string path = Path.Combine(VerificationAssets.Path("fixtures"), "wavefront", "cube.obj");

        Model model = ModelReaderRegistry.CreateDefault().ReadFile(path);

        MeshPrimitive primitive = Assert.Single(Assert.Single(model.Meshes).Primitives);
        Assert.Equal("cube", model.Meshes[0].Name);
        Assert.Equal(24, primitive.Positions.Length);
        Assert.Equal(36, primitive.Indices.Length);
        Assert.Single(primitive.TexCoords);
        Assert.Equal(new Vector4(0.8f, 0.2f, 0.2f, 1), Assert.Single(model.Materials).BaseColorFactor);
        Assert.Empty(model.Report.Notes);
    }

    // The most a file can make the reader allocate within the input cap: faces whose every corner is a distinct
    // position, texture coordinate and normal triple, each a new vertex with every attribute.
    [Fact]
    public void The_peak_input_passes_within_its_heap_ceiling()
    {
        var file = new StringBuilder();
        for (int i = 0; i < 64; i++)
            file.Append(CultureInfo.InvariantCulture, $"v {i} {i} {i} 1 0 0\nvt {i} {i}\nvn 0 0 1\n");
        int corners = 0;
        var face = new StringBuilder();
        for (int p = 1; p <= 64; p++)
        {
            for (int t = 1; t <= 64; t++)
            {
                face.Clear().Append('f');
                for (int n = 1; n <= 64; n++)
                    face.Append(CultureInfo.InvariantCulture, $" {p}/{t}/{n}");
                face.Append('\n');
                if (file.Length + face.Length > ObjReadTarget.MaxFileBytes)
                    break;
                file.Append(face);
                corners += 64;
            }
        }

        FuzzVerdict verdict = Evaluate(Encoding.ASCII.GetBytes(file.ToString()));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.True(
            verdict.HeapBytes > corners * 48L,
            $"the peak input allocated only {verdict.HeapBytes} bytes for {corners} corners"
        );
    }

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(FuzzTargets.Find("obj-read")!, input, FuzzOracle.TheoryDeadline);
    }
}
