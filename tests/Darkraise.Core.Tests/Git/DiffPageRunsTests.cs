using Darkraise.Git.Diff;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class DiffPageRunsTests
{
    private static readonly string[] Fixed = ["diff-tree", "-p", "-M", "--no-color", "HEAD"];

    private static FileChange Change(char kind, int index) =>
        kind switch
        {
            'A' => new FileChange(ChangeKind.Added, $"a{index}"),
            'D' => new FileChange(ChangeKind.Deleted, $"d{index}"),
            'R' => new FileChange(ChangeKind.Renamed, $"new{index}", $"old{index}", 90),
            'C' => new FileChange(ChangeKind.Copied, $"copy{index}", $"source{index}", 90),
            'T' => new FileChange(ChangeKind.TypeChanged, $"t{index}"),
            _ => new FileChange(ChangeKind.Modified, $"m{index}"),
        };

    private static int Characters(DiffRun run) =>
        Fixed.Append("--").Concat(run.Pathspecs).Sum(argument => (2 * argument.Length) + 3);

    // A run is written as its need (N: no renames, R: renames) and its pathspecs without their magic.
    [Theory]
    [InlineData("AAMD", "N a0 a1 m2 d3")]
    [InlineData("RMR", "R old0 new0 m1 old2 new2")]
    [InlineData("M", "R m0")]
    [InlineData("ARA", "N a0|R old1 new1|N a2")]
    [InlineData("MA", "R m0|N a1")]
    [InlineData("CTD", "R source0 copy0 t1|N d2")]
    [InlineData("", "")]
    public void Runs_follow_rename_needs(string changes, string expected)
    {
        var (runs, allPlanned) = DiffPageRuns.Plan([.. changes.Select(Change)], Fixed);

        Assert.All(runs.SelectMany(run => run.Pathspecs), spec => Assert.StartsWith(":(literal)", spec));
        var written = runs.Select(run =>
            string.Join(' ', run.Pathspecs.Select(spec => spec[":(literal)".Length..]).Prepend(run.NoRenames ? "N" : "R"))
        );
        Assert.Equal(expected, string.Join('|', written));
        Assert.True(allPlanned);
    }

    [Fact]
    public void At_most_eight_kind_runs()
    {
        var changes = new List<FileChange>();
        for (var i = 0; changes.Count < 300; i++)
        {
            changes.Add(Change(i % 2 == 0 ? 'R' : 'A', i));
            if (i % 5 == 4)
                changes.Add(Change('M', i));
        }

        var (runs, allPlanned) = DiffPageRuns.Plan(changes, Fixed);

        Assert.False(allPlanned);
        Assert.Equal([false, true, false, true, false, true, false, true], runs.Select(run => run.NoRenames));
        var planned = runs.SelectMany(run => run.Changes).ToList();
        Assert.Equal(changes.Take(planned.Count), planned);
        // Eight alternating changes and the Modified after the fifth, which stays in the fifth's run.
        Assert.Equal(9, planned.Count);
        Assert.Equal([ChangeKind.Renamed, ChangeKind.Modified], runs[4].Changes.Select(change => change.Kind));
    }

    [Fact]
    public void Long_runs_split_under_the_argument_limit()
    {
        static string Long(string name) => name.PadRight(180, 'x');
        var changes = Enumerable
            .Range(0, 2000)
            .Select(i =>
                i % 7 == 0
                    ? new FileChange(ChangeKind.Renamed, Long($"new{i}-"), Long($"old{i}-"), 90)
                    : new FileChange(ChangeKind.Modified, Long($"m{i}-"))
            )
            .ToList();

        var (runs, allPlanned) = DiffPageRuns.Plan(changes, Fixed);

        Assert.True(allPlanned);
        Assert.True(runs.Count > DiffPageRuns.MaxRuns, $"{runs.Count} runs");
        Assert.All(runs, run => Assert.False(run.NoRenames));
        Assert.All(runs, run => Assert.True(Characters(run) < DiffPageRuns.MaxArgumentCharacters, $"{Characters(run)}"));
        Assert.Equal(changes, runs.SelectMany(run => run.Changes));
        foreach (var run in runs)
            Assert.Equal(
                run.Changes.SelectMany(change => change.OldPath is null ? [change.Path] : new[] { change.OldPath, change.Path }),
                run.Pathspecs.Select(spec => spec[":(literal)".Length..])
            );
    }

    // A path too long for the limit cannot be split, so it gets a run of its own.
    [Fact]
    public void A_change_over_the_limit_by_itself_gets_its_own_run()
    {
        var (runs, allPlanned) = DiffPageRuns.Plan(
            [Change('M', 0), new FileChange(ChangeKind.Modified, new string('x', 20_000)), Change('M', 2)],
            Fixed
        );

        Assert.True(allPlanned);
        Assert.Equal([1, 1, 1], runs.Select(run => run.Changes.Count));
    }
}
