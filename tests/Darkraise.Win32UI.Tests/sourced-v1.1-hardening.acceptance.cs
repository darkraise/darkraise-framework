using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Git.Execution;
using Darkraise.Win32UI.Git;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// Acceptance tests for the Win32UI statements of the Sourced v1.1 hardening spec (A9 launcher job membership,
/// A16 row #131). Expectations come from the spec text and the public surface only;
/// <c>InLaunchersScope</c> reads the internal <c>JobObject.Handle</c>, the one internal use.
/// </summary>
public sealed partial class SourcedV11HardeningAcceptance : IDisposable
{
    private static partial class Kernel32
    {
        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool IsProcessInJob(nint process, nint job, [MarshalAs(UnmanagedType.Bool)] out bool result);
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise-git-tests", Guid.NewGuid().ToString("N"));

    private static ProcessStartInfo Command(string fileName, params string[] arguments)
    {
        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        return info;
    }

    private static string System32(string file) => Path.Combine(Environment.SystemDirectory, file);

    private static bool InAnyJob(Process process)
    {
        Assert.True(Kernel32.IsProcessInJob(process.Handle, 0, out var inJob));
        return inJob;
    }

    // A process that exited at once cannot be proven contained by terminating its scope, so ask Windows whether the
    // exact job the launcher returned holds it; "in any job" is also true when the test host itself runs in one.
    private static bool InLaunchersScope(GitLaunchedProcess launched)
    {
        var job = Assert.IsType<JobObject>(launched.Scope);
        Assert.True(Kernel32.IsProcessInJob(launched.Process.Handle, job.Handle, out var inJob));
        return inJob;
    }

    private static void Release(GitLaunchedProcess launched)
    {
        launched.Scope.Terminate();
        launched.Process.WaitForExit(10_000);
        launched.StandardInput.Dispose();
        launched.StandardOutput.Dispose();
        launched.StandardError.Dispose();
        launched.Process.Dispose();
        launched.Scope.Dispose();
    }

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

    // A9 ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a9_a_launched_long_running_process_is_in_a_job_the_moment_launch_returns()
    {
        var launched = new WindowsJobContainment().Launch(Command(System32("ping.exe"), "-n", "60", "127.0.0.1"));

        Assert.NotNull(launched);
        try
        {
            Assert.False(launched.Process.HasExited);
            Assert.True(InAnyJob(launched.Process));
            Assert.True(InLaunchersScope(launched), "the process is not in the job the launcher returned");
        }
        finally
        {
            Release(launched);
        }
    }

    [Fact]
    public void a9_the_scope_returned_by_launch_is_the_job_the_process_is_in()
    {
        var launched = new WindowsJobContainment().Launch(Command(System32("ping.exe"), "-n", "60", "127.0.0.1"));

        Assert.NotNull(launched);
        try
        {
            Assert.False(launched.Process.HasExited);

            launched.Scope.Terminate();

            Assert.True(launched.Process.WaitForExit(10_000), "terminating the scope did not end the launched process");
        }
        finally
        {
            Release(launched);
        }
    }

    [Fact]
    public void a9_disposing_the_scope_returned_by_launch_ends_the_launched_process()
    {
        var launched = new WindowsJobContainment().Launch(Command(System32("ping.exe"), "-n", "60", "127.0.0.1"));

        Assert.NotNull(launched);
        try
        {
            Assert.False(launched.Process.HasExited);

            launched.Scope.Dispose();

            Assert.True(launched.Process.WaitForExit(10_000), "closing the scope did not end the launched process");
        }
        finally
        {
            Release(launched);
        }
    }

    [Fact]
    public void a9_many_back_to_back_launches_of_a_process_that_exits_at_once_are_each_in_a_job_when_launch_returns()
    {
        var containment = new WindowsJobContainment();
        for (var i = 0; i < 30; i++)
        {
            var launched = containment.Launch(Command(System32("cmd.exe"), "/c", "exit", "0"));

            Assert.NotNull(launched);
            try
            {
                Assert.True(InAnyJob(launched.Process), $"launch {i} returned a process outside every job");
                Assert.True(InLaunchersScope(launched), $"launch {i} returned a process outside its own scope's job");
            }
            finally
            {
                Release(launched);
            }
        }
    }

    // A16 / #131 -------------------------------------------------------------------------------------------------

    // sh backgrounds a long sleep that inherits git's stdout and stderr and exits, so git finishes at once while the
    // orphan holds both pipes open. The runner must come back within its timeout and keep git's own result.
    [Fact]
    public async Task a16_an_orphan_holding_gits_pipes_does_not_stall_the_runner_and_gits_result_stands()
    {
        var (runner, repository) = await NewRunnerAsync();
        var stopwatch = Stopwatch.StartNew();

        var result = await runner
            .RunAsync(
                new GitInvocation(repository, ["-c", "alias.orphan=!sleep 120 & echo ready", "orphan"])
                {
                    Timeout = TimeSpan.FromSeconds(5),
                }
            )
            .WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(result.Success, result.StandardError);
        Assert.Equal("ready", result.OutputText.Trim());
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(30), $"took {stopwatch.Elapsed}");
    }

    // Cancelling while git runs must take the sleeping grandchild with it: stdout and stderr then reach end of stream.
    [Fact]
    public async Task a16_cancelling_a_running_git_releases_the_pipes_a_grandchild_holds()
    {
        var (runner, repository) = await NewRunnerAsync();
        using var cancellation = new CancellationTokenSource();
        await using var process = runner.Start(
            new GitInvocation(repository, ["-c", "alias.slow=!sleep 120 & echo ready; wait", "slow"]),
            cancellation.Token
        );
        var output = new StreamReader(process.StandardOutput, Encoding.UTF8);
        Assert.Equal("ready", await output.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => process.Completion.WaitAsync(TimeSpan.FromSeconds(15)));
        var rest = await output.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(string.Empty, rest.Trim());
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
