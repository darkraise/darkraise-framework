using System.Diagnostics;
using System.Globalization;
using Darkraise.Win32UI.Diagnostics;
using Xunit;

namespace Darkraise.Win32UI.Tests.Diagnostics;

public sealed class CrashDumpTests
{
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(10);

    private static void AssertIsMinidump(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 32, "A real minidump has header + directory + stream data.");
        Assert.Equal(0x504D444Du, BitConverter.ToUInt32(bytes, 0)); // MINIDUMP_HEADER.Signature
    }

    // cmd /c pause blocks on stdin, so the child stays alive and idle until the test kills it. A
    // separate live process is the only safe dump target: dumping the caller's own process wedges it.
    private static Process StartIdleChild()
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            Arguments = "/c pause",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        Process child = Process.Start(psi)!;
        WaitUntilReady(child);
        return child;
    }

    // MiniDumpWriteDump fails with ERROR_PARTIAL_COPY against a process that has not finished loading,
    // and under full-suite CPU contention a just-started child can still be in the loader. `pause`
    // prints its prompt only once the child is up, so the first byte of its output is a readiness
    // signal. The timeout FAILS rather than proceeding: carrying on would restore the intermittent dump
    // failure while every test still reported green.
    private static void WaitUntilReady(Process child)
    {
        Task<int> firstByte = child.StandardOutput.ReadAsync(new char[1], 0, 1);
        if (firstByte.Wait(ReadyTimeout))
            return;

        // The abandoned read outlives StopChild's Dispose() and then faults against the disposed stream;
        // observe it so it cannot resurface as an unobserved task exception in some unrelated later test.
        _ = firstByte.ContinueWith(
            t => _ = t.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

        StopChild(child);
        Assert.Fail(
            $"The idle child produced no output within {ReadyTimeout.TotalSeconds:F0}s, so it could not "
                + "be confirmed to have finished loading."
        );
    }

    private static void StopChild(Process child)
    {
        if (!child.HasExited)
            child.Kill(entireProcessTree: true);
        child.WaitForExit();
        child.Dispose();
    }

    private static string TempDump(string prefix) => Path.Combine(Path.GetTempPath(), $"{prefix}_{Guid.NewGuid():N}.dmp");

    [Fact]
    public void WriteFor_AnotherLiveProcess_ProducesARealMinidump()
    {
        var path = TempDump("other");
        Process child = StartIdleChild();
        try
        {
            bool ok = CrashDump.TryWriteFor(child.Id, path, DumpKind.Normal, out int lastError);
            Assert.True(ok, $"MiniDumpWriteDump failed for pid {child.Id} with Win32 error {lastError}");
            AssertIsMinidump(path);
        }
        finally
        {
            StopChild(child);
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void WriteFor_AnExitedProcess_FailsAndLeavesNoPhantomFile()
    {
        var path = TempDump("dead");
        Process child = StartIdleChild();
        int pid = child.Id;
        StopChild(child);

        Assert.False(CrashDump.WriteFor(pid, path));
        Assert.False(File.Exists(path));
    }

    // MiniDumpWriteDump against the caller's OWN process can wedge it with every thread suspended. If an
    // in-process fallback is ever reintroduced, a helper path that cannot exist would still produce a dump.
    [Fact]
    public void WriteSelf_WithAnAbsentHelper_FailsRatherThanDumpingInProcess()
    {
        var path = TempDump("self");
        var absent = Path.Combine(Path.GetTempPath(), $"absent_{Guid.NewGuid():N}.exe");

        Assert.False(CrashDump.TryWriteSelf(path, DumpKind.Normal, out int lastError, absent));
        Assert.Equal(2, lastError);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void WriteSelf_WhenTheHelperExitsNonZero_FailsAndLeavesNoPhantomFile()
    {
        // whoami.exe launches happily and rejects these arguments with exit code 1. Success is decided by
        // the helper's exit code, not by the helper merely having started.
        var path = TempDump("self");
        string notAHelper = Path.Combine(Environment.SystemDirectory, "whoami.exe");

        Assert.False(CrashDump.WriteSelf(path, DumpKind.Normal, notAHelper));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void TryRunHelper_IgnoresAnyOtherArguments()
    {
        var output = new StringWriter();

        Assert.False(CrashDump.TryRunHelper(["--verify-smoke"], output, out int exitCode));
        Assert.False(CrashDump.TryRunHelper([], output, out exitCode));
        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, output.ToString());
    }

    [Fact]
    public void TryRunHelper_ForADeadProcess_ReportsAFailedWriteAndLeavesNoPhantomFile()
    {
        var path = TempDump("helper");
        var output = new StringWriter();
        Process child = StartIdleChild();
        int pid = child.Id;
        StopChild(child);

        Assert.True(
            CrashDump.TryRunHelper(
                [CrashDump.HelperSwitch, pid.ToString(CultureInfo.InvariantCulture), path],
                output,
                out int exitCode
            )
        );
        Assert.Equal(3, exitCode);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void TryRunHelper_WritesAMinidumpForTheGivenProcess()
    {
        var path = TempDump("helper");
        var output = new StringWriter();
        Process child = StartIdleChild();
        try
        {
            Assert.True(
                CrashDump.TryRunHelper(
                    [CrashDump.HelperSwitch, child.Id.ToString(CultureInfo.InvariantCulture), path],
                    output,
                    out int exitCode
                )
            );
            Assert.True(exitCode == 0, $"exit {exitCode}; helper said: {output}");
            AssertIsMinidump(path);
        }
        finally
        {
            StopChild(child);
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("1234", null)]
    [InlineData("not-a-pid", "out.dmp")]
    public void TryRunHelper_WithUnusableArguments_ReportsUsage(string? pid, string? path)
    {
        var output = new StringWriter();
        List<string> args = [CrashDump.HelperSwitch];
        if (pid is not null)
            args.Add(pid);
        if (path is not null)
            args.Add(path);

        Assert.True(CrashDump.TryRunHelper([.. args], output, out int exitCode));
        Assert.Equal(2, exitCode);
        Assert.Contains(CrashDump.HelperSwitch, output.ToString(), StringComparison.Ordinal);
    }
}
