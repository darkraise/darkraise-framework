using System.Text;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

// Every text below was printed by git 2.53.0.windows.2 under LC_ALL=C.UTF-8 (probes, 2026-10-06).
public sealed class GitErrorClassifierTests
{
    private static GitRunResult Run(string command, int exitCode, string standardOutput, string standardError) =>
        new(
            ["--no-pager", "-c", "core.quotepath=off", command],
            exitCode,
            Encoding.UTF8.GetBytes(standardOutput),
            standardError,
            TimeSpan.Zero
        );

    public static TheoryData<string, int, string, string, GitErrorKind> RecordedFailures =>
        new()
        {
            {
                "status",
                128,
                "",
                "fatal: detected dubious ownership in repository at 'C:/work/repo'\nTo add an exception for this directory, call:\n\n\tgit config --global --add safe.directory C:/work/repo\n",
                GitErrorKind.DubiousOwnership
            },
            {
                "commit",
                128,
                "",
                "fatal: Unable to create 'C:/work/repo/.git/index.lock': File exists.\n\nAnother git process seems to be running in this repository, e.g.\nan editor opened by 'git commit'. Please make sure all processes\nare terminated then try again. If it still fails, a git process\nmay have crashed in this repository earlier:\nremove the file manually to continue.\n",
                GitErrorKind.IndexLocked
            },
            {
                "fetch",
                128,
                "",
                "fatal: could not read Username for 'http://127.0.0.1:18751': terminal prompts disabled\n",
                GitErrorKind.AuthenticationFailed
            },
            {
                "fetch",
                128,
                "",
                "fatal: Authentication failed for 'http://127.0.0.1:18751/repo.git/'\n",
                GitErrorKind.AuthenticationFailed
            },
            {
                "fetch",
                128,
                "",
                "fatal: unable to access 'http://127.0.0.1:1/x.git/': Failed to connect to 127.0.0.1 port 1 after 2022 ms: Could not connect to server\n",
                GitErrorKind.NetworkFailure
            },
            {
                "fetch",
                128,
                "",
                "fatal: unable to access 'https://nonexistent.invalid/x.git/': Could not resolve host: nonexistent.invalid\n",
                GitErrorKind.NetworkFailure
            },
            {
                "commit",
                128,
                "",
                "error: cannot spawn bogus-gpg-xyz: No such file or directory\nerror: gpg failed to sign the data:\n(no gpg output)\nfatal: failed to write commit object\n",
                GitErrorKind.SigningFailed
            },
            {
                "commit",
                128,
                "",
                "error: Couldn't load public key C:/keys/nokey: No such file or directory?\n\nfatal: failed to write commit object\n",
                GitErrorKind.SigningFailed
            },
            {
                "checkout",
                128,
                "",
                "fatal: cannot create directory at 'dddddddddddddddddddddddddddddddddddddddd': Filename too long\n",
                GitErrorKind.FilenameTooLong
            },
            { "checkout", 255, "", "error: unable to unlink old 'a.txt': Invalid argument\n", GitErrorKind.FileLocked },
            { "rm", 128, "", "fatal: git rm: 'a.txt': Invalid argument\n", GitErrorKind.FileLocked },
            {
                "stash",
                1,
                "",
                "error: open(\"a.txt\"): Permission denied\nfatal: Unable to process path a.txt\nCannot save the current worktree state\n",
                GitErrorKind.FileLocked
            },
            {
                "merge",
                1,
                "Auto-merging a.txt\nCONFLICT (content): Merge conflict in a.txt\nAutomatic merge failed; fix conflicts and then commit the result.\n",
                "",
                GitErrorKind.Conflict
            },
            {
                "rebase",
                1,
                "Auto-merging a.txt\nCONFLICT (content): Merge conflict in a.txt\n",
                "Rebasing (1/1)error: could not apply 5c5d181... m\nhint: Resolve all conflicts manually, mark them as resolved with\nhint: \"git add/rm <conflicted_files>\", then run \"git rebase --continue\".\nCould not apply 5c5d181... # m\n",
                GitErrorKind.Conflict
            },
            {
                "push",
                1,
                "",
                "To ../e1r.git\n ! [rejected]        main -> main (fetch first)\nerror: failed to push some refs to '../e1r.git'\nhint: Updates were rejected because the remote contains work that you do not\nhint: have locally. This is usually caused by another repository pushing to\nhint: the same ref. If you want to integrate the remote changes, use\nhint: 'git pull' before pushing again.\n",
                GitErrorKind.NonFastForward
            },
            {
                "push",
                1,
                "",
                "To ../e1r.git\n ! [rejected]        main -> main (stale info)\nerror: failed to push some refs to '../e1r.git'\n",
                GitErrorKind.NonFastForward
            },
            {
                "push",
                1,
                "",
                "To ../fi.git\n ! [rejected]        main -> main (remote ref updated since checkout)\nerror: failed to push some refs to '../fi.git'\n",
                GitErrorKind.NonFastForward
            },
            {
                "pull",
                128,
                "",
                "From ../e1r\n * branch            main       -> FETCH_HEAD\nhint: Diverging branches can't be fast-forwarded, you need to either:\nhint:\nhint: \tgit merge --no-ff\nhint:\nhint: or:\nhint:\nhint: \tgit rebase\nfatal: Not possible to fast-forward, aborting.\n",
                GitErrorKind.NonFastForward
            },
            { "commit", 1, "On branch main\nnothing to commit, working tree clean\n", "", GitErrorKind.NothingToCommit },
            {
                "commit",
                1,
                "On branch main\nUntracked files:\n  (use \"git add <file>...\" to include in what will be committed)\n\tm.txt\n\nnothing added to commit but untracked files present (use \"git add\" to track)\n",
                "",
                GitErrorKind.NothingToCommit
            },
            { "commit", 1, "", "pre-commit: lỗi định dạng (Vietnamese)\non stdout\n", GitErrorKind.HookFailed },
            { "commit", 1, "", "commit-msg: subject must be conventional\n", GitErrorKind.HookFailed },
            {
                "push",
                1,
                "",
                "pre-push: tests failed\nerror: failed to push some refs to '../e3r.git'\n",
                GitErrorKind.HookFailed
            },
            {
                "push",
                1,
                "",
                "remote: remote says no        \nTo ../e3r.git\n ! [remote rejected] main -> main (pre-receive hook declined)\nerror: failed to push some refs to '../e3r.git'\n",
                GitErrorKind.HookFailed
            },
            { "commit", 1, "", "Aborting commit due to empty commit message.\n", GitErrorKind.Unknown },
            {
                "fetch",
                128,
                "",
                "fatal: 'C:/work/nope.git' does not appear to be a git repository\nfatal: Could not read from remote repository.\n\nPlease make sure you have the correct access rights\nand the repository exists.\n",
                GitErrorKind.Unknown
            },
            // Not from the probes: OpenSSH's own password-failure texts, and a remote message that only shares wording.
            { "push", 128, "", "user@host: Permission denied (password).", GitErrorKind.AuthenticationFailed },
            { "push", 128, "", "Permission denied, please try again.", GitErrorKind.AuthenticationFailed },
            { "push", 1, "", "remote: Service busy, please try again later", GitErrorKind.Unknown },
        };

    [Theory]
    [MemberData(nameof(RecordedFailures))]
    public void Recorded_git_failures_are_classified(
        string command,
        int exitCode,
        string standardOutput,
        string standardError,
        GitErrorKind expected
    )
    {
        Assert.Equal(expected, GitErrorClassifier.Classify(Run(command, exitCode, standardOutput, standardError)));
    }

    [Fact]
    public void A_successful_run_is_not_an_error_whatever_it_printed()
    {
        var result = GitOperationResult.From(Run("merge", 0, "CONFLICT (content): looks scary", "fatal: also scary"));

        Assert.Equal(GitErrorKind.None, result.Error);
        Assert.True(result.Success);
    }

    [Fact]
    public void From_keeps_the_run_and_its_classification()
    {
        var run = Run("commit", 1, "nothing to commit, working tree clean\n", "");

        var result = GitOperationResult.From(run);

        Assert.Same(run, result.Run);
        Assert.Equal(GitErrorKind.NothingToCommit, result.Error);
        Assert.False(result.Success);
    }

    [Theory]
    [InlineData(
        "fatal: Unable to create 'C:/work/repo/.git/index.lock': File exists.\n\nAnother git process seems to be running",
        "C:/work/repo/.git/index.lock"
    )]
    [InlineData(
        "error: cannot lock ref 'refs/heads/main': Unable to create 'C:/work/repo/.git/refs/heads/main.lock': File exists.\n",
        "C:/work/repo/.git/refs/heads/main.lock"
    )]
    [InlineData("fatal: Authentication failed for 'https://example.com/'\n", null)]
    public void The_lock_path_is_read_from_the_error(string standardError, string? expected)
    {
        Assert.Equal(expected, GitErrorClassifier.LockPath(Run("commit", 128, "", standardError)));
    }

    [Theory]
    [InlineData(new[] { "--no-pager", "-c", "a=b", "-C", "dir", "commit", "-F", "-" }, "commit")]
    [InlineData(new[] { "--no-pager", "--literal-pathspecs", "push", "origin" }, "push")]
    [InlineData(new[] { "--no-pager", "-c", "a=b" }, null)]
    public void The_subcommand_follows_gits_own_options(string[] arguments, string? expected)
    {
        Assert.Equal(expected, GitErrorClassifier.Subcommand(arguments));
    }
}
