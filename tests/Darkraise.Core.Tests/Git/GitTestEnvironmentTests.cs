using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitTestEnvironmentTests
{
    [Fact]
    public void Runners_use_the_shared_scheduler_unless_told_otherwise_and_the_environment_has_its_own()
    {
        Assert.Same(GitProcessScheduler.Shared, new GitRunnerOptions().Scheduler);
        Assert.Null(new GitRunnerOptions { Scheduler = null }.Scheduler);
        using var first = new GitTestEnvironment();
        using var second = new GitTestEnvironment();

        var scheduler = first.Runner.Options.Scheduler;

        Assert.NotNull(scheduler);
        Assert.NotSame(GitProcessScheduler.Shared, scheduler);
        Assert.Equal((8, 4), (scheduler.GlobalLimit, scheduler.RepositoryLimit));
        Assert.NotSame(scheduler, second.Runner.Options.Scheduler);
    }

    [Fact]
    public async Task CommitFileAsync_returns_the_new_head_with_the_isolated_identity()
    {
        using var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");

        var sha = await environment.CommitFileAsync(repository, "docs/readme.md", "hello", "first");

        Assert.Matches("^[0-9a-f]{40}$", sha);
        Assert.Equal("Darkraise Test", await environment.GitAsync(repository, "log", "-1", "--format=%an"));
        Assert.Equal("main", await environment.GitAsync(repository, "branch", "--show-current"));
    }

    [Fact]
    public async Task A_repository_path_is_the_one_git_reports()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "git reports Windows paths with forward slashes.");
        using var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");

        Assert.Equal(repository, await environment.GitAsync(repository, "rev-parse", "--show-toplevel"));
    }

    [Fact]
    public async Task GitAsync_throws_with_the_error_text()
    {
        using var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            environment.GitAsync(repository, "rev-parse", "--verify", "no-such-ref")
        );

        Assert.Contains("fatal: Needed a single revision", error.Message);
    }

    [Fact]
    public async Task The_owner_global_config_is_not_read()
    {
        using var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");

        var result = await environment.Runner.RunAsync(
            new GitInvocation(repository, ["config", "--global", "--get", "user.name"])
        );

        Assert.Equal(1, result.ExitCode);
    }

    [Fact]
    public async Task WriteExecutableScript_writes_a_hook_git_runs()
    {
        using var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");
        var marker = Path.Combine(environment.Root, "hook-ran");
        // CRLF on purpose: the helper must write LF, or sh looks for an interpreter named "sh\r".
        GitTestEnvironment.WriteExecutableScript(
            Path.Combine(repository, ".git", "hooks", "pre-commit"),
            $"#!/bin/sh\r\necho ran > '{marker.Replace('\\', '/')}'\r\n"
        );

        await environment.CommitFileAsync(repository, "a.txt", "a", "first");

        Assert.True(File.Exists(marker), "git did not run the pre-commit hook");
    }

    [Fact]
    public async Task Dispose_removes_the_root_including_read_only_objects()
    {
        var environment = new GitTestEnvironment();
        var repository = await environment.InitRepositoryAsync("repo");
        await environment.CommitFileAsync(repository, "a.txt", "a", "first");

        environment.Dispose();

        Assert.False(Directory.Exists(environment.Root));
    }

    [Fact]
    public void Clearing_attributes_clears_existing_files_and_skips_one_that_has_gone()
    {
        using var environment = new GitTestEnvironment();
        var kept = Path.Combine(environment.Root, "kept.txt");
        File.WriteAllText(kept, "x");
        File.SetAttributes(kept, FileAttributes.ReadOnly);
        var missing = Path.Combine(environment.Root, "gone", "gone.sock");

        GitTestEnvironment.ClearAttributes([missing, kept]);

        Assert.Equal(FileAttributes.Normal, File.GetAttributes(kept));
    }

    [Fact]
    public void Deleting_a_directory_retries_until_a_held_file_is_released()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to delete a file that is open.");
        using var environment = new GitTestEnvironment();
        var directory = Path.Combine(environment.Root, "held");
        Directory.CreateDirectory(directory);
        using var held = new FileStream(Path.Combine(directory, "held.txt"), FileMode.Create, FileAccess.Write, FileShare.None);
        var failedAttempts = 0;

        GitTestEnvironment.DeleteDirectory(
            directory,
            afterFailedAttempt: () =>
            {
                failedAttempts++;
                held.Dispose();
            }
        );

        Assert.True(failedAttempts >= 1, "The first attempt deleted a directory holding an open file.");
        Assert.False(Directory.Exists(directory));
    }
}
