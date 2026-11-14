using Darkraise.Git.Branching;
using Darkraise.Git.Errors;
using Darkraise.Git.Layout;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed class GitMergeTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // DivergedAsync plus a branch "ahead" at topic 1, which topic is a fast-forward of.
    private async Task<(string Repository, RepositoryLayout Layout, Dictionary<string, string> Commits)> ArrangeAsync()
    {
        var arranged = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(arranged.Repository, "checkout", "-q", "-b", "ahead", arranged.Commits["topic 1"]);
        return arranged;
    }

    [Fact]
    public async Task A_fast_forward_moves_the_branch()
    {
        var (repository, layout, commits) = await ArrangeAsync();

        var result = await GitBranching.MergeAsync(_environment.Runner, layout, new MergeRequest("topic"));

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(commits["topic 2"], await BranchingFixture.HeadAsync(_environment, repository));
    }

    [Fact]
    public async Task Never_fast_forward_records_a_merge_with_the_given_message()
    {
        var (repository, layout, commits) = await ArrangeAsync();

        var result = await GitBranching.MergeAsync(
            _environment.Runner,
            layout,
            new MergeRequest("topic") { FastForward = MergeFastForward.Never, Message = "Hợp nhất topic\r\n\r\n#7 kept\r\n" }
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(
            $"{commits["topic 1"]} {commits["topic 2"]}",
            await _environment.GitAsync(repository, "log", "-1", "--format=%P")
        );
        Assert.Equal("Hợp nhất topic\n\n#7 kept", await _environment.GitAsync(repository, "log", "-1", "--format=%B"));
        var messageFile = result.Run.Arguments[result.Run.Arguments.ToList().IndexOf("-F") + 1];
        var messageDirectory = Path.GetDirectoryName(messageFile)!;
        Assert.StartsWith("darkraise-merge-", Path.GetFileName(messageDirectory));
        Assert.NotEqual(
            Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
            Path.TrimEndingDirectorySeparator(messageDirectory)
        );
        Assert.False(File.Exists(messageFile), messageFile);
        Assert.False(Directory.Exists(messageDirectory), messageDirectory);
    }

    [Fact]
    public async Task Only_fast_forward_refuses_diverged_branches()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var result = await GitBranching.MergeAsync(
            _environment.Runner,
            layout,
            new MergeRequest("topic") { FastForward = MergeFastForward.Only }
        );

        Assert.Equal(GitErrorKind.NonFastForward, result.Error);
        Assert.Equal(commits["main 2"], await BranchingFixture.HeadAsync(_environment, repository));
    }

    [Fact]
    public async Task A_conflict_leaves_a_merge_in_progress()
    {
        var (repository, layout, commits) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var result = await GitBranching.MergeAsync(_environment.Runner, layout, new MergeRequest("topic"));

        Assert.Equal(GitErrorKind.Conflict, result.Error);
        var state = OperationStateReader.Read(layout);
        Assert.Equal(OperationKind.Merge, state.Kind);
        Assert.Equal(commits["topic 2"], state.StoppedAt);
    }

    [Fact]
    public async Task No_commit_with_never_fast_forward_stops_before_the_merge_commit()
    {
        var (repository, layout, commits) = await ArrangeAsync();

        var result = await GitBranching.MergeAsync(
            _environment.Runner,
            layout,
            new MergeRequest("topic") { FastForward = MergeFastForward.Never, NoCommit = true }
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(commits["topic 1"], await BranchingFixture.HeadAsync(_environment, repository));
        Assert.Equal(OperationKind.Merge, OperationStateReader.Read(layout).Kind);
        Assert.Equal("A  t.txt", await BranchingFixture.StatusAsync(_environment, repository));
    }

    [Fact]
    public async Task No_commit_still_fast_forwards_when_it_can()
    {
        var (repository, layout, commits) = await ArrangeAsync();

        var result = await GitBranching.MergeAsync(_environment.Runner, layout, new MergeRequest("topic") { NoCommit = true });

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(commits["topic 2"], await BranchingFixture.HeadAsync(_environment, repository));
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
    }

    [Fact]
    public async Task A_squash_stages_the_changes_without_a_merge_in_progress()
    {
        var (repository, layout, commits) = await ArrangeAsync();

        var result = await GitBranching.MergeAsync(_environment.Runner, layout, new MergeRequest("topic") { Squash = true });

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(commits["topic 1"], await BranchingFixture.HeadAsync(_environment, repository));
        Assert.Equal("A  t.txt", await BranchingFixture.StatusAsync(_environment, repository));
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
    }

    [Fact]
    public async Task A_squash_conflict_is_a_conflict_with_no_operation_to_continue()
    {
        var (repository, layout, _) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var result = await GitBranching.MergeAsync(_environment.Runner, layout, new MergeRequest("topic") { Squash = true });

        Assert.Equal(GitErrorKind.Conflict, result.Error);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
        Assert.Contains("UU f.txt", await BranchingFixture.StatusAsync(_environment, repository));
    }

    [Fact]
    public async Task Local_changes_an_unknown_source_and_squash_without_fast_forward_are_refused()
    {
        var (repository, layout, _) = await BranchingFixture.DivergedAsync(_environment);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await File.WriteAllTextAsync(Path.Combine(repository, "f.txt"), "dirty\n");

        var dirty = await GitBranching.MergeAsync(_environment.Runner, layout, new MergeRequest("topic"));
        var unknown = await GitBranching.MergeAsync(_environment.Runner, layout, new MergeRequest("no-such-branch"));
        var squashNoFastForward = await GitBranching.MergeAsync(
            _environment.Runner,
            layout,
            new MergeRequest("topic") { Squash = true, FastForward = MergeFastForward.Never }
        );

        Assert.Contains("Your local changes to the following files would be overwritten by merge", dirty.Run.StandardError);
        Assert.Contains("no-such-branch - not something we can merge", unknown.Run.StandardError);
        Assert.Contains("cannot be used together", squashNoFastForward.Run.StandardError);
        Assert.All(new[] { dirty, unknown, squashNoFastForward }, result => Assert.Equal(GitErrorKind.Unknown, result.Error));
    }

    [Fact]
    public async Task A_squash_with_a_message_is_rejected_before_git_runs()
    {
        var (_, layout, _) = await BranchingFixture.DivergedAsync(_environment);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitBranching.MergeAsync(_environment.Runner, layout, new MergeRequest("main") { Squash = true, Message = "m" })
        );
    }

    public void Dispose() => _environment.Dispose();
}
