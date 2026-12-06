using System.Diagnostics;
using Darkraise.Tests.Testing.Census;
using Darkraise.Tests.Testing.Containment;

namespace Darkraise.Tests.Testing.Platform;

internal static class PlatformFixture
{
    // Built beside its own project, not copied here: bin/<configuration>/<tfm>/ of this assembly names the configuration.
    public static string Executable { get; } =
        Path.Combine(
            CallSiteCensus.RepositoryRoot(),
            "tests/Darkraise.Testing.Platform.Fixture/bin",
            new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name,
            "net10.0",
            OperatingSystem.IsWindows() ? "darkraise-testing-platform-fixture.exe" : "darkraise-testing-platform-fixture"
        );

    public static FixtureResult Run(string[] args, TimeSpan timeout) => Run(args, timeout, null);

    public static FixtureResult Run(string[] args, TimeSpan timeout, Action<Process>? started) =>
        RunProcess(Executable, args, timeout, started);

    public static FixtureResult RunProcess(
        string fileName,
        string[] args,
        TimeSpan timeout,
        Action<Process>? started = null,
        IReadOnlyDictionary<string, string?>? environment = null
    )
    {
        ProcessStartInfo start = new(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        start.Environment["DOTNET_DbgEnableMiniDump"] = "0";
        foreach ((string name, string? value) in environment ?? new Dictionary<string, string?>())
        {
            if (value is null)
                start.Environment.Remove(name);
            else
                start.Environment[name] = value;
        }

        Stopwatch clock = Stopwatch.StartNew();
        using Process process = Process.Start(start) ?? throw new InvalidOperationException($"{fileName} did not start.");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        try
        {
            started?.Invoke(process);
        }
        catch
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        if (!process.WaitForExit(timeout))
        {
            // The platform can start a test-host child, so a kill takes the whole tree.
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new InvalidOperationException($"{fileName} did not exit within {timeout.TotalSeconds} s and was killed.");
        }
        TimeSpan elapsed = clock.Elapsed;
        if (!Task.WaitAll([output, error], TimeSpan.FromSeconds(30)))
            throw new InvalidOperationException($"{fileName}'s streams did not close after it exited.");
        return new FixtureResult(process.ExitCode, output.Result, error.Result, elapsed);
    }
}
