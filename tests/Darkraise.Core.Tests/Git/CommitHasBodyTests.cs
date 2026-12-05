using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git;

public sealed class CommitHasBodyTests : IDisposable
{
    private static readonly (string Message, bool HasBody)[] Messages =
    [
        ("subject only", false),
        ("subject and body\n\nThe body says why.", true),
        ("a subject wrapped\nover two lines", false),
        ("trailers only\n\nSigned-off-by: Ada <ada@example.com>", true),
    ];

    private readonly GitTestEnvironment _environment = new();

    public void Dispose() => _environment.Dispose();

    private async Task<(RepositoryLayout Layout, LogQuery Query, Dictionary<string, bool> Expected)> RepositoryAsync(
        bool commitGraph
    )
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var expected = new Dictionary<string, bool>();
        for (var i = 0; i < Messages.Length; i++)
            expected[await _environment.CommitFileAsync(repository, $"f{i}.txt", $"{i}", Messages[i].Message)] = Messages[
                i
            ].HasBody;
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
    public async Task The_git_log_reader_sets_HasBody()
    {
        var (layout, query, expected) = await RepositoryAsync(commitGraph: false);

        Assert.Equal(expected, await ReadAsync(GitLog.ReadAsync(_environment.Runner, layout, query)));
    }

    [Theory]
    [InlineData(false)] // the walker parses every commit object
    [InlineData(true)] // the commit-graph reader parses the objects the graph names
    public async Task The_managed_readers_set_HasBody(bool commitGraph)
    {
        var (layout, query, expected) = await RepositoryAsync(commitGraph);

        Assert.Equal(expected, await ReadAsync(GitHistory.ReadManagedAsync(_environment.Runner, layout, query)));
    }
}
