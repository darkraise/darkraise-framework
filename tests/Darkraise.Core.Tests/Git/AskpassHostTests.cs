using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Git.Credentials;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class AskpassHostTests
{
    // The test project references Darkraise.Tests.AskpassHost, so the build copies its exe next to the tests.
    private static readonly string HostExe = Path.Combine(
        AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "Darkraise.Tests.AskpassHost.exe" : "Darkraise.Tests.AskpassHost"
    );

    private sealed class RecordingPrompt(string answer) : IGitCredentialPrompt
    {
        public ConcurrentQueue<CredentialPrompt> Received { get; } = new();

        public Task<string?> PromptAsync(CredentialPrompt prompt, CancellationToken cancellationToken)
        {
            Received.Enqueue(prompt);
            return Task.FromResult<string?>(answer);
        }
    }

    private static async Task<(int ExitCode, string Output)> RunHostAsync(string? pipeName, string prompt)
    {
        var start = new ProcessStartInfo(HostExe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(prompt);
        start.Environment.Remove(GitEnvironment.AskpassPipeVariable);
        start.Environment[GitEnvironment.OperationIdVariable] = "op-host";
        if (pipeName is not null)
            start.Environment[GitEnvironment.AskpassPipeVariable] = pipeName;

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        await error;
        return (process.ExitCode, await output);
    }

    [Fact]
    public void The_host_executable_is_built_next_to_the_tests()
    {
        Assert.True(File.Exists(HostExe), HostExe);
    }

    [Fact]
    public async Task The_host_answers_only_when_started_as_a_helper()
    {
        var prompt = new RecordingPrompt("alice");
        await using var askpass = new AskpassServer(prompt);
        askpass.Start();

        var helper = await RunHostAsync(askpass.PipeName, "Username for 'https://example.com': ");
        var standalone = await RunHostAsync(null, "Username for 'https://example.com': ");

        Assert.Equal((0, "alice\n"), helper);
        Assert.Equal(
            new CredentialPrompt("op-host", "Username for 'https://example.com': ", CredentialPromptKind.Username),
            Assert.Single(prompt.Received)
        );
        Assert.Equal((2, ""), standalone);
    }
}
