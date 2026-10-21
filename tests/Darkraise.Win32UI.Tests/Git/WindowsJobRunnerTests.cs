using System.Diagnostics;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Win32UI.Git;

namespace Darkraise.Win32UI.Tests.Git;

public sealed class WindowsJobRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));

    private async Task<(GitRunner Runner, string Repository)> NewRunnerAsync()
    {
        var home = Path.Combine(_root, "home");
        var repository = Path.Combine(_root, "repo");
        Directory.CreateDirectory(home);
        Directory.CreateDirectory(repository);
        File.WriteAllText(Path.Combine(home, ".gitconfig"), string.Empty);
        var git =
            await GitExecutable.ResolveAsync()
            ?? throw new InvalidOperationException("git 2.43.1+ is required to run these tests.");
        var runner = new GitRunner(
            git,
            new GitRunnerOptions { Isolation = new GitIsolation(home), Containment = new WindowsJobContainment() }
        );
        var init = await runner.RunAsync(new GitInvocation(repository, ["init", "-q"]) { IsRead = false });
        Assert.True(init.Success, init.StandardError);
        return (runner, repository);
    }

    [Fact]
    public async Task A_runner_with_the_job_containment_kills_the_tree_on_cancel()
    {
        var (runner, repository) = await NewRunnerAsync();
        using var cancellation = new CancellationTokenSource();
        await using var process = runner.Start(
            new GitInvocation(repository, ["-c", "alias.slow=!sleep 30 & echo ready; wait", "slow"]),
            cancellation.Token
        );
        var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);
        Assert.Equal("ready", await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
        var stopwatch = Stopwatch.StartNew();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.Completion.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    // sh backgrounds a 120-second sleep that inherits stdout and stderr and exits, so git exits 0 within moments while
    // the orphan holds both pipes. The 10-second timeout fires long after git is gone: it must still release the pipes,
    // and git's own result must stand.
    [Fact]
    public async Task A_timeout_after_git_exits_releases_the_pipes_an_orphan_holds_and_keeps_gits_result()
    {
        var (runner, repository) = await NewRunnerAsync();
        var stopwatch = Stopwatch.StartNew();

        var result = await runner
            .RunAsync(
                new GitInvocation(repository, ["-c", "alias.orphan=!sleep 120 & echo ready", "orphan"])
                {
                    Timeout = TimeSpan.FromSeconds(10),
                }
            )
            .WaitAsync(TimeSpan.FromSeconds(90));

        Assert.True(result.Success, result.StandardError);
        Assert.Equal("ready", result.OutputText.Trim());
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(60), $"took {stopwatch.Elapsed}");
    }

    public void Dispose()
    {
        if (!Directory.Exists(_root))
            return;
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }
}
