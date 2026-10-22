using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitNonInteractiveTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Fact]
    public void Runs_are_interactive_by_default()
    {
        Assert.False(new GitRunnerOptions().NonInteractive);
    }

    [Fact]
    public void A_non_interactive_run_tells_credential_manager_never_to_prompt()
    {
        var plain = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var quiet = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        GitEnvironment.Apply(plain, new GitRunnerOptions(), isRead: false, "op-1");
        GitEnvironment.Apply(quiet, new GitRunnerOptions { NonInteractive = true }, isRead: false, "op-2");

        Assert.False(plain.ContainsKey("GCM_INTERACTIVE"));
        Assert.Equal("never", quiet["GCM_INTERACTIVE"]);
        Assert.Equal("0", quiet["GIT_TERMINAL_PROMPT"]);
    }

    public void Dispose() => _environment.Dispose();
}
