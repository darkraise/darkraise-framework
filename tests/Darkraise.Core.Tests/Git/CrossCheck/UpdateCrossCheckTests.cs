using System.Globalization;
using System.Text;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git.CrossCheck;

public sealed class UpdateCrossCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Theory]
    [InlineData(LogSource.Managed)]
    [InlineData(LogSource.Git)]
    public Task A_sequence_of_ref_changes_keeps_git_s_order(LogSource preferred) => ScenarioAsync(preferred);

    public void Dispose() => _environment.Dispose();

    // A 3,000-commit random history and its state, then five ref changes, each updated from the previous update's
    // state and compared with git's order; Task 25 runs it again with a preference for git log.
    internal async Task ScenarioAsync(LogSource preferred)
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, $"scenario-{preferred}", 5, 3000);
        var main = await Rev(repository, "refs/heads/main");
        await SyntheticHistory.ImportAsync(_environment, repository, BranchScript("four", main, 4, 1_700_100_000));
        var listed = await CrossCheckHarness.OracleAsync(_environment, repository);
        var deep = listed[listed.Count / 2];
        await SyntheticHistory.ImportAsync(_environment, repository, BranchScript("doomed", deep, 3, 1_700_100_100));
        await _environment.GitAsync(repository, "branch", "onto", listed[listed.Count / 10]);
        await SyntheticHistory.ImportAsync(_environment, repository, BranchScript("work", main, 6, 1_700_100_200));
        await _environment.GitAsync(repository, "checkout", "-q", "work");
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        if (preferred == LogSource.Managed)
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var options = new HistoryReadOptions { Preferred = preferred };
        var read = GitHistory.ReadAsync(_environment.Runner, layout, refs, LogQuery.AllRefs(refs), options);
        await foreach (var _ in read) { }
        if (preferred == LogSource.Managed)
            Assert.Equal(LogSource.Managed, read.Reader);
        var state = read.State ?? throw new InvalidOperationException("the read kept no state");

        var second = Path.Combine(_environment.Root, $"scenario-{preferred}-other");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--bare", repository, second);
        var oracle = await CrossCheckHarness.OracleAsync(_environment, repository);
        await SyntheticHistory.ImportAsync(_environment, second, FetchScript(oracle));
        await _environment.GitAsync(repository, "fetch", "-q", second, "refs/heads/f*:refs/remotes/other/f*");
        var fetched = await UpdateAsync(repository, layout, state, options);
        Assert.Equal(500, fetched.Read);
        var held = state.Commits.Select(commit => commit.Sha).ToHashSet(StringComparer.Ordinal);
        var next = fetched.State!;
        var lastNew = next
            .Commits.Select((commit, index) => (commit, index))
            .Where(row => !held.Contains(row.commit.Sha))
            .Max(row => row.index);
        Assert.Contains(next.Commits.Take(lastNew), commit => held.Contains(commit.Sha));
        state = next;

        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~5");
        state = (await UpdateAsync(repository, layout, state, options)).State!;

        await _environment.GitAsync(repository, "commit", "-q", "--amend", "--allow-empty", "-m", "amended");
        state = (await UpdateAsync(repository, layout, state, options)).State!;

        await _environment.GitAsync(repository, "rebase", "-q", "--onto", "onto", main, "four");
        state = (await UpdateAsync(repository, layout, state, options)).State!;

        await _environment.GitAsync(repository, "branch", "-D", "doomed");
        await UpdateAsync(repository, layout, state, options);
    }

    private async Task<HistoryUpdate> UpdateAsync(
        string repository,
        RepositoryLayout layout,
        HistoryState previous,
        HistoryReadOptions options
    )
    {
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var update = await GitHistory.UpdateAsync(_environment.Runner, layout, previous, refs, LogQuery.AllRefs(refs), options);

        Assert.Null(update.Reason);
        if (options.Preferred == LogSource.Git && update.Read > 0)
            Assert.Equal(LogSource.Git, update.Reader);
        var state = Assert.IsType<HistoryState>(update.State);
        var oracle = await CrossCheckHarness.OracleAsync(_environment, repository);
        Assert.Equal(oracle, state.Commits.Select(commit => commit.Sha).ToList());
        foreach (var gone in previous.Commits.Select(commit => commit.Sha).Except(oracle, StringComparer.Ordinal))
            Assert.Equal(-1, state.IndexOf(gone));
        return update;
    }

    private Task<string> Rev(string repository, string revision) => _environment.GitAsync(repository, "rev-parse", revision);

    // A branch of commits that each add a file, from the given commit.
    private static byte[] BranchScript(string name, string from, int commits, long time)
    {
        var script = new StringBuilder();
        for (var i = 1; i <= commits; i++)
        {
            script.Append(CultureInfo.InvariantCulture, $"commit refs/heads/{name}\n");
            script.Append(CultureInfo.InvariantCulture, $"committer Committer <committer@example.invalid> {time + i} +0000\n");
            script.Append(CultureInfo.InvariantCulture, $"data <<EOF\n{name} {i}\nEOF\n");
            if (i == 1)
                script.Append(CultureInfo.InvariantCulture, $"from {from}\n");
            script.Append(CultureInfo.InvariantCulture, $"M 644 inline {name}-{i}.txt\ndata <<EOF\n{i}\nEOF\n\n");
        }
        return Encoding.UTF8.GetBytes(script.ToString());
    }

    // 500 commits on 40 branches: the first ten fork two thirds of the way down and carry old dates, so git lists them
    // below rows the state holds; the rest fork near the top with new dates.
    private static byte[] FetchScript(IReadOnlyList<string> oracle)
    {
        var script = new StringBuilder();
        for (var branch = 0; branch < 40; branch++)
        {
            var commits = branch < 20 ? 13 : 12;
            var from = branch < 10 ? oracle[oracle.Count * 2 / 3 + branch * 7] : oracle[branch * 3];
            var time = branch < 10 ? 1_600_000_000L + branch * 100 : 1_800_000_000L + branch * 100;
            for (var i = 1; i <= commits; i++)
            {
                script.Append(CultureInfo.InvariantCulture, $"commit refs/heads/f{branch}\n");
                script.Append(CultureInfo.InvariantCulture, $"committer Fetch <fetch@example.invalid> {time + i} +0000\n");
                script.Append(CultureInfo.InvariantCulture, $"data <<EOF\nf{branch} {i}\nEOF\n");
                if (i == 1)
                    script.Append(CultureInfo.InvariantCulture, $"from {from}\n");
                script.Append('\n');
            }
        }
        return Encoding.UTF8.GetBytes(script.ToString());
    }
}
