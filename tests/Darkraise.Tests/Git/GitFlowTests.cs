using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Flow;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class GitFlowTests : IDisposable
{
    private static readonly FlowConfig Classic = new("main", "develop", "feature/", "release/", "hotfix/", "v");

    private readonly GitTestEnvironment _environment = new();

    // A repository with one commit on main and git-flow initialized; develop starts at main.
    private async Task<(string Repository, RepositoryLayout Layout)> InitAsync(FlowConfig? config = null)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "app.txt", "1.0\n", "initial");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        var init = await GitFlow.InitAsync(_environment.Runner, open.Layout, config ?? Classic);
        Assert.True(init.Success, init.Run.StandardError);
        return (repository, open.Layout);
    }

    private Task<string> GitAsync(string repository, params string[] arguments) => _environment.GitAsync(repository, arguments);

    private async Task<string[]> ParentsAsync(string repository, string revision) =>
        (await GitAsync(repository, "rev-list", "--no-walk", "--parents", revision)).Split(' ')[1..];

    private async Task<bool> BranchExistsAsync(string repository, string branch) =>
        (await GitAsync(repository, "branch", "--list", branch)).Length > 0;

    [Fact]
    public async Task Only_the_repositorys_own_config_counts_as_initialized()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "app.txt", "1.0\n", "initial");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        // The test environment's home is its own, so these global keys reach no other test.
        await GitAsync(repository, "config", "--global", "gitflow.branch.master", "main");
        await GitAsync(repository, "config", "--global", "gitflow.branch.develop", "develop");

        Assert.Null(await GitFlow.ReadConfigAsync(_environment.Runner, open.Layout));
        Assert.True((await GitFlow.InitAsync(_environment.Runner, open.Layout, Classic)).Success);
        Assert.Equal(Classic, await GitFlow.ReadConfigAsync(_environment.Runner, open.Layout));
    }

    [Fact]
    public async Task A_feature_with_several_commits_finishes_as_a_merge_commit_on_develop()
    {
        var (repository, layout) = await InitAsync();

        var started = await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Feature, "login");
        Assert.True(started.Success, started.Run.StandardError);
        Assert.Equal("feature/login", await GitAsync(repository, "branch", "--show-current"));
        await _environment.CommitFileAsync(repository, "login.txt", "1\n", "login one");
        var tip = await _environment.CommitFileAsync(repository, "login.txt", "2\n", "login two");

        var finished = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Feature, "login", false, "ignored");

        Assert.True(finished.Success, finished.Run.StandardError);
        Assert.Equal("develop", await GitAsync(repository, "branch", "--show-current"));
        var parents = await ParentsAsync(repository, "develop");
        Assert.Equal(2, parents.Length);
        Assert.Equal(tip, parents[1]);
        Assert.Equal(
            "Merge branch 'feature/login' into develop",
            await GitAsync(repository, "log", "-1", "--format=%s", "develop")
        );
        Assert.False(await BranchExistsAsync(repository, "feature/login"));
        Assert.Equal("", await GitAsync(repository, "tag", "--list"));
    }

    [Fact]
    public async Task A_single_commit_feature_fast_forwards_and_can_keep_its_branch()
    {
        var (repository, layout) = await InitAsync();
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Feature, "tiny")).Success);
        var tip = await _environment.CommitFileAsync(repository, "tiny.txt", "tiny\n", "tiny");

        var finished = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Feature, "tiny", true, null);

        Assert.True(finished.Success, finished.Run.StandardError);
        Assert.Equal(tip, await GitAsync(repository, "rev-parse", "develop"));
        Assert.True(await BranchExistsAsync(repository, "feature/tiny"));
    }

    [Fact]
    public async Task A_release_merges_into_main_and_develop_and_tags_main()
    {
        var (repository, layout) = await InitAsync();
        await GitAsync(repository, "switch", "-q", "develop");
        await _environment.CommitFileAsync(repository, "work.txt", "work\n", "develop work");

        var started = await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Release, "1.1");
        var second = await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Release, "1.2");
        Assert.True(started.Success, started.Run.StandardError);
        Assert.Equal("There is already a release branch 'release/1.1'; finish it first.", second.Run.StandardError);
        var bump = await _environment.CommitFileAsync(repository, "app.txt", "1.1\n", "bump to 1.1");

        var finished = await GitFlow.FinishAsync(
            _environment.Runner,
            layout,
            FlowBranchKind.Release,
            "1.1",
            false,
            "Release 1.1\n\nPhát hành"
        );

        Assert.True(finished.Success, finished.Run.StandardError);
        var mainParents = await ParentsAsync(repository, "main");
        Assert.Equal(2, mainParents.Length);
        Assert.Equal(bump, mainParents[1]);
        Assert.Equal("tag", await GitAsync(repository, "cat-file", "-t", "v1.1"));
        Assert.Equal(await GitAsync(repository, "rev-parse", "main"), await GitAsync(repository, "rev-parse", "v1.1^{commit}"));
        Assert.Equal("Release 1.1\n\nPhát hành", await GitAsync(repository, "tag", "-l", "--format=%(contents)", "v1.1"));
        var developParents = await ParentsAsync(repository, "develop");
        Assert.Equal((2, bump), (developParents.Length, developParents[1]));
        Assert.Equal("develop", await GitAsync(repository, "branch", "--show-current"));
        Assert.False(await BranchExistsAsync(repository, "release/1.1"));
    }

    [Fact]
    public async Task A_hotfix_starts_from_main_and_its_tag_message_defaults_to_the_tag_name()
    {
        var (repository, layout) = await InitAsync();
        await GitAsync(repository, "switch", "-q", "develop");
        var developWork = await _environment.CommitFileAsync(repository, "work.txt", "work\n", "develop work");

        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Hotfix, "1.0.1")).Success);
        Assert.Equal(await GitAsync(repository, "rev-parse", "main"), await GitAsync(repository, "rev-parse", "HEAD"));
        Assert.Contains(
            "already a hotfix branch",
            (await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Hotfix, "1.0.2")).Run.StandardError
        );
        var fix = await _environment.CommitFileAsync(repository, "app.txt", "1.0.1\n", "fix");

        var finished = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Hotfix, "1.0.1", false, null);

        Assert.True(finished.Success, finished.Run.StandardError);
        Assert.Equal("v1.0.1", await GitAsync(repository, "tag", "-l", "--format=%(contents)", "v1.0.1"));
        await GitAsync(repository, "merge-base", "--is-ancestor", fix, "main");
        await GitAsync(repository, "merge-base", "--is-ancestor", fix, "develop");
        await GitAsync(repository, "merge-base", "--is-ancestor", developWork, "develop");
        // develop's own work stays off main.
        var leaked = await _environment.Runner.RunAsync(new GitInvocation(repository, ["cat-file", "-e", "main:work.txt"]));
        Assert.NotEqual(0, leaked.ExitCode);
    }

    [Fact]
    public async Task Finishing_is_refused_with_local_changes_or_a_missing_branch()
    {
        var (repository, layout) = await InitAsync();
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Feature, "dirty")).Success);
        await _environment.CommitFileAsync(repository, "f.txt", "f\n", "feature");
        await File.WriteAllTextAsync(Path.Combine(repository, "app.txt"), "edited\n");

        var dirty = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Feature, "dirty", false, null);
        await GitAsync(repository, "checkout", "--", "app.txt");
        var missing = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Release, "9.9", false, null);

        Assert.Equal("Commit or stash your changes before finishing 'feature/dirty'.", dirty.Run.StandardError);
        Assert.Equal(GitErrorKind.Unknown, dirty.Error);
        Assert.Equal("feature/dirty", await GitAsync(repository, "branch", "--show-current"));
        Assert.Equal("The branch 'release/9.9' does not exist.", missing.Run.StandardError);
        Assert.Equal(GitErrorKind.Unknown, missing.Error);
    }

    [Fact]
    public async Task A_finish_stopped_by_a_conflict_completes_when_called_again()
    {
        var (repository, layout) = await InitAsync();
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Release, "2.0")).Success);
        await _environment.CommitFileAsync(repository, "notes.txt", "release notes\n", "release notes");
        await GitAsync(repository, "switch", "-q", "develop");
        await _environment.CommitFileAsync(repository, "notes.txt", "develop notes\n", "develop notes");
        await GitAsync(repository, "switch", "-q", "release/2.0");

        var stopped = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Release, "2.0", false, "Release 2.0");

        Assert.Equal(GitErrorKind.Conflict, stopped.Error);
        Assert.True(File.Exists(Path.Combine(layout.GitDir, "MERGE_HEAD")));
        Assert.Equal(
            "Merge branch 'release/2.0' into develop\n\n\n# Conflicts:\n#\tnotes.txt\n"u8.ToArray(),
            await File.ReadAllBytesAsync(Path.Combine(layout.GitDir, "MERGE_MSG"))
        );
        Assert.Equal("develop", await GitAsync(repository, "branch", "--show-current"));
        Assert.Equal("v2.0", await GitAsync(repository, "tag", "--list"));
        await File.WriteAllTextAsync(Path.Combine(repository, "notes.txt"), "merged notes\n");
        await GitAsync(repository, "add", "notes.txt");
        await GitAsync(repository, "commit", "-q", "--no-edit");

        var resumed = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Release, "2.0", false, "Release 2.0");

        Assert.True(resumed.Success, resumed.Run.StandardError);
        Assert.Equal("v2.0", await GitAsync(repository, "tag", "--list"));
        Assert.False(await BranchExistsAsync(repository, "release/2.0"));
        Assert.Equal("merged notes\n", await File.ReadAllTextAsync(Path.Combine(repository, "notes.txt")));
    }

    [Fact]
    public async Task A_tag_named_like_the_branch_does_not_replace_it_in_the_merges()
    {
        // The version tag prefix equals the release prefix, so the finish tags main "release/1.0" before it merges the
        // branch release/1.0 into develop; git resolves a bare "release/1.0" to the tag.
        var (repository, layout) = await InitAsync(Classic with { VersionTagPrefix = "release/" });
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Release, "1.0")).Success);
        var bump = await _environment.CommitFileAsync(repository, "app.txt", "1.0.0\n", "bump to 1.0.0");

        var finished = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Release, "1.0", false, null);

        Assert.True(finished.Success, finished.Run.StandardError);
        Assert.Equal(bump, (await ParentsAsync(repository, "main"))[1]);
        Assert.Equal(
            await GitAsync(repository, "rev-parse", "main"),
            await GitAsync(repository, "rev-parse", "refs/tags/release/1.0^{commit}")
        );
        var developParents = await ParentsAsync(repository, "develop");
        Assert.Equal((2, bump), (developParents.Length, developParents[1]));
        Assert.Equal("Merge branch 'release/1.0'", await GitAsync(repository, "log", "-1", "--format=%s", "main"));
        Assert.Equal(
            "Merge branch 'release/1.0' into develop",
            await GitAsync(repository, "log", "-1", "--format=%B", "develop")
        );
        Assert.False(await BranchExistsAsync(repository, "release/1.0"));
    }

    [Fact]
    public async Task A_version_tag_already_on_another_commit_stops_the_finish_before_any_change()
    {
        var (repository, layout) = await InitAsync();
        var mainTip = await GitAsync(repository, "rev-parse", "main");
        await GitAsync(repository, "tag", "v3.0");
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Release, "3.0")).Success);
        await _environment.CommitFileAsync(repository, "app.txt", "3.0\n", "bump to 3.0");

        var refused = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Release, "3.0", false, null);

        Assert.Equal("The tag 'v3.0' already exists on another commit.", refused.Run.StandardError);
        Assert.Equal(mainTip, await GitAsync(repository, "rev-parse", "main"));
        Assert.Equal("release/3.0", await GitAsync(repository, "branch", "--show-current"));
        Assert.True(await BranchExistsAsync(repository, "release/3.0"));
    }

    [Fact]
    public async Task Starting_without_git_flow_is_an_error()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitFlow.StartAsync(_environment.Runner, open.Layout, FlowBranchKind.Feature, "x")
        );
    }

    [Fact]
    public async Task A_develop_branch_checked_out_in_another_worktree_stops_the_finish_before_any_change()
    {
        var (repository, layout) = await InitAsync();
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Release, "9.0")).Success);
        await _environment.CommitFileAsync(repository, "app.txt", "9.0\n", "bump to 9.0");
        var sibling = Path.Combine(Path.GetDirectoryName(layout.WorkTree)!, "develop wt");
        await GitAsync(repository, "worktree", "add", "-q", sibling, "develop");
        var main = await GitAsync(repository, "rev-parse", "main");
        var develop = await GitAsync(repository, "rev-parse", "develop");

        // A release merges into main and tags it before it reaches develop; the refusal must come before both.
        var finished = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Release, "9.0", false, null);

        Assert.False(finished.Success);
        Assert.StartsWith("The branch 'develop' is checked out in the worktree at '", finished.Run.StandardError);
        Assert.Empty(finished.Run.Arguments);
        Assert.Equal(main, await GitAsync(repository, "rev-parse", "main"));
        Assert.Equal(develop, await GitAsync(repository, "rev-parse", "develop"));
        Assert.Equal("", await GitAsync(repository, "tag", "--list"));
        Assert.Equal("release/9.0", await GitAsync(repository, "branch", "--show-current"));
        Assert.True(await BranchExistsAsync(repository, "release/9.0"));
    }

    // A feature checked out in a sibling worktree, with the main worktree left on develop.
    private async Task<(string Repository, RepositoryLayout Layout)> FeatureCheckedOutElsewhereAsync()
    {
        var (repository, layout) = await InitAsync();
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Feature, "x")).Success);
        await _environment.CommitFileAsync(repository, "x.txt", "x\n", "x one");
        await _environment.CommitFileAsync(repository, "x.txt", "x2\n", "x two");
        await GitAsync(repository, "switch", "-q", "develop");
        await GitAsync(
            repository,
            "worktree",
            "add",
            "-q",
            Path.Combine(Path.GetDirectoryName(layout.WorkTree)!, "feature wt"),
            "feature/x"
        );
        return (repository, layout);
    }

    [Fact]
    public async Task A_finished_branch_checked_out_in_another_worktree_stops_the_finish_unless_it_is_kept()
    {
        var (repository, layout) = await FeatureCheckedOutElsewhereAsync();
        var develop = await GitAsync(repository, "rev-parse", "develop");

        var refused = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Feature, "x", false, null);

        Assert.False(refused.Success);
        Assert.StartsWith("The branch 'feature/x' is checked out in the worktree at '", refused.Run.StandardError);
        Assert.Empty(refused.Run.Arguments);
        Assert.Equal(develop, await GitAsync(repository, "rev-parse", "develop"));
        Assert.True(await BranchExistsAsync(repository, "feature/x"));

        var kept = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Feature, "x", true, null);

        Assert.True(kept.Success, kept.Run.StandardError);
        Assert.Equal(2, (await ParentsAsync(repository, "develop")).Length);
        Assert.True(await BranchExistsAsync(repository, "feature/x"));
    }

    [Fact]
    public async Task A_main_branch_checked_out_in_another_worktree_stops_a_release_finish_before_any_change()
    {
        var (repository, layout) = await InitAsync();
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Release, "9.0")).Success);
        await _environment.CommitFileAsync(repository, "app.txt", "9.0\n", "bump to 9.0");
        await GitAsync(
            repository,
            "worktree",
            "add",
            "-q",
            Path.Combine(Path.GetDirectoryName(layout.WorkTree)!, "main wt"),
            "main"
        );
        var develop = await GitAsync(repository, "rev-parse", "develop");

        var finished = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Release, "9.0", false, null);

        Assert.False(finished.Success);
        Assert.StartsWith("The branch 'main' is checked out in the worktree at '", finished.Run.StandardError);
        Assert.Empty(finished.Run.Arguments);
        Assert.Equal(develop, await GitAsync(repository, "rev-parse", "develop"));
        Assert.Equal("", await GitAsync(repository, "tag", "--list"));
        Assert.True(await BranchExistsAsync(repository, "release/9.0"));
    }

    [Fact]
    public async Task A_feature_whose_upstream_is_behind_is_still_deleted()
    {
        var (repository, layout) = await InitAsync();
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Feature, "tracked")).Success);
        await _environment.CommitFileAsync(repository, "tracked.txt", "1\n", "tracked one");
        await _environment.CommitFileAsync(repository, "tracked.txt", "2\n", "tracked two");
        await GitAsync(repository, "branch", "--set-upstream-to=main", "feature/tracked");

        var finished = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Feature, "tracked", false, null);

        Assert.True(finished.Success, finished.Run.StandardError);
        Assert.False(await BranchExistsAsync(repository, "feature/tracked"));
        Assert.Equal("develop", await GitAsync(repository, "branch", "--show-current"));
    }

    [Fact]
    public async Task A_release_finish_is_refused_while_a_worktree_is_stopped_mid_rebase_on_develop()
    {
        var (repository, layout) = await InitAsync();
        var started = await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Release, "1.1");
        Assert.True(started.Success, started.Run.StandardError);
        await _environment.CommitFileAsync(repository, "app.txt", "1.1\n", "bump");
        var linked = Path.Combine(_environment.Root, "linked");
        await GitAsync(repository, "worktree", "add", "-q", linked, "develop");
        await _environment.CommitFileAsync(linked, "side.txt", "one\n", "side one");
        await GitAsync(linked, "switch", "-c", "other", "HEAD~1");
        await _environment.CommitFileAsync(linked, "side.txt", "two\n", "side two");
        await GitAsync(linked, "switch", "develop");
        var rebase = await _environment.Runner.RunAsync(new GitInvocation(linked, ["rebase", "other"]) { IsRead = false });
        Assert.False(rebase.Success);
        var mainBefore = await GitAsync(repository, "rev-parse", "main");

        var finished = await GitFlow.FinishAsync(
            _environment.Runner,
            layout,
            FlowBranchKind.Release,
            "1.1",
            false,
            "Release 1.1"
        );

        Assert.False(finished.Success);
        Assert.StartsWith("The worktree at '", finished.Run.StandardError);
        Assert.EndsWith(
            "' is in the middle of a rebase of the branch 'develop'; finish or abort that rebase first.",
            finished.Run.StandardError
        );
        Assert.Equal(mainBefore, await GitAsync(repository, "rev-parse", "main"));
        Assert.Equal("", await GitAsync(repository, "tag", "-l", "v1.1"));
    }

    [Fact]
    public async Task A_release_finish_is_refused_while_a_worktree_is_bisecting_from_develop()
    {
        var (repository, layout) = await InitAsync();
        var started = await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Release, "1.1");
        Assert.True(started.Success, started.Run.StandardError);
        await _environment.CommitFileAsync(repository, "app.txt", "1.1\n", "bump");
        var linked = Path.Combine(_environment.Root, "linked");
        await GitAsync(repository, "worktree", "add", "-q", linked, "develop");
        await _environment.CommitFileAsync(linked, "side.txt", "one\n", "side one");
        await _environment.CommitFileAsync(linked, "side.txt", "two\n", "side two");
        await GitAsync(linked, "bisect", "start", "HEAD", "HEAD~2");
        var mainBefore = await GitAsync(repository, "rev-parse", "main");

        var finished = await GitFlow.FinishAsync(
            _environment.Runner,
            layout,
            FlowBranchKind.Release,
            "1.1",
            false,
            "Release 1.1"
        );

        Assert.False(finished.Success);
        Assert.StartsWith("The worktree at '", finished.Run.StandardError);
        Assert.EndsWith(
            "' is in the middle of a bisect started from the branch 'develop'; finish or abort that bisect first.",
            finished.Run.StandardError
        );
        Assert.Equal(mainBefore, await GitAsync(repository, "rev-parse", "main"));
    }

    [Fact]
    public async Task Finishing_again_while_the_merge_is_unresolved_is_refused_and_leaves_the_merge_in_place()
    {
        var (repository, layout) = await InitAsync();
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Release, "2.0")).Success);
        await _environment.CommitFileAsync(repository, "notes.txt", "release notes\n", "release notes");
        await GitAsync(repository, "switch", "-q", "develop");
        await _environment.CommitFileAsync(repository, "notes.txt", "develop notes\n", "develop notes");
        await GitAsync(repository, "switch", "-q", "release/2.0");
        var stopped = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Release, "2.0", false, "Release 2.0");
        Assert.Equal(GitErrorKind.Conflict, stopped.Error);
        var developBefore = await GitAsync(repository, "rev-parse", "develop");
        var conflicted = await File.ReadAllTextAsync(Path.Combine(repository, "notes.txt"));

        var again = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Release, "2.0", false, "Release 2.0");

        Assert.False(again.Success);
        Assert.Equal(GitErrorKind.Unknown, again.Error);
        Assert.Equal("Commit or stash your changes before finishing 'release/2.0'.", again.Run.StandardError);
        Assert.True(File.Exists(Path.Combine(layout.GitDir, "MERGE_HEAD")));
        Assert.Equal(developBefore, await GitAsync(repository, "rev-parse", "develop"));
        Assert.Equal(conflicted, await File.ReadAllTextAsync(Path.Combine(repository, "notes.txt")));
    }

    [Fact]
    public async Task A_hotfix_finish_that_keeps_its_branch_is_still_stopped_by_develop_checked_out_elsewhere()
    {
        var (repository, layout) = await InitAsync();
        Assert.True((await GitFlow.StartAsync(_environment.Runner, layout, FlowBranchKind.Hotfix, "1.0.1")).Success);
        await _environment.CommitFileAsync(repository, "app.txt", "1.0.1\n", "fix");
        await GitAsync(
            repository,
            "worktree",
            "add",
            "-q",
            Path.Combine(Path.GetDirectoryName(layout.WorkTree)!, "develop wt"),
            "develop"
        );
        var main = await GitAsync(repository, "rev-parse", "main");
        var develop = await GitAsync(repository, "rev-parse", "develop");

        var refused = await GitFlow.FinishAsync(_environment.Runner, layout, FlowBranchKind.Hotfix, "1.0.1", true, null);

        Assert.False(refused.Success);
        Assert.StartsWith("The branch 'develop' is checked out in the worktree at '", refused.Run.StandardError);
        Assert.Empty(refused.Run.Arguments);
        Assert.Equal(main, await GitAsync(repository, "rev-parse", "main"));
        Assert.Equal(develop, await GitAsync(repository, "rev-parse", "develop"));
        Assert.Equal("", await GitAsync(repository, "tag", "--list"));
        Assert.Equal("hotfix/1.0.1", await GitAsync(repository, "branch", "--show-current"));
        Assert.True(await BranchExistsAsync(repository, "hotfix/1.0.1"));
    }

    public void Dispose() => _environment.Dispose();
}
