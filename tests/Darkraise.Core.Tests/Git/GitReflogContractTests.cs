using Darkraise.Git.Layout;
using Darkraise.Git.Reflog;

namespace Darkraise.Tests.Git;

// Pins the meaning of plan F5's ReflogEntry fields that GitUndo relies on.
public sealed class GitReflogContractTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public async Task Entries_are_newest_first_with_old_and_new_values_and_gits_message()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var second = await _environment.CommitFileAsync(repository, "a.txt", "2\n", "second");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);

        var head = await GitReflog.ReadAsync(_environment.Runner, open.Layout);
        var branch = await GitReflog.ReadAsync(_environment.Runner, open.Layout, "refs/heads/main");
        var limited = await GitReflog.ReadAsync(_environment.Runner, open.Layout, "HEAD", 2);

        Assert.Equal(3, head.Count);
        Assert.Equal((first, second, "reset: moving to HEAD~1"), (head[0].Sha, head[0].PreviousSha, head[0].Message));
        Assert.Equal((second, first, "commit: second"), (head[1].Sha, head[1].PreviousSha, head[1].Message));
        Assert.Equal((first, "commit (initial): first"), (head[2].Sha, head[2].Message));
        var now = DateTimeOffset.Now;
        Assert.InRange(head[0].When, now - TimeSpan.FromMinutes(5), now + TimeSpan.FromMinutes(1));
        Assert.Equal(
            head.Select(entry => (entry.Sha, entry.PreviousSha, entry.Message)),
            branch.Select(entry => (entry.Sha, entry.PreviousSha, entry.Message))
        );
        Assert.Equal(2, limited.Count);
    }

    public void Dispose() => _environment.Dispose();
}
