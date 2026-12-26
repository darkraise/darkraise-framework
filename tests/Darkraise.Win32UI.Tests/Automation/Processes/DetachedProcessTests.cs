using System.ComponentModel;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Process;
using Darkraise.Win32UI.Core;
using SysProcess = global::System.Diagnostics.Process;

namespace Darkraise.Win32UI.Tests.Automation.Processes;

public class DetachedProcessTests
{
    const string App = @"C:\tools\app.exe";

    [Theory]
    [InlineData(new string[0], App)]
    [InlineData(new[] { "plain" }, App + " plain")]
    [InlineData(new[] { "two words" }, App + " \"two words\"")]
    [InlineData(new[] { "" }, App + " \"\"")]
    [InlineData(new[] { "say \"hi\"" }, App + " \"say \\\"hi\\\"\"")]
    [InlineData(new[] { @"C:\dir\" }, App + @" C:\dir\")]
    [InlineData(new[] { @"C:\my dir\" }, App + @" ""C:\my dir\\""")]
    [InlineData(new[] { "a\\\"b" }, App + " \"a\\\\\\\"b\"")]
    public void CommandLine_QuotesOnlyWhatNeedsQuoting(string[] arguments, string expected) =>
        Assert.Equal(expected, DetachedProcess.CommandLine(App, arguments));

    [Theory]
    [InlineData("plain")]
    [InlineData("two words")]
    [InlineData("")]
    [InlineData("say \"hi\"")]
    [InlineData(@"C:\my dir\")]
    [InlineData("a\\\"b")]
    [InlineData(@"trailing\\")]
    [InlineData("tab\there")]
    public void CommandLine_RoundTripsThroughTheWindowsParser(string argument)
    {
        var parsed = Parse(DetachedProcess.CommandLine(@"C:\Program Files\app.exe", [argument, "next"]));
        Assert.Equal(new[] { @"C:\Program Files\app.exe", argument, "next" }, parsed);
    }

    [Fact]
    public void Start_RunsTheProgramWithoutAWindowAndReturnsItsId()
    {
        var id = DetachedProcess.Start(Path.Combine(Environment.SystemDirectory, "PING.EXE"), ["-n", "30", "127.0.0.1"]);
        using var process = SysProcess.GetProcessById(id);
        try
        {
            Assert.Equal("PING", process.ProcessName, ignoreCase: true);
            Assert.Equal(0, process.MainWindowHandle);
            Assert.DoesNotContain((uint)id, ConsoleProcessIds());
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(5000);
        }
    }

    [Fact]
    public void Start_MissingProgram_ThrowsWin32Exception() =>
        Assert.Throws<System.ComponentModel.Win32Exception>(() =>
            DetachedProcess.Start(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.exe"), [])
        );

    [Theory]
    [InlineData("missing program", 2)] // ERROR_FILE_NOT_FOUND
    [InlineData("folder", 5)] // ERROR_ACCESS_DENIED
    [InlineData("missing working directory", 267)] // ERROR_DIRECTORY
    public void AFailedStart_SaysWindowsReason(string what, int error)
    {
        var missing = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}");
        var program = what switch
        {
            "missing program" => missing + ".exe",
            "folder" => Environment.SystemDirectory,
            _ => Cmd,
        };

        var thrown = Assert.Throws<Win32Exception>(() =>
            DetachedProcess.StartTracked(program, ["/c", "exit"], what == "missing working directory" ? missing : null)
        );

        Assert.Equal(error, thrown.NativeErrorCode);
        Assert.Equal($"Could not start '{program}'. {new Win32Exception(error).Message}", thrown.Message);
    }

    static string Cmd => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    [Theory]
    [InlineData(false, 0x08000200u)] // CREATE_NO_WINDOW | CREATE_NEW_PROCESS_GROUP
    [InlineData(true, 0x00000210u)] // CREATE_NEW_CONSOLE | CREATE_NEW_PROCESS_GROUP
    public void CreationFlags_ShowWindowTradesNoWindowForANewConsole(bool showWindow, uint expected) =>
        Assert.Equal(expected, DetachedProcess.CreationFlags(showWindow));

    [Fact]
    public async Task StartTracked_ReturnsTheExitCode()
    {
        using var process = DetachedProcess.StartTracked(Cmd, ["/c", "exit", "7"]);
        var exitCode = await process
            .WaitForExitAsync(TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal(7, exitCode);
        Assert.True(process.HasExited);
    }

    [Fact]
    public async Task StartTracked_RunsWithoutAWindowAndOutlivesACancelledWait()
    {
        using var process = DetachedProcess.StartTracked(
            Path.Combine(Environment.SystemDirectory, "PING.EXE"),
            ["-n", "30", "127.0.0.1"]
        );
        using var system = SysProcess.GetProcessById(process.Id);
        try
        {
            Assert.Equal("PING", system.ProcessName, ignoreCase: true);
            Assert.DoesNotContain((uint)process.Id, ConsoleProcessIds());
            Assert.False(process.HasExited);

            using var cts = new CancellationTokenSource();
            var wait = process.WaitForExitAsync(cts.Token);
            await cts.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                wait.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)
            );
            Assert.False(process.HasExited);
        }
        finally
        {
            system.Kill(entireProcessTree: true);
            system.WaitForExit(5000);
        }
    }

    [Fact]
    public void StartedProcess_AfterDispose_RefusesUseAndKeepsItsId()
    {
        var process = DetachedProcess.StartTracked(Cmd, ["/c", "exit", "0"]);
        var id = process.Id;
        process.Dispose();
        process.Dispose();
        Assert.Equal(id, process.Id);
        Assert.Throws<ObjectDisposedException>(() => process.HasExited);
        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = process.WaitForExitAsync(TestContext.Current.CancellationToken);
        });
    }

    [Fact]
    public void StartTracked_MissingProgram_ThrowsWin32Exception() =>
        Assert.Throws<System.ComponentModel.Win32Exception>(() =>
            DetachedProcess.StartTracked(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.exe"), [])
        );

    [Fact]
    public void StartTracked_NoActivate_AsksForShowNoActivate()
    {
        var noActivate = DetachedProcess.StartupInfo(ProcessShow.NoActivate);
        Assert.Equal(NativeMethods.STARTF_USESHOWWINDOW, noActivate.Flags & NativeMethods.STARTF_USESHOWWINDOW);
        Assert.Equal(NativeConstants.SW_SHOWNOACTIVATE, noActivate.ShowWindow);

        var standard = DetachedProcess.StartupInfo(ProcessShow.Default);
        Assert.Equal(0u, standard.Flags & NativeMethods.STARTF_USESHOWWINDOW);
        Assert.Equal(0, standard.ShowWindow);
    }

    [Fact]
    public void StartTracked_FourArguments_BehavesAsBefore()
    {
        // The four-argument overload starts with ProcessShow.Default, whose startup info must equal the bare one it
        // filled before the show parameter existed.
        Assert.Equal(
            new STARTUPINFOW { Cb = (uint)Marshal.SizeOf<STARTUPINFOW>() },
            DetachedProcess.StartupInfo(ProcessShow.Default)
        );
        Assert.Equal(ProcessShow.Default, default(ProcessShow));
    }

    static string[] Parse(string commandLine)
    {
        var argv = CommandLineToArgvW(commandLine, out var count);
        try
        {
            var result = new string[count];
            for (var i = 0; i < count; i++)
                result[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))!;
            return result;
        }
        finally
        {
            LocalFree(argv);
        }
    }

    // The processes attached to this test host's console; a child that shares the console would be listed.
    static uint[] ConsoleProcessIds()
    {
        var ids = new uint[64];
        var count = (int)GetConsoleProcessList(ids, (uint)ids.Length);
        if (count > ids.Length)
        {
            ids = new uint[count];
            count = (int)GetConsoleProcessList(ids, (uint)ids.Length);
        }
        return ids[..Math.Min(count, ids.Length)];
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint GetConsoleProcessList(uint[] lpdwProcessList, uint dwProcessCount);

    [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern nint CommandLineToArgvW(string lpCmdLine, out int pNumArgs);

    [DllImport("kernel32.dll")]
    static extern nint LocalFree(nint hMem);
}
