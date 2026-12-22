namespace Darkraise.Tests.Git.CrossCheck;

public sealed class LargeHistoryCrossCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public async Task Fifty_thousand_commits_match_git_without_and_with_a_commit_graph()
    {
        var repository = await _environment.InitRepositoryAsync("big");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(50_000));

        Assert.Equal(50_000, (await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository)).Count);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        Assert.Equal(
            50_000,
            (await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, incremental: true)).Count
        );
    }

    public void Dispose() => _environment.Dispose();
}
