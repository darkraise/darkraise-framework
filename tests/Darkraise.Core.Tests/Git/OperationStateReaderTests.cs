using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed class OperationStateReaderTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    // A command expected to stop on a conflict exits non-zero, so it bypasses GitAsync's exit check.
    private async Task ExpectStopAsync(string repository, params string[] arguments)
    {
        var result = await _environment.Runner.RunAsync(new GitInvocation(repository, arguments) { IsRead = false });
        Assert.NotEqual(0, result.ExitCode);
    }

    // main: base - main 1 - main 2 - main 3 (each rewrites f.txt);
    // topic: base - topic 1..3 (new files) - topic 4 (rewrites f.txt, conflicts) - topic 5.
    private async Task<(string Repository, Dictionary<string, string> Commits)> BuildDivergedAsync(string name = "repo")
    {
        var repository = await _environment.InitRepositoryAsync(name);
        var commits = new Dictionary<string, string>
        {
            ["base"] = await _environment.CommitFileAsync(repository, "f.txt", "base\n", "base"),
        };
        await _environment.GitAsync(repository, "branch", "topic");
        for (var i = 1; i <= 3; i++)
            commits[$"main {i}"] = await _environment.CommitFileAsync(repository, "f.txt", $"main {i}\n", $"main {i}");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        for (var i = 1; i <= 3; i++)
            commits[$"topic {i}"] = await _environment.CommitFileAsync(repository, $"t{i}.txt", $"topic {i}\n", $"topic {i}");
        commits["topic 4"] = await _environment.CommitFileAsync(repository, "f.txt", "topic conflict\n", "topic 4 conflicts");
        commits["topic 5"] = await _environment.CommitFileAsync(repository, "t5.txt", "after\n", "topic 5");
        return (repository, commits);
    }

    [Fact]
    public async Task A_clean_repository_has_no_operation()
    {
        var (repository, _) = await BuildDivergedAsync();

        Assert.Equal(
            new OperationState(OperationKind.None, null, null, null, null, null),
            OperationStateReader.Read(await LayoutAsync(repository))
        );
    }

    [Fact]
    public async Task A_stopped_rebase_reports_its_step_onto_and_branch()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await ExpectStopAsync(repository, "rebase", "main");

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.Rebase, 4, 5, commits["topic 4"], commits["main 3"], "topic"), state);
    }

    [Fact]
    public async Task An_apply_backend_rebase_reports_its_step()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await ExpectStopAsync(repository, "rebase", "--apply", "main");

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.Rebase, 4, 5, commits["topic 4"], commits["main 3"], "topic"), state);
    }

    [Fact]
    public async Task A_detached_rebase_has_no_branch_name()
    {
        var (repository, _) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "--detach", "topic");
        await ExpectStopAsync(repository, "rebase", "main");

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal((OperationKind.Rebase, (string?)null), (state.Kind, state.HeadName));
    }

    [Fact]
    public async Task A_merge_conflict_reports_the_merged_commit()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "merge", "topic");

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.Merge, null, null, commits["topic 5"], null, null), state);
    }

    [Fact]
    public async Task A_stopped_cherry_pick_sequence_reports_the_commit_being_applied()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "cherry-pick", commits["topic 1"], commits["topic 4"], commits["topic 5"]);

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.CherryPick, null, null, commits["topic 4"], null, null), state);
    }

    [Fact]
    public async Task A_cherry_pick_sequence_without_its_head_file_is_still_in_progress()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "cherry-pick", commits["topic 4"], commits["topic 5"]);
        await File.WriteAllTextAsync(Path.Combine(repository, "f.txt"), "resolved\n");
        await _environment.GitAsync(repository, "add", "f.txt");
        await _environment.GitAsync(repository, "commit", "-q", "--no-edit");

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.True(Directory.Exists(Path.Combine(repository, ".git", "sequencer")));
        Assert.Equal(new OperationState(OperationKind.CherryPick, null, null, null, null, null), state);
    }

    private async Task<RepositoryLayout> CleanLayoutAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "base\n", "base");
        return await LayoutAsync(repository);
    }

    [Fact]
    public async Task A_revert_sequence_without_its_head_file_is_still_in_progress()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "revert", "--no-edit", commits["main 2"], commits["main 3"]);
        await File.WriteAllTextAsync(Path.Combine(repository, "f.txt"), "resolved\n");
        await _environment.GitAsync(repository, "add", "f.txt");
        await _environment.GitAsync(repository, "commit", "-q", "--no-edit");
        var layout = await LayoutAsync(repository);

        var state = OperationStateReader.Read(layout);

        Assert.False(File.Exists(Path.Combine(layout.GitDir, "REVERT_HEAD")));
        Assert.True(File.Exists(Path.Combine(layout.GitDir, "sequencer", "todo")));
        Assert.Equal(new OperationState(OperationKind.Revert, null, null, null, null, null), state);
    }

    [Fact]
    public async Task A_bisect_log_without_a_start_file_is_still_a_bisect_with_no_branch()
    {
        var layout = await CleanLayoutAsync();
        await File.WriteAllTextAsync(Path.Combine(layout.GitDir, "BISECT_LOG"), "git bisect start\n");

        var state = OperationStateReader.Read(layout);

        Assert.Equal(new OperationState(OperationKind.Bisect, null, null, null, null, null), state);
    }

    [Fact]
    public async Task A_rebase_wins_over_a_merge_head_beside_it()
    {
        var layout = await CleanLayoutAsync();
        var rebaseMerge = Directory.CreateDirectory(Path.Combine(layout.GitDir, "rebase-merge")).FullName;
        await File.WriteAllTextAsync(Path.Combine(rebaseMerge, "msgnum"), "2\n");
        await File.WriteAllTextAsync(Path.Combine(layout.GitDir, "MERGE_HEAD"), new string('a', 40) + "\n");

        var state = OperationStateReader.Read(layout);

        Assert.Equal(new OperationState(OperationKind.Rebase, 2, null, null, null, null), state);
    }

    [Fact]
    public async Task An_empty_rebase_merge_directory_is_a_rebase_with_no_details()
    {
        var layout = await CleanLayoutAsync();
        Directory.CreateDirectory(Path.Combine(layout.GitDir, "rebase-merge"));

        var state = OperationStateReader.Read(layout);

        Assert.Equal(new OperationState(OperationKind.Rebase, null, null, null, null, null), state);
    }

    [Fact]
    public async Task A_revert_conflict_reports_the_reverted_commit()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, "revert", "--no-edit", commits["main 2"]);

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.Revert, null, null, commits["main 2"], null, null), state);
    }

    [Fact]
    public async Task A_bisect_session_is_reported_with_its_starting_branch()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "bisect", "start");
        await _environment.GitAsync(repository, "bisect", "bad");
        await _environment.GitAsync(repository, "bisect", "good", commits["base"]);

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.Bisect, null, null, null, null, "main"), state);
    }

    [Fact]
    public async Task A_bisect_started_from_a_detached_head_has_no_branch_name()
    {
        var (repository, commits) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "--detach", "main");
        await _environment.GitAsync(repository, "bisect", "start");
        await _environment.GitAsync(repository, "bisect", "bad");
        await _environment.GitAsync(repository, "bisect", "good", commits["base"]);

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal(new OperationState(OperationKind.Bisect, null, null, null, null, null), state);
    }

    [Fact]
    public async Task A_git_am_session_is_not_a_rebase()
    {
        var (repository, commits) = await BuildDivergedAsync();
        var patches = _environment.CreateDirectory("patches");
        await _environment.GitAsync(repository, "format-patch", "-q", "-1", commits["topic 4"], "-o", patches);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await ExpectStopAsync(repository, ["am", .. Directory.GetFiles(patches)]);

        var state = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.True(File.Exists(Path.Combine(repository, ".git", "rebase-apply", "applying")));
        Assert.Equal(OperationKind.None, state.Kind);
    }

    [Fact]
    public async Task Each_worktree_reports_only_its_own_operation()
    {
        var (repository, _) = await BuildDivergedAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        var linked = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", linked, "topic");
        await ExpectStopAsync(linked, "rebase", "main");

        var inLinked = OperationStateReader.Read(await LayoutAsync(linked));
        var inMain = OperationStateReader.Read(await LayoutAsync(repository));

        Assert.Equal((OperationKind.Rebase, 4, 5), (inLinked.Kind, inLinked.Step, inLinked.Total));
        Assert.Equal(OperationKind.None, inMain.Kind);
    }

    public void Dispose() => _environment.Dispose();
}
