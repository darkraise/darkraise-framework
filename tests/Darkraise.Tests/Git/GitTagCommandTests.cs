using Darkraise.Git.Branching;
using Darkraise.Git.Errors;

namespace Darkraise.Tests.Git;

public sealed class GitTagCommandTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public async Task A_tag_without_a_message_is_lightweight()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);

        var result = await GitBranching.CreateTagAsync(_environment.Runner, layout, "v1", "main", null);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("commit", await _environment.GitAsync(repository, "cat-file", "-t", "refs/tags/v1"));
        Assert.Equal(commits["main 2"], await _environment.GitAsync(repository, "rev-parse", "refs/tags/v1"));
    }

    [Fact]
    public async Task A_lightweight_tag_ignores_tag_gpgSign()
    {
        var (repository, layout, _) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "config", "tag.gpgSign", "true");

        var result = await GitBranching.CreateTagAsync(_environment.Runner, layout, "v1", "main", null);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("commit", await _environment.GitAsync(repository, "cat-file", "-t", "refs/tags/v1"));
    }

    [Fact]
    public async Task A_tag_with_a_message_is_annotated_and_keeps_hash_lines()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);

        var result = await GitBranching.CreateTagAsync(
            _environment.Runner,
            layout,
            "v2",
            commits["base"],
            "Phát hành 2\r\n\r\n#12 stays\r\n"
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("tag", await _environment.GitAsync(repository, "cat-file", "-t", "refs/tags/v2"));
        Assert.Equal(commits["base"], await _environment.GitAsync(repository, "rev-parse", "refs/tags/v2^{commit}"));
        Assert.Equal(
            "Phát hành 2\n\n#12 stays",
            await _environment.GitAsync(repository, "for-each-ref", "--format=%(contents)", "refs/tags/v2")
        );
    }

    [Fact]
    public async Task Creating_refuses_an_existing_name_an_invalid_name_and_an_unknown_target()
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);
        await GitBranching.CreateTagAsync(_environment.Runner, layout, "v1", "main", null);

        var existing = await GitBranching.CreateTagAsync(_environment.Runner, layout, "v1", "topic", null);
        var invalid = await GitBranching.CreateTagAsync(_environment.Runner, layout, "bad name", "topic", null);
        var unknown = await GitBranching.CreateTagAsync(_environment.Runner, layout, "v3", "no-such-target", "message");

        Assert.Contains("tag 'v1' already exists", existing.Run.StandardError);
        Assert.Contains("'bad name' is not a valid tag name", invalid.Run.StandardError);
        Assert.Contains("Failed to resolve 'no-such-target' as a valid ref", unknown.Run.StandardError);
        Assert.All(new[] { existing, invalid, unknown }, result => Assert.Equal(GitErrorKind.Unknown, result.Error));
    }

    [Fact]
    public async Task A_tag_is_deleted_once()
    {
        var (repository, layout, _) = await BranchingFixture.DivergedAsync(_environment);
        await GitBranching.CreateTagAsync(_environment.Runner, layout, "v1", "main", null);

        var deleted = await GitBranching.DeleteTagAsync(_environment.Runner, layout, "v1");
        var again = await GitBranching.DeleteTagAsync(_environment.Runner, layout, "v1");

        Assert.True(deleted.Success, deleted.Run.StandardError);
        Assert.Equal("", await _environment.GitAsync(repository, "tag", "--list"));
        Assert.Equal(GitErrorKind.Unknown, again.Error);
        Assert.Contains("tag 'v1' not found", again.Run.StandardError);
    }

    [Fact]
    public async Task A_tag_is_pushed_and_a_conflicting_remote_tag_refuses()
    {
        var (repository, layout, remote, commits) = await BranchingFixture.WithRemoteAsync(_environment);
        await GitBranching.CreateTagAsync(_environment.Runner, layout, "v1", "main", "release");

        var pushed = await GitBranching.PushTagAsync(_environment.Runner, layout, "origin", "v1");
        await _environment.GitAsync(repository, "tag", "-f", "v1", commits["base"]);
        var conflicting = await GitBranching.PushTagAsync(_environment.Runner, layout, "origin", "v1");

        Assert.True(pushed.Success, pushed.Run.StandardError);
        Assert.Equal(commits["main 2"], await _environment.GitAsync(remote, "rev-parse", "refs/tags/v1^{commit}"));
        Assert.Equal(GitErrorKind.NonFastForward, conflicting.Error);
        Assert.Contains("(already exists)", conflicting.Run.StandardError);
    }

    [Fact]
    public async Task Pushing_a_tag_that_does_not_exist_is_not_a_hook_failure()
    {
        var (_, layout, _, _) = await BranchingFixture.WithRemoteAsync(_environment);

        var result = await GitBranching.PushTagAsync(_environment.Runner, layout, "origin", "no-such-tag");

        Assert.Equal(GitErrorKind.Unknown, result.Error);
        Assert.Contains("src refspec refs/tags/no-such-tag does not match any", result.Run.StandardError);
    }

    public void Dispose() => _environment.Dispose();
}
