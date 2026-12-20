using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitEnvironmentTests
{
    private static Dictionary<string, string?> Inherited() =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["PATH"] = @"C:\tools",
            ["GIT_DIR"] = @"C:\elsewhere\.git",
            ["GIT_WORK_TREE"] = @"C:\elsewhere",
            ["GIT_INDEX_FILE"] = "index.other",
            ["GIT_NAMESPACE"] = "ns",
            ["GIT_OBJECT_DIRECTORY"] = @"C:\objects",
            ["GIT_ALTERNATE_OBJECT_DIRECTORIES"] = @"C:\alt",
            ["GIT_COMMON_DIR"] = @"C:\common",
            ["LANGUAGE"] = "vi",
            ["GIT_OPTIONAL_LOCKS"] = "1",
        };

    private static string UnusedHome => Path.Combine(Path.GetTempPath(), "darkraise-unused-home");

    [Fact]
    public void Apply_removes_repository_overrides_and_keeps_everything_else()
    {
        var environment = Inherited();

        GitEnvironment.Apply(environment, new GitRunnerOptions(), isRead: true, "op-1");

        foreach (
            var name in new[]
            {
                "GIT_DIR",
                "GIT_WORK_TREE",
                "GIT_INDEX_FILE",
                "GIT_NAMESPACE",
                "GIT_OBJECT_DIRECTORY",
                "GIT_ALTERNATE_OBJECT_DIRECTORIES",
                "GIT_COMMON_DIR",
                "LANGUAGE",
            }
        )
            Assert.False(environment.ContainsKey(name), name);
        Assert.Equal(@"C:\tools", environment["PATH"]);
    }

    [Fact]
    public void Apply_replaces_the_inherited_index_file_with_the_named_one()
    {
        var environment = Inherited();

        GitEnvironment.Apply(environment, new GitRunnerOptions(), isRead: true, "op-1", indexFile: @"C:\temp\index.copy");

        Assert.Equal(@"C:\temp\index.copy", environment["GIT_INDEX_FILE"]);
        Assert.False(environment.ContainsKey("GIT_DIR"));
    }

    [Fact]
    public void Apply_sets_the_baseline_variables()
    {
        var environment = Inherited();

        GitEnvironment.Apply(environment, new GitRunnerOptions(), isRead: true, "op-1");

        Assert.Equal("C.UTF-8", environment["LC_ALL"]);
        Assert.Equal("0", environment["GIT_TERMINAL_PROMPT"]);
        Assert.Equal("true", environment["GIT_EDITOR"]);
        Assert.Equal("true", environment["GIT_SEQUENCE_EDITOR"]);
        Assert.Equal("op-1", environment[GitEnvironment.OperationIdVariable]);
    }

    [Fact]
    public void Reads_disable_optional_locks_and_writes_keep_the_inherited_value()
    {
        var read = Inherited();
        var write = Inherited();
        var writeWithoutValue = Inherited();
        writeWithoutValue.Remove("GIT_OPTIONAL_LOCKS");

        GitEnvironment.Apply(read, new GitRunnerOptions(), isRead: true, "op-1");
        GitEnvironment.Apply(write, new GitRunnerOptions(), isRead: false, "op-2");
        GitEnvironment.Apply(writeWithoutValue, new GitRunnerOptions(), isRead: false, "op-3");

        Assert.Equal("0", read["GIT_OPTIONAL_LOCKS"]);
        Assert.Equal("1", write["GIT_OPTIONAL_LOCKS"]);
        Assert.False(writeWithoutValue.ContainsKey("GIT_OPTIONAL_LOCKS"));
    }

    [Fact]
    public void Askpass_variables_are_set_only_when_configured()
    {
        var plain = Inherited();
        var bridged = Inherited();
        var options = new GitRunnerOptions { AskpassExecutable = @"C:\Apps\Host.exe", AskpassPipeName = "pipe-123" };

        GitEnvironment.Apply(plain, new GitRunnerOptions(), isRead: true, "op-1");
        GitEnvironment.Apply(bridged, options, isRead: true, "op-2");

        Assert.False(plain.ContainsKey("GIT_ASKPASS"));
        Assert.False(plain.ContainsKey("SSH_ASKPASS"));
        Assert.Equal(@"C:\Apps\Host.exe", bridged["GIT_ASKPASS"]);
        Assert.Equal(@"C:\Apps\Host.exe", bridged["SSH_ASKPASS"]);
        Assert.Equal("force", bridged["SSH_ASKPASS_REQUIRE"]);
        Assert.Equal("1", bridged["DISPLAY"]);
        Assert.Equal("pipe-123", bridged[GitEnvironment.AskpassPipeVariable]);
    }

    [Theory]
    [InlineData(@"C:\Apps\Host.exe", null)]
    [InlineData(@"C:\Apps\Host.exe", "")]
    [InlineData(null, "pipe-123")]
    [InlineData("", "pipe-123")]
    public void Askpass_variables_are_not_set_from_half_a_configuration(string? executable, string? pipeName)
    {
        var environment = Inherited();
        var options = new GitRunnerOptions { AskpassExecutable = executable, AskpassPipeName = pipeName };

        GitEnvironment.Apply(environment, options, isRead: true, "op-1");

        foreach (var name in new[] { "GIT_ASKPASS", "SSH_ASKPASS", "SSH_ASKPASS_REQUIRE", "DISPLAY" })
            Assert.False(environment.ContainsKey(name), name);
        Assert.False(environment.ContainsKey(GitEnvironment.AskpassPipeVariable));
    }

    [Fact]
    public void Isolation_points_config_and_identity_at_the_test_home()
    {
        var environment = Inherited();
        var options = new GitRunnerOptions { Isolation = new GitIsolation(UnusedHome) };

        GitEnvironment.Apply(environment, options, isRead: false, "op-1");

        Assert.Equal(UnusedHome, environment["HOME"]);
        Assert.Equal(Path.Combine(UnusedHome, ".gitconfig"), environment["GIT_CONFIG_GLOBAL"]);
        Assert.Equal("1", environment["GIT_CONFIG_NOSYSTEM"]);
        Assert.Equal("Darkraise Test", environment["GIT_AUTHOR_NAME"]);
        Assert.Equal("test@darkraise.invalid", environment["GIT_AUTHOR_EMAIL"]);
        Assert.Equal("Darkraise Test", environment["GIT_COMMITTER_NAME"]);
        Assert.Equal("test@darkraise.invalid", environment["GIT_COMMITTER_EMAIL"]);
    }

    [Fact]
    public void Isolated_and_non_interactive_runs_drop_inherited_askpass_programs_unless_the_bridge_is_configured()
    {
        var isolated = Inherited();
        var nonInteractive = Inherited();
        var bridged = Inherited();
        var unisolated = Inherited();
        foreach (var environment in new[] { isolated, nonInteractive, bridged, unisolated })
        {
            environment["GIT_ASKPASS"] = @"C:\owner\askpass.exe";
            environment["SSH_ASKPASS"] = @"C:\owner\git-askpass.exe";
            environment["SSH_ASKPASS_REQUIRE"] = "prefer";
        }
        var bridge = new GitRunnerOptions
        {
            Isolation = new GitIsolation(UnusedHome),
            AskpassExecutable = @"C:\Apps\Host.exe",
            AskpassPipeName = "pipe-123",
        };

        GitEnvironment.Apply(isolated, new GitRunnerOptions { Isolation = new GitIsolation(UnusedHome) }, isRead: true, "op-1");
        GitEnvironment.Apply(nonInteractive, new GitRunnerOptions { NonInteractive = true }, isRead: true, "op-4");
        GitEnvironment.Apply(bridged, bridge, isRead: true, "op-2");
        GitEnvironment.Apply(unisolated, new GitRunnerOptions(), isRead: true, "op-3");

        foreach (var name in new[] { "GIT_ASKPASS", "SSH_ASKPASS", "SSH_ASKPASS_REQUIRE" })
        {
            Assert.False(isolated.ContainsKey(name), name);
            Assert.False(nonInteractive.ContainsKey(name), "non-interactive " + name);
        }
        Assert.Equal(@"C:\Apps\Host.exe", bridged["GIT_ASKPASS"]);
        Assert.Equal(@"C:\Apps\Host.exe", bridged["SSH_ASKPASS"]);
        Assert.Equal("force", bridged["SSH_ASKPASS_REQUIRE"]);
        Assert.Equal(@"C:\owner\git-askpass.exe", unisolated["SSH_ASKPASS"]);
    }

    [Fact]
    public void BuildArguments_prefixes_the_baseline_flags_for_reads()
    {
        var arguments = GitEnvironment.BuildArguments(["status"], isRead: true, isolation: null);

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
                "status",
            },
            arguments
        );
    }

    [Fact]
    public void BuildArguments_disables_auto_gc_for_writes()
    {
        var arguments = GitEnvironment.BuildArguments(["commit"], isRead: false, isolation: null);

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
                "commit",
            },
            arguments
        );
    }

    [Fact]
    public void BuildArguments_adds_isolation_config_before_the_command()
    {
        var arguments = GitEnvironment.BuildArguments(["init"], isRead: true, new GitIsolation(UnusedHome));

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
                "core.autocrlf=false",
                "-c",
                "commit.gpgsign=false",
                "-c",
                "init.defaultBranch=main",
                "-c",
                "protocol.file.allow=always",
                "init",
            },
            arguments
        );
    }
}
