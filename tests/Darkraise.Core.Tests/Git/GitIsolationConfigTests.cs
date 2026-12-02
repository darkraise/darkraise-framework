using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitIsolationConfigTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private static string UnusedHome => Path.Combine(Path.GetTempPath(), "darkraise-unused-home");

    [Fact]
    public void Extra_config_follows_the_fixed_isolation_settings()
    {
        var isolation = new GitIsolation(UnusedHome) { ExtraConfig = ["core.autocrlf=true", "user.useConfigOnly=true"] };

        var arguments = GitEnvironment.BuildArguments(["status"], isRead: true, isolation);

        Assert.Equal(
            new[] { "-c", "protocol.file.allow=always", "-c", "core.autocrlf=true", "-c", "user.useConfigOnly=true", "status" },
            arguments.Skip(arguments.Count - 7)
        );
    }

    [Fact]
    public void Isolation_has_no_extra_config_by_default()
    {
        Assert.Empty(new GitIsolation(UnusedHome).ExtraConfig);
    }

    [Fact]
    public async Task Extra_config_overrides_the_isolation_defaults()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var overriding = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = new GitIsolation(_environment.Home) { ExtraConfig = ["core.autocrlf=true"] } }
        );

        var plain = await _environment.Runner.RunAsync(new GitInvocation(repository, ["config", "--get", "core.autocrlf"]));
        var overridden = await overriding.RunAsync(new GitInvocation(repository, ["config", "--get", "core.autocrlf"]));

        Assert.Equal("false", plain.OutputText.Trim());
        Assert.Equal("true", overridden.OutputText.Trim());
    }

    public void Dispose() => _environment.Dispose();
}
