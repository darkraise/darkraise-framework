using System.Diagnostics;

namespace Darkraise.Win32UI.Tests.Remote;

// GitHub's own Windows runner, the one computer where a test starts real programs, asks Windows' SSH agent and keeps a credential.
// Three things have to hold together, so that no variable set by mistake lets a test near a person's agent.
internal static class RunnerMachine
{
    public const string Reason =
        "It needs GitHub's own Windows runner, with the folder of the programs in DARKRAISE_RUNNER_PROGRAMS.";

    // What a test here may take as a whole, in milliseconds: a program that hangs ends its test and not the job.
    public const int Limit = 120_000;

    private static readonly TimeSpan ProgramLimit = TimeSpan.FromSeconds(30);

    public static bool IsHere =>
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true"
        && Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted"
        && Programs.Length > 0;

    public static string Programs => Environment.GetEnvironmentVariable("DARKRAISE_RUNNER_PROGRAMS") ?? "";

    // Runs a program to its end and returns what it said. One that fails or takes too long fails the test.
    public static async Task<string> RunAsync(string path, string[] arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(path, arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.Environment.Remove("SSH_AUTH_SOCK");
        using Process process = Process.Start(start) ?? throw new InvalidOperationException($"{path} did not start.");
        process.StandardInput.Close();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(ProgramLimit);
        try
        {
            Task<string> output = process.StandardOutput.ReadToEndAsync(limit.Token);
            Task<string> errors = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            string said = await output + await errors;
            return process.ExitCode == 0
                ? said
                : throw new InvalidOperationException($"{path} ended with {process.ExitCode}: {said}");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }
}
