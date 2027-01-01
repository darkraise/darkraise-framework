using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using Darkraise.Win32UI.Automation.Process;
using Darkraise.Win32UI.Git;
using JobObject = Darkraise.Win32UI.Automation.Process.JobObject;
using SysProcess = global::System.Diagnostics.Process;

namespace Darkraise.Win32UI.Tests.Automation.Processes;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleProgramsCollectionDefinition
{
    public const string Name = "ConsolePrograms";
}

// Alone, because the parallel suite keeps the thread pool busy, and the time limits run on it.
[Collection(ConsoleProgramsCollectionDefinition.Name)]
public sealed class ConsoleProgramTests : IDisposable
{
    const string HostName = "Darkraise.Win32UI.Tests.ConsoleHost";

    // The test project references the host, so the build copies it next to the tests.
    static readonly string Host = Path.Combine(AppContext.BaseDirectory, HostName + ".exe");
    static readonly TimeSpan Ample = TimeSpan.FromSeconds(30);

    readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-console-");

    static CancellationToken Token => TestContext.Current.CancellationToken;

    static string Missing => Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.exe");

    public void Dispose()
    {
        foreach (var file in _folder.GetFiles())
        {
            if (Held(file.FullName) is not { } held)
                continue;
            held.Kill();
            held.WaitForExit(5000);
            held.Dispose();
        }
        _folder.Delete(recursive: true);
    }

    string NewFile() => Path.Combine(_folder.FullName, Guid.NewGuid().ToString("N"));

    static Task<ConsoleOutput> Run(params string[] arguments) => ConsoleProgram.RunAsync(Host, arguments, null, Ample, Token);

    /// <summary>The running host whose id is in <paramref name="file"/>, or null.</summary>
    static SysProcess? Held(string file)
    {
        if (!File.Exists(file) || !int.TryParse(File.ReadAllText(file), CultureInfo.InvariantCulture, out var id))
            return null;
        try
        {
            var process = SysProcess.GetProcessById(id);
            if (process.ProcessName == HostName && !process.HasExited)
                return process;
            process.Dispose();
        }
        catch (ArgumentException) { }
        return null;
    }

    static bool IsHeld(string file)
    {
        using var held = Held(file);
        return held is not null;
    }

    static async Task UntilHeld(string file)
    {
        var clock = Stopwatch.StartNew();
        while (!IsHeld(file))
        {
            Assert.True(clock.Elapsed < Ample, "the held program did not start");
            await Task.Delay(20, Token);
        }
    }

    static async Task UntilGone(string file)
    {
        var clock = Stopwatch.StartNew();
        while (IsHeld(file))
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "the program still runs");
            await Task.Delay(20, Token);
        }
    }

    /// <summary>Runs the host with <paramref name="arguments"/> from a batch file, as cmd.exe's child.</summary>
    Task<ConsoleOutput> RunBatch(ConsoleLimits limits, CancellationToken cancellationToken, params string[] arguments)
    {
        var batch = NewFile() + ".bat";
        File.WriteAllText(batch, $"@\"{Host}\" {string.Join(' ', arguments.Select(argument => $"\"{argument}\""))}\r\n");
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        return ConsoleProgram.RunAsync(cmd, ["/c", "@", batch], null, limits, cancellationToken);
    }

    // More than a pipe holds, on both streams, so a stream that is not read would stop the program.
    [Theory]
    [InlineData(256)]
    [InlineData(1_000_000)]
    public async Task TheResult_IsWhatTheProgramWrote_ByteForByte(int count)
    {
        var written = Enumerable.Range(0, count).Select(i => (byte)i).ToArray();

        var result = await Run("write", count.ToString(CultureInfo.InvariantCulture));

        Assert.Equal(7, result.ExitCode);
        Assert.Equal(written, result.Output);
        Assert.Equal(written.Reverse(), result.Error);
    }

    [Fact]
    public async Task TheProgram_FindsItsInputEnded()
    {
        var result = await Run("read");

        Assert.Equal("read 0", Encoding.UTF8.GetString(result.Output));
    }

    [Fact]
    public async Task ArgumentsAndWorkingDirectory_ReachTheProgram()
    {
        string[] arguments = ["echo", "two words", "", "say \"hi\"", "é ü 漢字"];

        var result = await ConsoleProgram.RunAsync(Host, arguments, _folder.FullName, Ample, Token);

        Assert.Equal([_folder.FullName, .. arguments[1..]], Encoding.UTF8.GetString(result.Output).Split('\n'));
    }

    [Fact]
    public async Task AProgramThatIsLeftRunning_DoesNotHoldTheResultBack()
    {
        var held = NewFile();
        var clock = Stopwatch.StartNew();

        var result = await Run("leave", held);

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"the result took {clock.Elapsed}");
        Assert.Equal((0, "left"), (result.ExitCode, Encoding.UTF8.GetString(result.Output)));
        await UntilHeld(held);
    }

    [Theory]
    [InlineData("time limit")]
    [InlineData("cancellation")]
    public async Task ATimeLimitOrACancellation_EndsTheProgram_NotWhatItStarted(string ending)
    {
        var (program, child) = (NewFile(), NewFile());
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var limit = ending == "time limit" ? TimeSpan.FromSeconds(4) : Timeout.InfiniteTimeSpan;
        var run = ConsoleProgram.RunAsync(Host, ["hold-both", program, child], null, limit, cancel.Token);
        await UntilHeld(program);
        await UntilHeld(child);

        if (ending == "time limit")
        {
            var late = await Assert.ThrowsAsync<TimeoutException>(() => run.WaitAsync(Ample, Token));
            Assert.Contains(Host, late.Message);
        }
        else
        {
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(Ample, Token));
        }

        Assert.False(IsHeld(program), "the program still runs");
        Assert.True(IsHeld(child), "the program's child was ended too");
    }

    [Theory]
    [InlineData("time limit", true)]
    [InlineData("time limit", false)]
    [InlineData("cancellation", true)]
    [InlineData("cancellation", false)]
    public async Task WhatABatchFileRuns_EndsWithIt_OnlyWithEndStarted(string ending, bool endStarted)
    {
        var tool = NewFile();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var limits = new ConsoleLimits
        {
            Timeout = ending == "time limit" ? TimeSpan.FromSeconds(4) : Timeout.InfiniteTimeSpan,
            EndStarted = endStarted,
        };
        var run = RunBatch(limits, cancel.Token, "hold", tool);
        await UntilHeld(tool);

        if (ending == "time limit")
        {
            await Assert.ThrowsAsync<TimeoutException>(() => run.WaitAsync(Ample, Token));
        }
        else
        {
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(Ample, Token));
        }

        if (endStarted)
            await UntilGone(tool);
        else
            Assert.True(IsHeld(tool), "what the batch file ran was ended too");
    }

    [Fact]
    public async Task WithEndStarted_AProgramThatEndsByItself_LeavesWhatItStartedRunning()
    {
        var held = NewFile();

        var result = await ConsoleProgram.RunAsync(
            Host,
            ["leave", held],
            null,
            new ConsoleLimits { Timeout = Ample, EndStarted = true },
            Token
        );

        Assert.Equal((0, "left"), (result.ExitCode, Encoding.UTF8.GetString(result.Output)));
        await UntilHeld(held);
    }

    [Fact]
    public async Task WithEndStarted_AProgramThatLeavesTheJob_RunsOn()
    {
        var (program, apart) = (NewFile(), NewFile());
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var limits = new ConsoleLimits { EndStarted = true };
        var run = ConsoleProgram.RunAsync(Host, ["hold-both-apart", program, apart], null, limits, cancel.Token);
        await UntilHeld(program);
        await UntilHeld(apart);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(Ample, Token));

        await UntilGone(program);
        Assert.True(IsHeld(apart), "the program that left the job was ended too");
    }

    [Theory]
    [InlineData("output", false)]
    [InlineData("error", false)]
    [InlineData("output", true)]
    [InlineData("error", true)]
    public async Task OutputWithoutEnd_EndsTheProgramAtTheCap(string stream, bool fromABatchFile)
    {
        var flooding = NewFile();
        var limits = new ConsoleLimits { MaxOutputBytes = 5 * 1024 * 1024, EndStarted = fromABatchFile };
        string[] arguments = ["flood", stream, flooding];

        var run = fromABatchFile
            ? RunBatch(limits, Token, arguments)
            : ConsoleProgram.RunAsync(Host, arguments, null, limits, Token);

        var thrown = await Assert.ThrowsAsync<IOException>(() => run.WaitAsync(Ample, Token));
        Assert.Contains(fromABatchFile ? "cmd.exe' wrote more than 5.0 MB" : $"'{Host}' wrote more than 5.0 MB", thrown.Message);
        await UntilGone(flooding);
    }

    // The host writes 1,000 bytes to each of its two outputs.
    [Fact]
    public async Task TheCap_CountsBothOutputs_AndLetsExactlyThatMuchPass()
    {
        string[] arguments = ["write", "1000"];

        var result = await ConsoleProgram.RunAsync(Host, arguments, null, new ConsoleLimits { MaxOutputBytes = 2000 }, Token);

        Assert.Equal((7, 1000, 1000), (result.ExitCode, result.Output.Length, result.Error.Length));
        await Assert.ThrowsAsync<IOException>(() =>
            ConsoleProgram.RunAsync(Host, arguments, null, new ConsoleLimits { MaxOutputBytes = 1999 }, Token)
        );
    }

    [Fact]
    public async Task AFailedStart_LeavesNoHandle()
    {
        var limits = new ConsoleLimits { EndStarted = true };
        async Task FailToStart(int times)
        {
            for (var i = 0; i < times; i++)
                await Assert.ThrowsAsync<Win32Exception>(() => ConsoleProgram.RunAsync(Missing, [], null, limits, Token));
        }
        using var self = SysProcess.GetCurrentProcess();
        await FailToStart(5);
        var before = self.HandleCount;

        await FailToStart(200);

        self.Refresh();
        Assert.True(self.HandleCount < before + 100, $"{before} handles became {self.HandleCount}");
    }

    [Fact]
    public async Task AFailedStart_SaysWindowsReason()
    {
        var program = Missing;

        var thrown = await Assert.ThrowsAsync<Win32Exception>(() => ConsoleProgram.RunAsync(program, [], null, Ample, Token));

        Assert.Equal(2, thrown.NativeErrorCode); // ERROR_FILE_NOT_FOUND
        Assert.StartsWith($"Could not start '{program}'.", thrown.Message);
    }

    // The program does not exist, so an attempt to start it would throw something else.
    [Fact]
    public async Task ACancelledToken_OrAnImpossibleLimit_StartsNothing()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ConsoleProgram.RunAsync(Missing, [], null, Ample, new CancellationToken(canceled: true))
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            ConsoleProgram.RunAsync(Missing, [], null, TimeSpan.FromSeconds(-2), Token)
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            ConsoleProgram.RunAsync(Missing, [], null, new ConsoleLimits { MaxOutputBytes = -1 }, Token)
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheProgram_InheritsNoOtherHandle(bool endStarted)
    {
        var held = NewFile();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var pipe = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        var run = ConsoleProgram.RunAsync(
            Host,
            ["hold", held],
            null,
            new ConsoleLimits { Timeout = Ample, EndStarted = endStarted },
            cancel.Token
        );
        await UntilHeld(held);

        // The pipe ends once no process holds its writing end, so a program that had inherited it would keep it open.
        pipe.DisposeLocalCopyOfClientHandle();
        Assert.Equal(0, await pipe.ReadAsync(new byte[1], Token).AsTask().WaitAsync(TimeSpan.FromSeconds(5), Token));

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(Ample, Token));
    }

    // Process.Start passes every inheritable handle on, so a start of the two kinds never overlaps.
    [Fact]
    public async Task TheStart_WaitsForAnotherStartOfThisProcess()
    {
        Task<ConsoleOutput> run;
        ReaderWriterLockSlim startLock = WindowsProcessLauncher.ProcessStartLock.Value!;
        startLock.EnterWriteLock();
        try
        {
            run = Task.Run(() => Run("write", "1"), Token);
            Thread.Sleep(1000);
            Assert.False(run.IsCompleted);
        }
        finally
        {
            startLock.ExitWriteLock();
        }

        Assert.Equal(7, (await run.WaitAsync(Ample, Token)).ExitCode);
    }

    [Fact]
    public async Task InAJobThatLetsItLeave_TheProgramOutlivesTheJob()
    {
        var held = NewFile();
        using var job = new JobObject(allowBreakaway: true);
        using var caller = StartCaller(job, ["run", Host, "hold", held]);
        await UntilHeld(held);

        job.Dispose();

        Assert.True(caller.WaitForExit(5000), "the caller outlived its job");
        Assert.True(IsHeld(held), "the program ended with the caller's job");
    }

    [Fact]
    public async Task WithEndStarted_TheProgramLeavesTheCallersJob_AndEndsWithTheCaller()
    {
        var held = NewFile();
        using var job = new JobObject(allowBreakaway: true);
        using var caller = StartCaller(job, ["run-ending-started", Host, "hold", held]);
        await UntilHeld(held);
        using var program = Held(held)!;
        Assert.False(job.Contains(program), "the program is in the caller's job");

        caller.Kill();

        Assert.True(program.WaitForExit(5000), "the program outlived its caller");
    }

    [Theory]
    [InlineData("run")]
    [InlineData("run-ending-started")]
    public async Task InAJobThatKeepsIt_TheProgramRunsAllTheSame(string run)
    {
        using var job = new JobObject(allowBreakaway: false);
        using var caller = StartCaller(job, [run, Host, "read"]);

        Assert.Equal("read 0", await caller.StandardOutput.ReadToEndAsync(Token).WaitAsync(Ample, Token));
    }

    static SysProcess StartCaller(JobObject job, string[] arguments)
    {
        var caller = SysProcess.Start(
            new ProcessStartInfo(Host, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
            }
        )!;
        job.Assign(caller);
        caller.StandardInput.WriteLine();
        return caller;
    }
}
