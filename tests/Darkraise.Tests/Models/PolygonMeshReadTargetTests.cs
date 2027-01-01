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
        // The sums and draws under named, which the parts file has too.
        Assert.Contains("src/Darkraise/Models/Building/NamedValues.cs", Target.SourcePaths);
        // Every mark goes through the one, every baked picture through the other.
        Assert.Contains("src/Darkraise/Models/Editing/ModelPicking.cs", Target.SourcePaths);
        Assert.Contains("src/Darkraise/Models/Rendering/SoftwareTexture.cs", Target.SourcePaths);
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
            var work = new PolygonWork(file.Mesh, PolygonMeshReadTarget.Limits);
            foreach (PolygonStep step in file.Steps)
                work.Do(step);
        });

        switch (name)
        {
            case "too-much.json" or "three-kept.json":
                Assert.IsType<ModelLimitExceededException>(error);
                break;
            case "misspelt.json" or "no-unicode.json" or "no-folder.json" or "bone-loop.json" or "clip-short.json":
                Assert.IsType<MalformedFileException>(error);
                break;
            default:
                Assert.Null(error);
                break;
        }
    }

    // The most bakes a file has room for, of sixteen materials that share the pictures of the bake before.
    [Fact]
    public void NineBakesOfManyMaterials_StayWithinTheBudgets()
    {
        const int Side = 4;
        string points = string.Join(
            ",",
            Enumerable
                .Range(0, Side * Side)
                .SelectMany(i => new[] { (0f, 0f), (0.9f, 0f), (0.9f, 0.9f), (0f, 0.9f) }.Select(at => (i, at)))
                .Select(p =>
                    FormattableString.Invariant($"{(p.i % Side) + p.at.Item1},{(p.i / Side) + p.at.Item2},{p.at.Item1 / 9}")
                )
        );
        string uvs = string.Join(
            ",",
            Enumerable
                .Range(0, Side * Side)
                .SelectMany(i => new[] { (0f, 0f), (0.9f, 0f), (0.9f, 0.9f), (0f, 0.9f) }.Select(at => (i, at)))
                .Select(p =>
                    FormattableString.Invariant($"{((p.i % Side) + p.at.Item1) / Side},{((p.i / Side) + p.at.Item2) / Side}")
                )
        );
        IEnumerable<string> steps = Enumerable
            .Repeat("""{"do":"bake","from":"b","size":64}""", 7)
            .Prepend("""{"do":"keep","as":"b"}""")
            .Prepend("""{"do":"bake","from":"a","size":64}""")
            .Prepend("""{"do":"keep","as":"a"}""");
        string file = $$"""
            {"version":1,"points":[{{points}}],"sizes":[{{string.Join(",", Enumerable.Repeat(4, 16))}}],
             "corners":[{{string.Join(",", Enumerable.Range(0, 64))}}],"uvs":[{"name":"m","values":[{{uvs}}]}],
             "materials":[{{string.Join(",", Enumerable.Range(0, 16).Select(i => $"{{\"name\":\"m{i}\"}}"))}}],
             "faceMaterials":[{{string.Join(",", Enumerable.Range(0, 16))}}],"steps":[{{string.Join(",", steps)}}]}
            """;
        byte[] input = System.Text.Encoding.UTF8.GetBytes(file);
        Assert.True(input.Length <= PolygonMeshReadTarget.MaxFileBytes, $"{input.Length} bytes");
        using var oracle = new FuzzOracle();

        FuzzVerdict verdict = oracle.Evaluate(Target, input, FuzzOracle.TheoryDeadline);

        Assert.True(verdict.Kind == FuzzKind.Pass && verdict.Message is null, $"{verdict.Kind}: {verdict.Message}");
        Assert.True(verdict.BufferBytes > Target.Budgets.IdentifyBudget, "it bakes");
    }

    private static byte[] Seed(string name) => File.ReadAllBytes(VerificationAssets.Path($"fuzz/polygon-mesh-read/seeds/{name}"));
}
