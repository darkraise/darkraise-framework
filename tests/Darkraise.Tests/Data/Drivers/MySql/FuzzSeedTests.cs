using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;

namespace Darkraise.Tests.Data.Drivers.MySql;

public sealed class FuzzSeedTests
{
    [Theory]
    [InlineData("data-mysql-connstring")]
    [InlineData("data-mysql-packets")]
    [InlineData("data-mysql-values")]
    [InlineData("data-mysql-auth")]
    public void Every_mysql_target_runs_its_seeds(string targetId)
    {
        FuzzTarget target = FuzzTargets.Find(targetId) ?? throw new InvalidOperationException($"no fuzz target {targetId}");
        string root = VerificationAssets.Path($"fuzz/{targetId}");
        string[] seeds =
        [
            .. new[] { "corpus", "repros", "seeds" }
                .Select(part => Path.Combine(root, part))
                .Where(Directory.Exists)
                .SelectMany(Directory.EnumerateFiles)
                .Where(file => !Path.GetFileName(file).StartsWith('.'))
                .Order(StringComparer.Ordinal),
        ];
        Assert.NotEmpty(seeds);

        using var oracle = new FuzzOracle();
        foreach (string seed in seeds)
        {
            FuzzVerdict verdict = oracle.Evaluate(target, File.ReadAllBytes(seed), FuzzOracle.TheoryDeadline);
            Assert.True(
                verdict.Kind == FuzzKind.Pass,
                $"{Path.GetFileName(seed)}: {verdict.Kind}: {verdict.Message}\n{verdict.ExceptionType}\n{verdict.StackTrace}"
            );
            Assert.True(
                verdict.MaxRequestBytes <= target.Budgets.MaxRequest,
                $"{Path.GetFileName(seed)} requested {verdict.MaxRequestBytes} bytes"
            );
        }
    }
}
