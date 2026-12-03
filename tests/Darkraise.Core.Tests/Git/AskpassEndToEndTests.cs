using System.Collections.Concurrent;
using Darkraise.Git.Credentials;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Remotes;

namespace Darkraise.Tests.Git;

// git asks for credentials over HTTP, runs the helper process, and the helper asks the in-process AskpassServer.
public sealed class AskpassEndToEndTests : IDisposable
{
    // The test project references Darkraise.Tests.AskpassHost, so the build copies its exe next to the tests.
    private static readonly string HostExe = Path.Combine(
        AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "Darkraise.Tests.AskpassHost.exe" : "Darkraise.Tests.AskpassHost"
    );

    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(60);

    private readonly GitTestEnvironment _environment = new();

    private sealed class ScriptedPrompt(Func<CredentialPrompt, string?> answer) : IGitCredentialPrompt
    {
        public ConcurrentQueue<CredentialPrompt> Received { get; } = new();

        public Task<string?> PromptAsync(CredentialPrompt prompt, CancellationToken cancellationToken)
        {
            Received.Enqueue(prompt);
            return Task.FromResult(answer(prompt));
        }
    }

    private static string? Alice(CredentialPrompt prompt, string password) =>
        prompt.Kind switch
        {
            CredentialPromptKind.Username => "alice",
            CredentialPromptKind.Password => password,
            _ => null,
        };

    // served/repo.git holds one commit on main, prepared for dumb HTTP.
    private async Task<(BasicAuthGitServer Server, string Sha)> ServeAsync()
    {
        var bare = await _environment.InitRepositoryAsync(Path.Combine("served", "repo.git"), "--bare");
        var seed = await _environment.InitRepositoryAsync("seed");
        var sha = await _environment.CommitFileAsync(seed, "a.txt", "a\n", "served commit");
        await _environment.GitAsync(seed, "push", "-q", bare, "main");
        await _environment.GitAsync(bare, "update-server-info");
        return (new BasicAuthGitServer(Path.Combine(_environment.Root, "served"), "alice", "s3cret"), sha);
    }

    private GitRunner BridgedRunner(AskpassServer askpass) =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = _environment.Runner.Options.Isolation,
                AskpassExecutable = HostExe,
                AskpassPipeName = askpass.PipeName,
            }
        );

    [Fact]
    public async Task Git_prompts_through_the_bridge_and_authenticates()
    {
        var (server, sha) = await ServeAsync();
        await using var _ = server;
        var prompt = new ScriptedPrompt(request => Alice(request, "s3cret"));
        await using var askpass = new AskpassServer(prompt);
        askpass.Start();
        using var timeout = new CancellationTokenSource(RunTimeout);

        var result = await BridgedRunner(askpass)
            .RunAsync(
                new GitInvocation(_environment.Root, ["ls-remote", server.Url("repo.git")]) { OperationId = "op-e2e" },
                timeout.Token
            )
            .WaitAsync(RunTimeout);

        Assert.True(result.Success, result.StandardError);
        Assert.Contains($"{sha}\trefs/heads/main", result.OutputText);
        Assert.Equal(
            new[] { CredentialPromptKind.Username, CredentialPromptKind.Password },
            prompt.Received.Select(received => received.Kind)
        );
        Assert.All(prompt.Received, received => Assert.Equal("op-e2e", received.OperationId));
        Assert.True(server.AuthorizedRequests > 0);
    }

    [Fact]
    public async Task A_fetch_through_the_bridge_downloads_the_commit()
    {
        var (server, sha) = await ServeAsync();
        await using var _ = server;
        await using var askpass = new AskpassServer(new ScriptedPrompt(request => Alice(request, "s3cret")));
        askpass.Start();
        using var timeout = new CancellationTokenSource(RunTimeout);
        var runner = BridgedRunner(askpass);
        var local = await _environment.InitRepositoryAsync("local");
        await _environment.GitAsync(local, "remote", "add", "origin", server.Url("repo.git"));
        var open = await RepositoryLocator.OpenAsync(runner, local, timeout.Token).WaitAsync(RunTimeout);
        Assert.True(open.Success, open.Message);

        var result = await GitRemoteOperations
            .FetchAsync(runner, open.Layout, new FetchRequest { Remote = "origin" }, null, timeout.Token)
            .WaitAsync(RunTimeout);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(sha, await _environment.GitAsync(local, "rev-parse", "origin/main"));
    }

    [Fact]
    public async Task A_wrong_password_and_a_cancelled_prompt_are_authentication_failures()
    {
        var (server, _) = await ServeAsync();
        await using var __ = server;
        await using var wrong = new AskpassServer(new ScriptedPrompt(request => Alice(request, "wrong")));
        await using var cancelled = new AskpassServer(new ScriptedPrompt(_ => null));
        wrong.Start();
        cancelled.Start();
        var invocation = new GitInvocation(_environment.Root, ["ls-remote", server.Url("repo.git")]);
        using var timeout = new CancellationTokenSource(RunTimeout);

        var rejected = GitOperationResult.From(
            await BridgedRunner(wrong).RunAsync(invocation, timeout.Token).WaitAsync(RunTimeout)
        );
        var abandoned = GitOperationResult.From(
            await BridgedRunner(cancelled).RunAsync(invocation, timeout.Token).WaitAsync(RunTimeout)
        );
        var unbridged = GitOperationResult.From(
            await _environment.Runner.RunAsync(invocation, timeout.Token).WaitAsync(RunTimeout)
        );

        Assert.Equal(GitErrorKind.AuthenticationFailed, rejected.Error);
        Assert.Contains("Authentication failed", rejected.Run.StandardError);
        Assert.Equal(GitErrorKind.AuthenticationFailed, abandoned.Error);
        Assert.Equal(GitErrorKind.AuthenticationFailed, unbridged.Error);
        Assert.Contains("terminal prompts disabled", unbridged.Run.StandardError);
    }

    public void Dispose() => _environment.Dispose();
}
