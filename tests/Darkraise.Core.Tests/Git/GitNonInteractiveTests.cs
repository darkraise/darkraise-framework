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

    [Fact]
    public void A_non_interactive_run_turns_off_interactive_credentials_before_the_command()
    {
        var plain = GitEnvironment.BuildArguments(["fetch"], isRead: false, isolation: null);
        var quiet = GitEnvironment.BuildArguments(["fetch"], isRead: false, isolation: null, nonInteractive: true);

        Assert.DoesNotContain("credential.interactive=false", plain);
        Assert.Equal(
            new[]
            {
                "--no-pager",
                "-c",
                "core.quotepath=off",
                "-c",
                "color.ui=never",
                "-c",
                "i18n.logOutputEncoding=utf-8",
                "-c",
                "gc.auto=0",
                "-c",
                "credential.interactive=false",
                "-c",
                "core.askPass=",
                "fetch",
            },
            quiet
        );
    }

    [Fact]
    public async Task The_runner_hands_the_setting_to_git_only_when_asked()
    {
        var quiet = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, NonInteractive = true }
        );

        var plain = await _environment.Runner.RunAsync(
            new GitInvocation(_environment.Root, ["config", "--get", "credential.interactive"])
        );
        var set = await quiet.RunAsync(new GitInvocation(_environment.Root, ["config", "--get", "credential.interactive"]));

        Assert.Equal(1, plain.ExitCode);
        Assert.Equal("false", set.OutputText.Trim());
    }

    // git asks GIT_ASKPASS, then core.askPass, then SSH_ASKPASS before it honours GIT_TERMINAL_PROMPT, and Apply
    // removes only the environment variables. A git that knows credential.interactive skips askpass on its own, so
    // this fails only on an older git.
    [Fact]
    public async Task A_non_interactive_run_never_starts_an_askpass_program_named_in_config()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var askpass = Path.Combine(_environment.Root, "askpass-" + Guid.NewGuid().ToString("N"));
        await _environment.GitAsync(repository, "config", "core.askPass", askpass);
        var quiet = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, NonInteractive = true }
        );

        var result = await quiet.RunAsync(
            new GitInvocation(repository, ["credential", "fill"])
            {
                StandardInput = "protocol=https\nhost=example.invalid\n\n"u8.ToArray(),
                Timeout = TimeSpan.FromSeconds(60),
            }
        );

        Assert.False(result.Success);
        Assert.DoesNotContain(Path.GetFileName(askpass), result.StandardError, StringComparison.Ordinal);
    }

    public void Dispose() => _environment.Dispose();
}
