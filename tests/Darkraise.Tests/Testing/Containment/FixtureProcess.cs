using System.Diagnostics;
using System.Text;

namespace Darkraise.Tests.Testing.Containment;

internal sealed record FixtureResult(int ExitCode, string Output, string Error, TimeSpan Elapsed)
{
    public IReadOnlyList<string> ErrorLines => Error.Split('\n', StringSplitOptions.RemoveEmptyEntries);
}

internal static class FixtureProcess
{
    // The test project references Darkraise.Testing.Fixture, so the build copies its executable next to the tests.
    public static string Executable { get; } =
        Path.Combine(
            AppContext.BaseDirectory,
            OperatingSystem.IsWindows() ? "darkraise-testing-fixture.exe" : "darkraise-testing-fixture"
        );

    public static FixtureResult Run(string[] args, TimeSpan timeout) => Run(args, timeout, null);

    // onErrorLine sees each line of the error stream as it arrives, with the running process.
    public static FixtureResult Run(string[] args, TimeSpan timeout, Action<string, Process>? onErrorLine)
    {
        ProcessStartInfo start = new(Executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        start.Environment["DOTNET_DbgEnableMiniDump"] = "0";

        Stopwatch clock = Stopwatch.StartNew();
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("The fixture did not start.");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        StringBuilder error = new();
        Task errors = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync() is { } line)
            {
                lock (error)
                    error.Append(line).Append('\n');
                onErrorLine?.Invoke(line, process);
            }
        });

        if (!process.WaitForExit(timeout))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new InvalidOperationException($"The fixture did not exit within {timeout.TotalSeconds} s and was killed.");
        }
        TimeSpan elapsed = clock.Elapsed;
        if (!Task.WaitAll([output, errors], TimeSpan.FromSeconds(30)))
            throw new InvalidOperationException("The fixture's streams did not close after it exited.");
        lock (error)
            return new FixtureResult(process.ExitCode, output.Result, error.ToString(), elapsed);
    }
}
