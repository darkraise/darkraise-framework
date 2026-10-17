using System.Diagnostics;
using Darkraise.Win32UI.Automation.Process;
using SysProcess = global::System.Diagnostics.Process;

namespace Darkraise.Win32UI.Tests.Automation.Processes;

public class JobObjectTests
{
    static SysProcess StartPing() =>
        SysProcess.Start(
            new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"), "-n 30 127.0.0.1")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            }
        ) ?? throw new InvalidOperationException("ping did not start");

    static void Kill(SysProcess process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            process.WaitForExit(5000);
        }
        catch (InvalidOperationException) { }
        process.Dispose();
    }

    [Fact]
    public void Dispose_KillsEveryAssignedProcess()
    {
        var ping = StartPing();
        try
        {
            var job = new JobObject();
            job.Assign(ping);
            Assert.True(job.Contains(ping));
            job.Dispose();
            Assert.True(ping.WaitForExit(5000), "the assigned process outlived its job");
        }
        finally
        {
            Kill(ping);
        }
    }

    [Fact]
    public void Contains_IsFalseForAProcessOutsideTheJob()
    {
        var ping = StartPing();
        try
        {
            using var job = new JobObject();
            Assert.False(job.Contains(ping));
        }
        finally
        {
            Kill(ping);
        }
    }

    [Fact]
    public void AfterDispose_UseThrowsAndDisposeIsIdempotent()
    {
        var ping = StartPing();
        try
        {
            var job = new JobObject();
            job.Dispose();
            job.Dispose();
            Assert.Throws<ObjectDisposedException>(() => job.Assign(ping));
            Assert.Throws<ObjectDisposedException>(() => job.Contains(ping));
            Assert.False(ping.HasExited);
        }
        finally
        {
            Kill(ping);
        }
    }
}
