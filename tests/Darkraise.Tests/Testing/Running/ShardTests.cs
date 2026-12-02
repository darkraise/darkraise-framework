using Darkraise.Testing.Running;

namespace Darkraise.Tests.Testing.Running;

public sealed class ShardTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void Shards_partition_the_cases_and_keep_classes_and_collections_together(int count)
    {
        TestCase[] cases =
        [
            .. Enumerable
                .Range(0, 300)
                .Select(i => new TestCase
                {
                    Id = $"Ns.Class{i % 40}.Test{i}",
                    Group = $"Ns.Class{i % 40}",
                    Resources = i % 40 < 3 ? ["col"] : [],
                    Body = _ => ValueTask.CompletedTask,
                }),
        ];

        int[][] shards =
        [
            .. Enumerable
                .Range(1, count)
                .Select(shard => Enumerable.Range(0, cases.Length).Where(i => TestShard.Of(cases[i], count) == shard).ToArray()),
        ];

        Assert.Equal(cases.Length, shards.Sum(shard => shard.Length));
        Assert.Equal(Enumerable.Range(0, cases.Length), shards.SelectMany(shard => shard).Order());
        Assert.All(
            cases.GroupBy(testCase => testCase.Group),
            group => Assert.Single(group.Select(testCase => TestShard.Of(testCase, count)).Distinct())
        );
        Assert.Single(
            cases
                .Where(testCase => testCase.Resources.Contains("col"))
                .Select(testCase => TestShard.Of(testCase, count))
                .Distinct()
        );
    }

    [Fact]
    public void The_shard_is_the_fnv_hash_of_the_key()
    {
        static TestCase Case(string id, string? group = null, IReadOnlyList<string>? resources = null) =>
            new()
            {
                Id = id,
                Group = group,
                Resources = resources ?? [],
                Body = _ => ValueTask.CompletedTask,
            };

        Assert.Equal((int)(2166136261u % 7) + 1, TestShard.Of(Case("x", group: "", resources: [""]), 7));
        Assert.Equal((int)(3826002220u % 7) + 1, TestShard.Of(Case("x", group: "b", resources: ["a"]), 7));
        Assert.Equal((int)(3826002220u % 7) + 1, TestShard.Of(Case("x", group: "a"), 7));
        Assert.Equal((int)(3826002220u % 7) + 1, TestShard.Of(Case("a"), 7));
        Assert.Equal((int)(2166136261u % 7) + 1, TestShard.Of(Case(""), 7));
    }

    [Fact]
    public async Task The_host_selects_one_shard_after_the_filters()
    {
        TestCase[] cases =
        [
            .. Enumerable
                .Range(0, 60)
                .Select(i => new TestCase
                {
                    Id = (i % 2 == 0 ? "x" : "y") + $".Class{i % 9}.Test{i}",
                    Group = (i % 2 == 0 ? "x" : "y") + $".Class{i % 9}",
                    Body = _ => ValueTask.CompletedTask,
                }),
        ];
        StringWriter output = new();

        int code = await TestHost.RunAsync(
            ["--list", "--filter", "x", "--shard", "2/3"],
            cases,
            output,
            new StringWriter(),
            TimeProvider.System,
            CancellationToken.None
        );

        string[] expected =
        [
            .. cases
                .Where(testCase => testCase.Id.Contains('x', StringComparison.Ordinal) && TestShard.Of(testCase, 3) == 2)
                .Select(testCase => testCase.Id),
        ];
        Assert.Equal(0, code);
        Assert.NotEmpty(expected);
        Assert.True(expected.Length < cases.Length / 2);
        Assert.Equal(expected, output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }
}
