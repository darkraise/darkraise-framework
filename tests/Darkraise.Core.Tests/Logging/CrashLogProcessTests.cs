using System.Diagnostics;
using Darkraise.Logging;

namespace Darkraise.Tests.Logging;

// The crash is on purpose and happens in the helper program beside the tests, which the native publish publishes too.
public class CrashLogProcessTests
{
    [Theory]
    [InlineData("main")]
    [InlineData("thread")]
    public async Task An_error_that_nobody_catches_is_written_and_ends_the_program_quietly(string place)
    {
        string folder = Directory.CreateTempSubdirectory("crash-log-").FullName;
        try
        {
            (int exitCode, string said) = await CrashAsync(place, Path.Combine(folder, "crashes"));

            // Elsewhere it is 128 and the number of SIGKILL.
            Assert.Equal(OperatingSystem.IsWindows() ? CrashLog.ExitCode : 137, exitCode);
            Assert.Equal("", said);
            string file = Assert.Single(Directory.GetFiles(Path.Combine(folder, "crashes")));
            Assert.Contains($"planted: {place}", await File.ReadAllTextAsync(file));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task<(int ExitCode, string Said)> CrashAsync(string place, string folder)
    {
        string name = "Darkraise.Tests.AskpassHost" + (OperatingSystem.IsWindows() ? ".exe" : "");
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, name), ["crash-on-purpose", place, folder])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        }
        catch (TimeoutException)
        {
            // A window of Windows may hold it.
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }

        return (process.ExitCode, await output + await error);
    }
}
