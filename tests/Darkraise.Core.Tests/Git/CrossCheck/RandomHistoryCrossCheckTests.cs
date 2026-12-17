namespace Darkraise.Tests.Git.CrossCheck;

public sealed class RandomHistoryCrossCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Theory]
    [InlineData(1, 40)]
    [InlineData(2, 90)]
    [InlineData(3, 300)]
    [InlineData(4, 300)]
    [InlineData(5, 600)]
    [InlineData(6, 90)]
    public async Task Random_histories_match_git_without_and_with_a_commit_graph(int seed, int commits)
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, $"dag{seed}", seed, commits);
        var main = await _environment.GitAsync(repository, "rev-parse", "refs/heads/main");
        string[][] revisionSets =
        [
            ["HEAD"],
            ["refs/heads/main", "HEAD", "--tags"],
            [main, "refs/tags/nested"],
        ];

        Assert.NotEmpty(await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository));
        foreach (var revisions in revisionSets)
            await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, revisions);

        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, incremental: true);
        foreach (var revisions in revisionSets)
            await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, revisions, incremental: true);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, maxCount: 7, incremental: true);
    }

    public void Dispose() => _environment.Dispose();
}
