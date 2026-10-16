using System.Diagnostics;
using Darkraise.Win32UI.Git;

namespace Darkraise.Win32UI.Tests.Git;

public sealed class WindowsJobContainmentTests
{
    private static Process StartCommand(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        startInfo.ArgumentList.Add("/c");
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        return Process.Start(startInfo)!;
    }

    private static Process StartLongCommand() => StartCommand("ping", "-n", "30", "127.0.0.1");

    private static void KillIfRunning(Process process)
    {
        if (!process.HasExited)
            process.Kill(entireProcessTree: true);
    }

    [Fact]
    public void Terminate_ends_the_contained_process()
    {
        using var process = StartLongCommand();
        try
        {
            using var scope = new WindowsJobContainment().Contain(process);

            scope.Terminate();

            Assert.True(process.WaitForExit(5000));
        }
        finally
        {
            KillIfRunning(process);
        }
    }

    [Fact]
    public void Disposing_the_scope_kills_processes_still_in_it()
    {
        using var process = StartLongCommand();
        try
        {
            var scope = new WindowsJobContainment().Contain(process);

            scope.Dispose();

            Assert.True(process.WaitForExit(5000));
        }
        finally
        {
            KillIfRunning(process);
        }
    }

    [Fact]
    public void Terminate_after_dispose_does_nothing()
    {
        using var process = StartLongCommand();
        try
        {
            var scope = new WindowsJobContainment().Contain(process);
            scope.Dispose();

            var error = Record.Exception(scope.Terminate);

            Assert.Null(error);
        }
        finally
        {
            KillIfRunning(process);
        }
    }

    [Fact]
    public void A_process_that_already_exited_is_accepted()
    {
        using var process = StartCommand("exit", "0");
        Assert.True(process.WaitForExit(5000));

        var error = Record.Exception(() =>
        {
            using var scope = new WindowsJobContainment().Contain(process);
            scope.Terminate();
        });

        Assert.Null(error);
    }
}
