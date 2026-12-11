namespace Darkraise.Win32UI.Tests.Scenes;

using System.Diagnostics;
using Darkraise.Win32UI.Scenes;

public class ScenesProcessTests
{
    // The test project references the runner, so the build copies its executable next to the tests.
    private static readonly string Executable = Path.Combine(
        AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "win32ui-scenes.exe" : "win32ui-scenes"
    );

    [Fact]
    public void HeaderOnly_ReportsTheJitBuild_AndOpensNothing()
    {
        string json = Path.Combine(Path.GetTempPath(), $"scenes-process-{Guid.NewGuid():N}.json");
        try
        {
            var result = Run("--machine", "test", "--commit", "abc", "--json", json);

            Assert.Equal(0, result.ExitCode);
            string[] lines = Lines(result.Output);
            Assert.Equal(["build: jit", "figures from a JIT build do not count", "machine: test", "commit: abc"], lines.Take(4));
            Assert.DoesNotContain(lines, line => line.StartsWith("client:", StringComparison.Ordinal));
            Assert.False(File.Exists(json));
        }
        finally
        {
            File.Delete(json);
        }
    }

    [Fact]
    public void HeaderOnly_LeavesArgumentHandlingAlone()
    {
        var bogus = Run("--bogus");
        Assert.Equal(2, bogus.ExitCode);
        Assert.Contains("--bogus", bogus.Error, StringComparison.Ordinal);
        Assert.Equal("", bogus.Output);

        var list = Run("--list");
        Assert.Equal(0, list.ExitCode);
        Assert.Equal(SceneCatalog.Ids, Lines(list.Output));
    }

    private static string[] Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static (int ExitCode, string Output, string Error) Run(params string[] args)
    {
        ProcessStartInfo start = new(Executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        start.Environment["DARKRAISE_SCENES_HEADER_ONLY"] = "1";
        start.Environment["DOTNET_DbgEnableMiniDump"] = "0";

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("The runner did not start.");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            Assert.Fail("The runner did not exit within 60 s and was killed.");
        }

        if (!Task.WaitAll([output, error], TimeSpan.FromSeconds(30)))
            Assert.Fail("The runner's streams did not close after it exited.");
        return (process.ExitCode, output.Result, error.Result);
    }
}
