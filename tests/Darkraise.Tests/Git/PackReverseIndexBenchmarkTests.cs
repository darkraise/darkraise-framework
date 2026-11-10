using System.Diagnostics;
using System.Globalization;
using System.Text;
using Darkraise.Git.Layout;
using Darkraise.Git.Objects;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

// First-screen latency on one large pack, with and without git's .rev reverse index. Open is the first TryRead of
// the tip (it reads the pack index); batch is TryReadMany of the first screen's 500 commits. The ReverseIndex arm
// times a second batch, against a delta-base cache the first one warmed, so its batch figures are not comparable with
// the other arms'. Every pass opens a fresh ObjectDatabase, so no pass reuses another's parsed index or sorted
// offsets. Wall-clock timings mean nothing under the full suite's parallel load, so this runs only on request, like
// ManagedGraphBenchmarkTests.
public sealed class PackReverseIndexBenchmarkTests(ITestOutputHelper output) : IDisposable
{
    private const int BatchCommits = 1_000_000;
    private const int ScreenRows = 500;
    private const int Passes = 5;

    private readonly GitTestEnvironment _environment = new();

    private enum Arm
    {
        ReverseIndex,
        ObjectByObject,
        Sorted,
    }

    [Fact]
    [Trait("Category", "Timing")]
    public async Task First_screen_latency_is_measured_with_and_without_a_reverse_index()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DARKRAISE_GIT_BENCH") == "1",
            "Set DARKRAISE_GIT_BENCH=1 to run the reverse index benchmark."
        );
        var commits = Environment.GetEnvironmentVariable("DARKRAISE_GIT_BENCH_COMMITS") is { Length: > 0 } text
            ? int.Parse(text, CultureInfo.InvariantCulture)
            : 10_000_000;
        Assert.True(commits >= ScreenRows, $"DARKRAISE_GIT_BENCH_COMMITS must be at least {ScreenRows}.");

        var repository = await _environment.InitRepositoryAsync("big");
        for (var first = 1; first <= commits; first += BatchCommits)
            await ImportAsync(repository, first, Math.Min(commits, first + BatchCommits - 1));
        await _environment.GitAsync(repository, "-c", "pack.writeReverseIndex=true", "repack", "-adq", "--window=0");
        var indexPath = Assert.Single(ObjectFixtures.IndexPaths(repository));
        var reverseIndex = Path.ChangeExtension(indexPath, ".rev");
        var hidden = reverseIndex + ".hidden";
        Assert.True(File.Exists(reverseIndex));
        var layout = await CatFileOracle.LayoutAsync(_environment, repository);
        var tip = await _environment.GitAsync(repository, "rev-parse", "main");
        var screen = (await _environment.GitAsync(repository, "rev-list", $"--max-count={ScreenRows}", "main")).Split('\n');
        Assert.Equal(ScreenRows, screen.Length);

        var timings = Enum.GetValues<Arm>().ToDictionary(arm => arm, _ => new List<(TimeSpan Open, TimeSpan Batch)>());
        var objectCount = 0;
        for (var pass = 0; pass < Passes; pass++)
        {
            foreach (var arm in Enum.GetValues<Arm>())
            {
                // Moved aside rather than deleted, so the next ReverseIndex pass finds the file again.
                if (arm == Arm.ReverseIndex && File.Exists(hidden))
                    File.Move(hidden, reverseIndex);
                else if (arm != Arm.ReverseIndex && File.Exists(reverseIndex))
                    File.Move(reverseIndex, hidden);
                var (open, batch, count) = Measure(layout, tip, screen, arm);
                timings[arm].Add((open, batch));
                objectCount = count;
            }
        }
        if (File.Exists(hidden))
            File.Move(hidden, reverseIndex);

        var lines = Enum.GetValues<Arm>()
            .Select(arm =>
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{arm}: {commits:N0} commits, {objectCount:N0} objects, open median {Median(timings[arm].Select(t => t.Open)):F0} ms, batch median {Median(timings[arm].Select(t => t.Batch)):F0} ms"
                )
            )
            .ToList();
        foreach (var line in lines)
            output.WriteLine(line);
        // The Testing Platform does not print a passing test's output, so the timings also go to DARKRAISE_GIT_BENCH_OUT.
        if (Environment.GetEnvironmentVariable("DARKRAISE_GIT_BENCH_OUT") is { Length: > 0 } outFile)
            await File.AppendAllLinesAsync(outFile, lines);
    }

    private static (TimeSpan Open, TimeSpan Batch, int Count) Measure(
        RepositoryLayout layout,
        string tip,
        string[] screen,
        Arm arm
    )
    {
        var stopwatch = Stopwatch.StartNew();
        var database = ObjectDatabase.Open(layout);
        using var session = database.OpenSession();
        if (arm == Arm.Sorted)
            session.SortedOffsetsLimit = int.MaxValue;
        Assert.True(session.TryRead(tip, out _));
        var open = stopwatch.Elapsed;
        var start = open;
        // A first batch over the sorted offsets limit declines the .rev file, so the timed batch is the second.
        if (arm == Arm.ReverseIndex)
        {
            session.TryReadMany(screen);
            start = stopwatch.Elapsed;
        }
        var objects = session.TryReadMany(screen);
        var batch = stopwatch.Elapsed - start;

        Assert.All(objects, read => Assert.NotNull(read));
        var index = Assert.Single(session.Packs).Index;
        Assert.Equal(arm == Arm.ReverseIndex, index.HasReverseIndex);
        // A smoke run's pack can be under the default limit, where the object-by-object arm sorts too.
        if (arm != Arm.ObjectByObject || index.Count > ObjectReadSession.DefaultSortedOffsetsLimit)
            Assert.Equal(arm == Arm.Sorted, index.HasSortedOffsetsForTest);
        return (open, batch, index.Count);
    }

    // Commits first..last on main, all with the empty tree. fast-import does not read refs/heads/main itself, so a
    // batch after the first starts from main's tip explicitly.
    private async Task ImportAsync(string repository, int first, int last)
    {
        var script = new StringBuilder();
        for (var i = first; i <= last; i++)
        {
            script.Append("commit refs/heads/main\n");
            script.Append(CultureInfo.InvariantCulture, $"committer Bench <bench@example.invalid> {1_700_000_000 + i} +0000\n");
            script.Append(CultureInfo.InvariantCulture, $"data <<EOF\ncommit {i}\nEOF\n");
            if (i == first && first > 1)
                script.Append("from refs/heads/main^0\n");
            script.Append('\n');
        }
        await SyntheticHistory.ImportAsync(_environment, repository, Encoding.UTF8.GetBytes(script.ToString()));
    }

    private static double Median(IEnumerable<TimeSpan> values)
    {
        var sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2].TotalMilliseconds;
    }

    public void Dispose() => _environment.Dispose();
}
