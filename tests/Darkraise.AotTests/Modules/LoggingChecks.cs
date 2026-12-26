using System.Diagnostics;
using Darkraise.Logging;

namespace Darkraise.AotTests.Modules;

/// <summary>Starts this program again to crash in it: nothing in the process itself can show how it ends.</summary>
internal static class LoggingChecks
{
    /// <summary>The first argument of a run that only crashes; the place and the folder follow.</summary>
    internal const string CrashArgument = "crash-on-purpose";

    internal static void Register(List<Check> checks)
    {
        checks.Add(
            new("Logging", "CrashLog writes an error of the main thread and ends quietly", context => Crashes(context, "main"))
        );
        checks.Add(
            new("Logging", "CrashLog writes an error of another thread and ends quietly", context => Crashes(context, "thread"))
        );
    }

    /// <summary>What the started program does.</summary>
    internal static int Crash(string place, string folder)
    {
        CrashLog.Install(folder);
        if (place == "main")
            throw new InvalidOperationException("planted: main");
        new Thread(() => throw new InvalidOperationException("planted: thread")).Start();
        Thread.Sleep(Timeout.Infinite);
        return 0;
    }

    // The unit tests run the checks in a host of their own; this program then lies beside it.
    private static string Program() =>
        Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "darkraise-aot.exe" : "darkraise-aot") is var beside
        && File.Exists(beside)
            ? beside
            : Environment.ProcessPath!;

    private static void Crashes(CheckContext context, string place)
    {
        string folder = Path.Combine(context.CreateTempDirectory(), "crashes");
        var start = new ProcessStartInfo(Program())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in new[] { CrashArgument, place, folder })
            start.ArgumentList.Add(argument);

        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync(),
            error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(20)))
        {
            process.Kill();
            context.Require(false, "the process did not end; a window may hold it");
        }

        // Elsewhere it is 128 and the number of SIGKILL.
        int expected = OperatingSystem.IsWindows() ? CrashLog.ExitCode : 137;
        context.Require(process.ExitCode == expected, $"exit code {process.ExitCode}, expected {expected}");
        context.Require(output.Result.Length + error.Result.Length == 0, $"it said: {output.Result}{error.Result}");
        string[] files = Directory.Exists(folder) ? Directory.GetFiles(folder) : [];
        context.Require(files.Length == 1, $"{files.Length} files, expected 1");
        context.Require(File.ReadAllText(files[0]).Contains($"planted: {place}"), "the file does not hold the error");
    }
}
