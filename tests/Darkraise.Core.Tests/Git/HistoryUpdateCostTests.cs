using Darkraise.Git.Log;
using Darkraise.Git.Objects;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

[CollectionDefinition(nameof(HistoryUpdateCostTests), DisableParallelization = true)]
public sealed class HistoryUpdateCostCollectionDefinition { }

// The allocation counter is process-wide, so these tests run alone.
[Collection(nameof(HistoryUpdateCostTests))]
public sealed class HistoryUpdateCostTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // The owner's bar (16 MiB for an update plus one layout pass on 100,000 commits) leaves about 48 B per held commit
    // once the layout pass's 8.97 MB and about 3 MB of fixed cost are taken out.
    [Theory]
    [InlineData(LogSource.Managed)]
    [InlineData(LogSource.Git)]
    public async Task A_one_commit_update_costs_at_most_48_bytes_per_held_commit(LogSource preferred)
    {
        var small = await SmallestUpdateBytesAsync(preferred, 10000);
        var large = await SmallestUpdateBytesAsync(preferred, 40000);

        var perCommit = (large - small) / 30000.0;
        Assert.True(perCommit <= 48, $"{preferred}: {perCommit:F1} B per held commit ({small} B at 10,000, {large} B at 40,000)");
    }

    public void Dispose() => _environment.Dispose();

    private async Task<long> SmallestUpdateBytesAsync(LogSource preferred, int commits)
    {
        var repository = await _environment.InitRepositoryAsync($"{preferred}-{commits}");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(commits));
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var options = new HistoryReadOptions
        {
            Preferred = preferred,
            Objects = preferred == LogSource.Managed ? ObjectDatabase.Open(layout) : null,
        };
        var read = GitHistory.ReadAsync(_environment.Runner, layout, refs, LogQuery.AllRefs(refs), options);
        await foreach (var _ in read) { }
        if (preferred == LogSource.Managed)
            Assert.Equal(LogSource.Managed, read.Reader);
        var state = read.State ?? throw new InvalidOperationException("the read kept no state");
        var head = (await _environment.GitAsync(repository, "rev-parse", "HEAD")).Trim();
        var tree = (await _environment.GitAsync(repository, "rev-parse", "HEAD^{tree}")).Trim();

        // One warm-up update, so previous's index and the database's caches exist, then three measured ones, each from
        // the same state and each followed by moving HEAD back.
        var smallest = long.MaxValue;
        for (var run = 0; run < 4; run++)
        {
            var commit = (await _environment.GitAsync(repository, "commit-tree", tree, "-p", head, "-m", $"run {run}")).Trim();
            await _environment.GitAsync(repository, "update-ref", "HEAD", commit);
            var moved = await RefStore.ReadAsync(_environment.Runner, layout);
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var update = await GitHistory.UpdateAsync(
                _environment.Runner,
                layout,
                state,
                moved,
                LogQuery.AllRefs(moved),
                options
            );
            var bytes = GC.GetTotalAllocatedBytes(precise: true) - before;

            Assert.Null(update.Reason);
            Assert.Equal(1, update.Read);
            Assert.Equal(
                await CrossCheckHarness.OracleAsync(_environment, repository),
                update.State!.Commits.Select(info => info.Sha).ToList()
            );
            if (run > 0)
                smallest = Math.Min(smallest, bytes);
            await _environment.GitAsync(repository, "update-ref", "HEAD", head);
        }
        return smallest;
    }
}
