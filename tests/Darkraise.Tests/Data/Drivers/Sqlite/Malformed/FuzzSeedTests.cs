using Darkraise.Data.Drivers;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Malformed;

// D11: the data-sqlite-file target is registered, ends only in DatabaseException, and passes on every seed.
public sealed class FuzzSeedTests
{
    private const string Id = "data-sqlite-file";

    [Fact]
    public void Seeds_run_clean()
    {
        FuzzTarget target = FuzzTargets.Find(Id) ?? throw new InvalidOperationException($"no fuzz target {Id}");
        Assert.True(target.Expected!(new DatabaseProtocolException("x")));
        Assert.False(target.Expected!(new InvalidOperationException()));

        string root = VerificationAssets.Path($"fuzz/{Id}");
        byte[][] seeds =
        [
            .. new[] { "corpus", "repros", "seeds" }
                .Select(part => Path.Combine(root, part))
                .Where(Directory.Exists)
                .SelectMany(Directory.EnumerateFiles)
                .Order(StringComparer.Ordinal)
                .Select(File.ReadAllBytes),
        ];
        Assert.True(seeds.Length >= 10);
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

    [Fact]
    public void Registered()
    {
        Assert.Contains(Id, FuzzTargets.All.Select(t => t.Id));
        Assert.Contains($"fuzz.{Id}", VerificationAssets.Locate().Register.Assets.Select(a => a.Id));
    }
}
