using Darkraise.Data.Drivers;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Malformed;

// D11: the data-sqlite-file and data-sqlite-journal targets are registered, end only in DatabaseException, and pass on
// every seed.
public sealed class FuzzSeedTests
{
    [Theory]
    [InlineData("data-sqlite-file", 10)]
    [InlineData("data-sqlite-journal", 14)]
    public void Seeds_run_clean(string id, int minimum)
    {
        FuzzTarget target = FuzzTargets.Find(id) ?? throw new InvalidOperationException($"no fuzz target {id}");
        Assert.True(target.Expected!(new DatabaseProtocolException("x")));
        Assert.False(target.Expected!(new InvalidOperationException()));

        string root = VerificationAssets.Path($"fuzz/{id}");
        byte[][] seeds =
        [
            .. new[] { "corpus", "repros", "seeds" }
                .Select(part => Path.Combine(root, part))
                .Where(Directory.Exists)
                .SelectMany(Directory.EnumerateFiles)
                .Order(StringComparer.Ordinal)
                .Select(File.ReadAllBytes),
        ];
        Assert.True(seeds.Length >= minimum);
        using var oracle = new FuzzOracle();
        foreach (byte[] seed in seeds)
        {
            FuzzVerdict verdict = oracle.Evaluate(target, seed, FuzzOracle.TheoryDeadline);
            Assert.True(
                verdict.Kind == FuzzKind.Pass,
                $"{seed.Length} bytes: {verdict.Kind}: {verdict.Message}\n{verdict.ExceptionType}\n{verdict.StackTrace}"
            );
        }
    }

    [Theory]
    [InlineData("data-sqlite-file")]
    [InlineData("data-sqlite-journal")]
    public void Registered(string id)
    {
        Assert.Contains(id, FuzzTargets.All.Select(t => t.Id));
        Assert.Contains($"fuzz.{id}", VerificationAssets.Locate().Register.Assets.Select(a => a.Id));
    }
}
