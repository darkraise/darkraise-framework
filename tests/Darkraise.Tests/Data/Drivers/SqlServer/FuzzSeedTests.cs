using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer.ConnectionStrings;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class FuzzSeedTests
{
    private static readonly string[] Ids = ["data-sqlserver-tokens", "data-sqlserver-values", "data-sqlserver-connstring"];

    [Theory]
    [InlineData("data-sqlserver-tokens")]
    [InlineData("data-sqlserver-values")]
    [InlineData("data-sqlserver-connstring")]
    public void Seeds_run_clean(string targetId)
    {
        FuzzTarget target = FuzzTargets.Find(targetId) ?? throw new InvalidOperationException($"no fuzz target {targetId}");
        Assert.Equal(targetId != "data-sqlserver-connstring", target.Expected!(new DatabaseProtocolException("x")));
        Assert.Equal(targetId == "data-sqlserver-values", target.Expected!(new InvalidCastException()));
        Assert.False(target.Expected!(new InvalidOperationException()));

        byte[][] seeds = Seeds(targetId);
        Assert.NotEmpty(seeds);
        using var oracle = new FuzzOracle();
        foreach (byte[] seed in seeds)
        {
            FuzzVerdict verdict = oracle.Evaluate(target, seed, FuzzOracle.TheoryDeadline);
            Assert.True(
                verdict.Kind == FuzzKind.Pass,
                $"{Convert.ToHexString(seed.AsSpan(0, Math.Min(seed.Length, 32)))}: {verdict.Kind}: {verdict.Message}\n{verdict.ExceptionType}\n{verdict.StackTrace}"
            );
            Assert.True(
                verdict.MaxRequestBytes <= target.Budgets.MaxRequest,
                $"a seed requested {verdict.MaxRequestBytes} bytes"
            );
        }
    }

    // The tokens seeds reach every path the selector picks (pre-login, login, command, batch, script, transaction);
    // the values seeds read through every getter; the connection-string seeds name every keyword.
    [Fact]
    public void Seeds_cover_every_path_getter_and_keyword()
    {
        Assert.Equal([0, 1, 2, 3, 4, 5], Seeds("data-sqlserver-tokens").Select(s => s[0] % 6).Distinct().Order());
        int kinds = Enum.GetValues<ScalarKind>().Length;
        Assert.Equal(
            Enumerable.Range(0, kinds),
            Seeds("data-sqlserver-values").Where(s => s.Length > 0).Select(s => s[0] % kinds).Distinct().Order()
        );

        string[] texts = [.. Seeds("data-sqlserver-connstring").Select(s => Normalize(System.Text.Encoding.UTF8.GetString(s)))];
        foreach (SqlServerKeyword keyword in Enum.GetValues<SqlServerKeyword>())
        {
            string name = Normalize(KeywordTable.Name(keyword)) + "=";
            Assert.True(texts.Any(t => t.StartsWith(name, StringComparison.Ordinal) || t.Contains(";" + name)), name);
        }
    }

    [Fact]
    public void Registered()
    {
        string[] all = [.. FuzzTargets.All.Select(t => t.Id)];
        string[] assets = [.. VerificationAssets.Locate().Register.Assets.Select(a => a.Id)];
        foreach (string id in Ids)
        {
            Assert.Contains(id, all);
            Assert.Contains($"fuzz.{id}", assets);
        }
    }

    private static byte[][] Seeds(string targetId)
    {
        string root = VerificationAssets.Path($"fuzz/{targetId}");
        return
        [
            .. new[] { "corpus", "repros", "seeds" }
                .Select(part => Path.Combine(root, part))
                .Where(Directory.Exists)
                .SelectMany(Directory.EnumerateFiles)
                .Where(file => !Path.GetFileName(file).StartsWith('.'))
                .Order(StringComparer.Ordinal)
                .Select(File.ReadAllBytes),
        ];
    }

    private static string Normalize(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
}
