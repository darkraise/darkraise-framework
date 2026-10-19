using System.Diagnostics;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Win32UI.Git;

namespace Darkraise.Win32UI.Tests.Git;

public sealed class WindowsJobRunnerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task A_runner_with_the_job_containment_kills_the_tree_on_cancel()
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

    public void Dispose()
    {
        if (!Directory.Exists(_root))
            return;
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }
}
