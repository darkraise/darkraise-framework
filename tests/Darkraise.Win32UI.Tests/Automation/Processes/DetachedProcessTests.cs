using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Process;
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
