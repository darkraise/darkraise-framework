using System.Text;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

// Produces each failure with the installed git, so a change in git's wording fails here, not in the app.
public sealed class GitErrorLiveTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<GitOperationResult> RunAsync(string directory, string[] arguments, string? input = null)
    {
        var run = await _environment.Runner.RunAsync(
            new GitInvocation(directory, arguments)
            {
                IsRead = false,
                StandardInput = input is null ? null : Encoding.UTF8.GetBytes(input),
            }
        );
        return GitOperationResult.From(run);
    }

    private async Task<string> RepositoryAsync(string name = "repo")
    {
        var repository = await _environment.InitRepositoryAsync(name);
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        return repository;
    }

    // origin has a commit the local clone lacks, and the clone has one origin lacks.
    private async Task<string> DivergedCloneAsync()
    {
        var remote = await _environment.InitRepositoryAsync("remote.git", "--bare");
        var seed = await RepositoryAsync("seed");
        await _environment.GitAsync(seed, "push", "-q", remote, "main");
        var local = Path.Combine(_environment.Root, "local");
        await _environment.GitAsync(_environment.Root, "clone", "-q", remote, local);
        await _environment.CommitFileAsync(seed, "other.txt", "other\n", "theirs");
        await _environment.GitAsync(seed, "push", "-q", remote, "main");
        await _environment.CommitFileAsync(local, "mine.txt", "mine\n", "mine");
        return local;
    }

    [Fact]
    public async Task A_held_index_lock()
    {
        var repository = await RepositoryAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "index.lock"), "");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "changed\n");

        var result = await RunAsync(repository, ["add", "a.txt"]);

        Assert.Equal(GitErrorKind.IndexLocked, result.Error);
        Assert.Equal(
            Path.GetFullPath(Path.Combine(repository, ".git", "index.lock")),
            Path.GetFullPath(GitErrorClassifier.LockPath(result.Run)!),
            StringComparer.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task A_merge_conflict()
    {
        var repository = await RepositoryAsync();
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "a.txt", "topic\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.CommitFileAsync(repository, "a.txt", "main\n", "main");

        var result = await RunAsync(repository, ["merge", "topic"]);

        Assert.Equal(GitErrorKind.Conflict, result.Error);
    }

    [Fact]
    public async Task A_rejected_push_and_a_refused_fast_forward()
    {
        var local = await DivergedCloneAsync();

        var push = await RunAsync(local, ["push", "origin", "main"]);
        var pull = await RunAsync(local, ["pull", "--ff-only", "origin", "main"]);

        Assert.Equal(GitErrorKind.NonFastForward, push.Error);
        Assert.Equal(GitErrorKind.NonFastForward, pull.Error);
    }

    [Fact]
    public async Task A_lease_on_stale_remote_information()
    {
        var local = await DivergedCloneAsync();
        await _environment.GitAsync(local, "fetch", "-q", "origin");
        var seed = Path.Combine(_environment.Root, "seed");
        await _environment.CommitFileAsync(seed, "other.txt", "other 2\n", "theirs again");
        await _environment.GitAsync(seed, "push", "-q", Path.Combine(_environment.Root, "remote.git"), "main");

        var result = await RunAsync(local, ["push", "--force-with-lease", "origin", "main"]);

        Assert.Equal(GitErrorKind.NonFastForward, result.Error);
    }

    [Fact]
    public async Task A_pre_commit_hook_that_fails_keeps_its_vietnamese_output()
    {
        var repository = await RepositoryAsync();
        GitTestEnvironment.WriteExecutableScript(
            Path.Combine(repository, ".git", "hooks", "pre-commit"),
            "#!/bin/sh\necho \"pre-commit: lỗi định dạng\" >&2\nexit 1\n"
        );
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "changed\n");
        await _environment.GitAsync(repository, "add", "a.txt");

        var result = await RunAsync(repository, ["commit", "-F", "-"], "blocked\n");

        Assert.Equal(GitErrorKind.HookFailed, result.Error);
        Assert.Contains("pre-commit: lỗi định dạng", result.Run.StandardError);
    }

    [Fact]
    public async Task A_signing_program_that_cannot_run()
    {
        var repository = await RepositoryAsync();

        var result = await RunAsync(
            repository,
            ["-c", "gpg.program=darkraise-no-such-gpg", "commit", "--allow-empty", "-S", "-F", "-"],
            "signed\n"
        );

        Assert.Equal(GitErrorKind.SigningFailed, result.Error);
    }

    [Fact]
    public async Task A_file_another_program_holds_open()
    {
        Assert.SkipUnless(
            OperatingSystem.IsWindows(),
            "Only Windows sharing modes stop git from replacing a file another program holds open."
        );
        var repository = await RepositoryAsync();
        var file = Path.Combine(repository, "a.txt");
        await File.WriteAllTextAsync(file, "changed\n");

        GitOperationResult result;
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            result = await RunAsync(repository, ["checkout", "--", "a.txt"]);

        Assert.Equal(GitErrorKind.FileLocked, result.Error);
    }

    [Fact]
    public async Task A_path_longer_than_windows_allows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "core.longpaths and the 260-character path limit exist only on Windows.");
        var repository = await RepositoryAsync();
        var longPath = $"{new string('d', 120)}/{new string('e', 120)}/{new string('f', 40)}.txt";
        var blob = (
            await _environment.Runner.RunAsync(
                new GitInvocation(repository, ["hash-object", "-w", "--stdin"])
                {
                    IsRead = false,
                    StandardInput = "x\n"u8.ToArray(),
                }
            )
        ).OutputText.Trim();
        await _environment.GitAsync(repository, "update-index", "--add", "--cacheinfo", $"100644,{blob},{longPath}");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "long path");

        var result = await RunAsync(repository, ["-c", "core.longpaths=false", "checkout", "--", "."]);

        Assert.Equal(GitErrorKind.FilenameTooLong, result.Error);
    }

    [Fact]
    public async Task A_remote_nobody_listens_on()
    {
        var repository = await RepositoryAsync();

        var result = await RunAsync(repository, ["ls-remote", "http://127.0.0.1:1/x.git"]);

        Assert.Equal(GitErrorKind.NetworkFailure, result.Error);
    }

    [Fact]
    public async Task A_commit_with_nothing_staged()
    {
        var repository = await RepositoryAsync();

        var result = await RunAsync(repository, ["commit", "-F", "-"], "empty\n");

        Assert.Equal(GitErrorKind.NothingToCommit, result.Error);
    }

    [Fact]
    public async Task A_failure_without_a_known_cause()
    {
        var repository = await RepositoryAsync();

        var result = await RunAsync(repository, ["ls-remote", Path.Combine(_environment.Root, "missing.git")]);

        Assert.Equal(GitErrorKind.Unknown, result.Error);
    }

    public void Dispose() => _environment.Dispose();
}
