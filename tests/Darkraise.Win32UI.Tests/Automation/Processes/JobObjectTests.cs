using System.Diagnostics;
using Darkraise.Win32UI.Automation.Process;
using SysProcess = global::System.Diagnostics.Process;

namespace Darkraise.Win32UI.Tests.Automation.Processes;

public class JobObjectTests
{
    const uint KillOnJobClose = 0x2000;
    const uint BreakawayOk = 0x0800;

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
            Assert.Throws<ObjectDisposedException>(() => job.Terminate(1));
            Assert.False(ping.HasExited);
        }
        finally
        {
            Kill(ping);
        }
    }

    [Fact]
    public void ParameterlessConstructor_OnlyKillsOnClose()
    {
        using var job = new JobObject();
        Assert.Equal(KillOnJobClose, job.QueryLimitFlagsForTest());
    }

    [Theory]
    [InlineData(false, KillOnJobClose)]
    [InlineData(true, KillOnJobClose | BreakawayOk)]
    public void AllowBreakaway_AddsTheBreakawayLimit(bool allowBreakaway, uint expected)
    {
        using var job = new JobObject(allowBreakaway);
        Assert.Equal(expected, job.QueryLimitFlagsForTest());
    }

    [Fact]
    public void Terminate_EndsEveryProcessWithTheExitCode()
    {
        var ping = StartPing();
        try
        {
            using var job = new JobObject(allowBreakaway: true);
            job.Assign(ping);
            job.Terminate(7);
            Assert.True(ping.WaitForExit(5000), "the process outlived Terminate");
            Assert.Equal(7, ping.ExitCode);
        }
        finally
        {
            Kill(ping);
        }
    }

    [Fact]
    public void Terminate_WithNoProcessLeft_DoesNotThrow()
    {
        using var job = new JobObject(allowBreakaway: true);
        var error = Record.Exception(() =>
        {
            job.Terminate(1);
            job.Terminate(1);
        });
        Assert.Null(error);
    }
}
