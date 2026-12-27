using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using Xunit;

namespace Darkraise.Tests.Models;

public sealed class PolygonMeshReadTargetTests
{
    private static FuzzTarget Target => FuzzTargets.Find("polygon-mesh-read")!;

    [Fact]
    public void The_target_is_registered_with_its_sources_and_dictionary()
    {
        Assert.Equal(["Darkraise.Models.Polygons", "Darkraise.Models.Fbx"], Target.InstrumentPrefixes);
        Assert.Equal("polygon-mesh-read.dict", Target.Dictionary);
        Assert.False(Target.SelfTest);
        Assert.Contains("src/Darkraise/Models/Polygons", Target.SourcePaths);
        Assert.Contains("src/Darkraise/Models/Fbx", Target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/PolygonMeshReadTarget.cs", Target.SourcePaths);
    }

    public static TheoryData<string> Seeds =>
        [
            .. Directory
                .GetFiles(VerificationAssets.Path("fuzz/polygon-mesh-read/seeds"))
                .Select(file => Path.GetFileName(file))
                .Order(StringComparer.Ordinal),
        ];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes_within_the_budgets(string name)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(Target, Seed(name), FuzzOracle.TheoryDeadline);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    // The target swallows refusals, so a seed the limits refuse would pass without reaching what it is there for.
    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_but_the_wrong_ones_goes_through_its_steps(string name)
    {
        byte[] input = Seed(name);
        Assert.True(input.Length <= PolygonMeshReadTarget.MaxFileBytes, $"{input.Length} bytes");
        Exception? error = Record.Exception(() =>
        {
            PolygonMeshFile file = PolygonMeshFile.Read(input, PolygonMeshReadTarget.Limits);
            Assert.NotEmpty(file.Steps);
            _ = file.Steps.Aggregate(file.Mesh, (mesh, step) => step.Run(mesh, PolygonMeshReadTarget.Limits));
        });

        switch (name)
        {
            case "too-much.json":
                Assert.IsType<ModelLimitExceededException>(error);
                break;
            case "misspelt.json" or "no-unicode.json":
                Assert.IsType<MalformedFileException>(error);
                break;
            default:
                Assert.Null(error);
                break;
        }
    }

    private static byte[] Seed(string name) => File.ReadAllBytes(VerificationAssets.Path($"fuzz/polygon-mesh-read/seeds/{name}"));
}
