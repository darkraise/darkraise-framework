using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git;

// Acceptance tests for the Fork look design (A6), written from the spec's acceptance text.
public sealed class ForkLookAcceptanceTests : IDisposable
{
    private static readonly (string Name, string Message, bool HasBody)[] Commits =
    [
        ("subject-only", "subject only", false),
        ("body", "subject and body\n\nThe body says why.", true),
        ("wrapped-subject", "a subject wrapped\nover two lines", false),
        ("trailers-only", "trailers only\n\nSigned-off-by: Ada <ada@example.com>", true),
        ("two-paragraph-body", "subject\n\nfirst paragraph\n\nsecond paragraph", true),
    ];

    private readonly GitTestEnvironment _environment = new();

    public void Dispose() => _environment.Dispose();

    private async Task<(RepositoryLayout Layout, LogQuery Query, Dictionary<string, bool> Expected)> SetUpAsync(bool commitGraph)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var expected = new Dictionary<string, bool>();
        foreach (var (name, message, hasBody) in Commits)
            expected[await _environment.CommitFileAsync(repository, $"{name}.txt", name, message)] = hasBody;
        if (commitGraph)
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var opened = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(opened.Success, opened.Message);
        var refs = await RefStore.ReadAsync(_environment.Runner, opened.Layout);
        return (opened.Layout, LogQuery.AllRefs(refs), expected);
    }

    private static async Task<Dictionary<string, bool>> ReadAsync(IAsyncEnumerable<CommitInfo> commits)
    {
        var read = new Dictionary<string, bool>();
        await foreach (var commit in commits)
            read[commit.Sha] = commit.HasBody;
        return read;
    }

    [Fact]
    public async Task A6_the_managed_walker_sets_HasBody()
    {
        var (layout, query, expected) = await SetUpAsync(commitGraph: false);

        Assert.Equal(LogSource.Managed, GitHistory.Resolve(layout, query, LogSource.Managed));
        var read = await ReadAsync(GitHistory.ReadAsync(_environment.Runner, layout, query, LogSource.Managed));

        Assert.Equal(expected, read);
    }

    [Fact]
    public async Task A6_the_commit_graph_reader_sets_HasBody()
    {
        var (layout, query, expected) = await SetUpAsync(commitGraph: true);

        Assert.Equal(LogSource.Managed, GitHistory.Resolve(layout, query, LogSource.Managed));
        var read = await ReadAsync(GitHistory.ReadAsync(_environment.Runner, layout, query, LogSource.Managed));

        Assert.Equal(expected, read);
    }

    [Fact]
    public async Task A6_the_git_log_reader_sets_HasBody()
    {
        var (layout, query, expected) = await SetUpAsync(commitGraph: false);

        var read = await ReadAsync(GitLog.ReadAsync(_environment.Runner, layout, query));

        Assert.Equal(expected, read);
    }

    [Fact]
    public async Task A6_the_git_log_reader_over_a_commit_graph_repository_sets_HasBody()
    {
        var (layout, query, expected) = await SetUpAsync(commitGraph: true);

        var read = await ReadAsync(GitLog.ReadAsync(_environment.Runner, layout, query));

        Assert.Equal(expected, read);
    }
}
