using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Graphics;

public sealed class CanvasTargetTests
{
    public static TheoryData<string> Seeds =>
        [
            .. Directory
                .GetFiles(VerificationAssets.Path("fuzz/graphics-canvas/seeds"))
                .Select(file => Path.GetFileName(file))
                .Order(),
        ];

    [Fact]
    public void The_target_is_registered_with_its_sources()
    {
        FuzzTarget? target = FuzzTargets.Find("graphics-canvas");

        Assert.NotNull(target);
        Assert.Equal(["Darkraise.Graphics"], target.InstrumentPrefixes);
        Assert.Null(target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Graphics", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/GraphicsCanvasTarget.cs", target.SourcePaths);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Every_seed_passes(string name) =>
        AssertPasses(File.ReadAllBytes(VerificationAssets.Path($"fuzz/graphics-canvas/seeds/{name}")), name);

    [Fact]
    public void Random_programs_pass()
    {
        var random = new Random(2026);
        for (int i = 0; i < 500; i++)
        {
            byte[] program = new byte[random.Next(1, 600)];
            random.NextBytes(program);
            AssertPasses(program, $"program {i}, {Convert.ToHexString(program)}");
        }
    }

    private static void AssertPasses(byte[] input, string name)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(FuzzTargets.Find("graphics-canvas")!, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{name}");
    }
}
