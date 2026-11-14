using System.Collections.Concurrent;
using System.Diagnostics;
using Darkraise.Git.Credentials;
using Darkraise.Git.Editing;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

// The helper host is one executable for both bridges, as a real host is, so it must tell an editor request from an
// askpass prompt even though both see the same environment.
public sealed class EditorHostTests : IDisposable
{
    // The test project references Darkraise.Tests.AskpassHost, so the build copies its exe next to the tests.
    private static readonly string HostExe = Path.Combine(
        AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "Darkraise.Tests.AskpassHost.exe" : "Darkraise.Tests.AskpassHost"
    );

    // Bounds every edit, so a helper that never gets its answer fails the test instead of hanging it.
    private static readonly TimeSpan EditLimit = TimeSpan.FromSeconds(60);

    private readonly GitTestEnvironment _environment = new();

    private sealed class ScriptedEditor(Func<EditorRequest, string?> rewrite) : IGitEditor
    {
        public ConcurrentQueue<EditorRequest> Received { get; } = new();

        // Writes what rewrite returns; null declines the edit.
        public async Task<bool> EditAsync(EditorRequest request, CancellationToken cancellationToken)
        {
            Received.Enqueue(request);
            var text = rewrite(request);
            if (text is null)
                return false;
            await File.WriteAllTextAsync(request.FilePath, text, cancellationToken);
            return true;
        }
    }

    private sealed class RecordingPrompt(string answer) : IGitCredentialPrompt
    {
        public ConcurrentQueue<CredentialPrompt> Received { get; } = new();

        public Task<string?> PromptAsync(CredentialPrompt prompt, CancellationToken cancellationToken)
        {
            Received.Enqueue(prompt);
            return Task.FromResult<string?>(answer);
        }
    }

    private static async Task<(int ExitCode, string Output)> RunHostAsync(
        IReadOnlyList<string> arguments,
        string askpassPipe,
        string editorPipe
    )
    {
        var start = new ProcessStartInfo(HostExe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        start.Environment[GitEnvironment.AskpassPipeVariable] = askpassPipe;
        start.Environment[GitEnvironment.EditorPipeVariable] = editorPipe;
        start.Environment[GitEnvironment.OperationIdVariable] = "op-host";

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
            throw;
        }
        await error;
        return (process.ExitCode, await output);
    }

    [Fact]
    public async Task The_host_routes_editor_requests_and_askpass_prompts_to_their_own_servers()
    {
        var message = Path.Combine(_environment.CreateDirectory("files"), "COMMIT_EDITMSG");
        await File.WriteAllTextAsync(message, "old\n");
        var editor = new ScriptedEditor(_ => "new\n");
        var prompt = new RecordingPrompt("alice");
        await using var editorServer = new EditorServer(editor) { EditTimeout = EditLimit };
        await using var askpassServer = new AskpassServer(prompt);
        editorServer.Start();
        askpassServer.Start();

        var edited = await RunHostAsync(["--darkraise-editor", message], askpassServer.PipeName, editorServer.PipeName);
        var asked = await RunHostAsync(["Username for 'https://example.com': "], askpassServer.PipeName, editorServer.PipeName);

        Assert.Equal((0, ""), edited);
        Assert.Equal("new\n", await File.ReadAllTextAsync(message));
        Assert.Equal(new EditorRequest("op-host", message, EditorRequestKind.CommitMessage), Assert.Single(editor.Received));
        Assert.Equal((0, "alice\n"), asked);
        Assert.Equal("Username for 'https://example.com': ", Assert.Single(prompt.Received).Text);
    }

    private GitRunner BridgedRunner(EditorServer server) =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = _environment.Runner.Options.Isolation,
                EditorExecutable = HostExe,
                EditorPipeName = server.PipeName,
            }
        );

    [Fact]
    public async Task Git_asks_the_host_to_edit_a_commit_message()
    {
        var repository = await _environment.InitRepositoryAsync("tài liệu repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first subject");
        var editor = new ScriptedEditor(_ => "edited through the bridge\n");
        await using var server = new EditorServer(editor) { EditTimeout = EditLimit };
        server.Start();

        var result = await BridgedRunner(server)
            .RunAsync(
                new GitInvocation(repository, ["commit", "--amend"])
                {
                    IsRead = false,
                    OperationId = "op-amend",
                    UseEditor = true,
                }
            );

        Assert.True(result.Success, result.StandardError);
        Assert.Equal("edited through the bridge", await _environment.GitAsync(repository, "log", "-1", "--format=%s"));
        var request = Assert.Single(editor.Received);
        Assert.Equal(("op-amend", EditorRequestKind.CommitMessage), (request.OperationId, request.Kind));
        Assert.EndsWith(
            Path.Combine("tài liệu repo", ".git", "COMMIT_EDITMSG"),
            request.FilePath,
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task A_declined_edit_makes_git_abort()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first subject");
        await using var server = new EditorServer(new ScriptedEditor(_ => null)) { EditTimeout = EditLimit };
        server.Start();

        var result = await BridgedRunner(server)
            .RunAsync(new GitInvocation(repository, ["commit", "--amend"]) { IsRead = false, UseEditor = true });

        Assert.False(result.Success);
        Assert.Contains("problem with the editor", result.StandardError);
        Assert.Equal("first subject", await _environment.GitAsync(repository, "log", "-1", "--format=%s"));
    }

    [Fact]
    public async Task A_write_that_did_not_opt_in_never_reaches_the_host()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first subject");
        var editor = new ScriptedEditor(_ => "must not be used\n");
        await using var server = new EditorServer(editor) { EditTimeout = EditLimit };
        server.Start();

        var result = await BridgedRunner(server)
            .RunAsync(new GitInvocation(repository, ["commit", "--amend"]) { IsRead = false });

        Assert.True(result.Success, result.StandardError);
        Assert.Equal("first subject", await _environment.GitAsync(repository, "log", "-1", "--format=%s"));
        Assert.Empty(editor.Received);
    }

    public void Dispose() => _environment.Dispose();
}
