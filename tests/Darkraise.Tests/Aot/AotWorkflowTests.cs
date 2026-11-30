using System.Text.RegularExpressions;
using Darkraise.AotTests;

namespace Darkraise.Tests.Aot;

public sealed class AotWorkflowTests
{
    [Theory]
    [InlineData("portable-tests.yml", 1)]
    [InlineData("ci.yml", 2)]
    public void Every_leg_expects_every_registered_check(string workflow, int legs)
    {
        string text = File.ReadAllText(Path.Combine(RepositoryRoot(), ".github", "workflows", workflow));

        int[] minimums = Regex
            .Matches(text, @"--minimum-expected-checks (\d+)")
            .Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();

        Assert.True(minimums.Length >= legs, $"{workflow} names --minimum-expected-checks {minimums.Length} times");
        Assert.All(minimums, minimum => Assert.Equal(CheckRegistry.All.Count, minimum));
    }

    private static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
