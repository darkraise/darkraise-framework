using System.Diagnostics;
using System.Globalization;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Git.Graph;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git;

// Wall-clock timings are meaningless under the full suite's parallel load, so this runs only on request. The
// Testing Platform does not print a passing test's output, so the timings also go to DARKRAISE_GIT_BENCH_OUT.
[Trait("Category", "Timing")]
public sealed class GraphBenchmarkTests(ITestOutputHelper output) : IDisposable
{
    private const int CommitCount = 50_000;

    private readonly GitTestEnvironment _environment = new();

    // A main line with a two-parent merge every 50 commits, so the lane builder sees real merges.
    private static byte[] FastImportScript()
    {
        var script = new StringBuilder();
        for (var i = 1; i <= CommitCount; i++)
        {
            script.Append("commit refs/heads/main\n");
            script.Append(CultureInfo.InvariantCulture, $"mark :{i}\n");
            script.Append(CultureInfo.InvariantCulture, $"committer Bench <bench@example.invalid> {1_700_000_000 + i} +0000\n");
            script.Append(CultureInfo.InvariantCulture, $"data <<EOF\ncommit {i}\nEOF\n");
            if (i > 1)
                script.Append(CultureInfo.InvariantCulture, $"from :{i - 1}\n");
            if (i > 2 && i % 50 == 0)
                script.Append(CultureInfo.InvariantCulture, $"merge :{i - 2}\n");
            script.Append('\n');
        }
        return Encoding.UTF8.GetBytes(script.ToString());
    }

    private async Task<(TimeSpan First, TimeSpan Full, int Count)> MeasureAsync(RepositoryLayout layout)
    {
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var builder = new LaneLayoutBuilder();
        var stopwatch = Stopwatch.StartNew();
        TimeSpan? first = null;
        var count = 0;
        await foreach (var commit in GitLog.ReadAsync(_environment.Runner, layout, LogQuery.AllRefs(refs)))
        {
            builder.Add(commit.Sha, commit.Parents);
            first ??= stopwatch.Elapsed;
            count++;
        }
        return (first ?? stopwatch.Elapsed, stopwatch.Elapsed, count);
    }

    [Fact]
    public async Task Fifty_thousand_commits_stream_and_lay_out_within_two_seconds()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DARKRAISE_GIT_BENCH") == "1",
            "Set DARKRAISE_GIT_BENCH=1 to run the git graph benchmark."
        );
        var repository = await _environment.InitRepositoryAsync("big");
        var import = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["fast-import", "--quiet"]) { IsRead = false, StandardInput = FastImportScript() }
        );
        Assert.True(import.Success, import.StandardError);
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);

        var withoutGraph = await MeasureAsync(open.Layout);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var withGraph = await MeasureAsync(open.Layout);

        string[] lines =
        [
            string.Create(
                CultureInfo.InvariantCulture,
                $"no commit-graph: first commit {withoutGraph.First.TotalMilliseconds:F0} ms, full graph {withoutGraph.Full.TotalMilliseconds:F0} ms"
            ),
            string.Create(
                CultureInfo.InvariantCulture,
                $"commit-graph:    first commit {withGraph.First.TotalMilliseconds:F0} ms, full graph {withGraph.Full.TotalMilliseconds:F0} ms"
            ),
        ];
        foreach (var line in lines)
            output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("DARKRAISE_GIT_BENCH_OUT") is { Length: > 0 } outFile)
            await File.AppendAllLinesAsync(outFile, lines);
        Assert.Equal(CommitCount, withoutGraph.Count);
        Assert.Equal(CommitCount, withGraph.Count);
        Assert.True(withGraph.Full < TimeSpan.FromSeconds(2), $"full graph with a commit-graph took {withGraph.Full}");
    }

    public void Dispose() => _environment.Dispose();
}
