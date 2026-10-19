using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitEditorEnvironmentTests
{
    private static readonly GitRunnerOptions Bridged = new()
    {
        EditorExecutable = @"C:\Program Files\It's Host\Host.exe",
        EditorPipeName = "pipe-7",
    };

    private static Dictionary<string, string?> Apply(GitRunnerOptions options, bool useEditor)
    {
        var environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["PATH"] = @"C:\tools" };
        GitEnvironment.Apply(environment, options, isRead: false, "op-1", useEditor);
        return environment;
    }

    [Fact]
    public void Without_an_editor_bridge_git_never_opens_an_editor()
    {
        var environment = Apply(new GitRunnerOptions(), useEditor: true);

        Assert.Equal("true", environment["GIT_EDITOR"]);
        Assert.Equal("true", environment["GIT_SEQUENCE_EDITOR"]);
        Assert.False(environment.ContainsKey(GitEnvironment.EditorPipeVariable));
    }

    [Fact]
    public void A_run_that_did_not_opt_in_keeps_the_accepting_editor_even_with_a_bridge()
    {
        var environment = Apply(Bridged, useEditor: false);

        Assert.Equal("true", environment["GIT_EDITOR"]);
        Assert.Equal("true", environment["GIT_SEQUENCE_EDITOR"]);
        Assert.False(environment.ContainsKey(GitEnvironment.EditorPipeVariable));
    }

    [Fact]
    public void An_opted_in_run_points_both_editors_at_the_quoted_executable_with_the_marker()
    {
        var environment = Apply(Bridged, useEditor: true);

        Assert.Equal(@"'C:\Program Files\It'\''s Host\Host.exe' --darkraise-editor", environment["GIT_EDITOR"]);
        Assert.Equal(environment["GIT_EDITOR"], environment["GIT_SEQUENCE_EDITOR"]);
        Assert.Equal("pipe-7", environment[GitEnvironment.EditorPipeVariable]);
        Assert.Equal("--darkraise-editor", GitEnvironment.EditorArgument);
    }

    [Fact]
    public void An_editor_without_a_pipe_sets_no_pipe_variable()
    {
        var environment = Apply(new GitRunnerOptions { EditorExecutable = @"C:\Apps\Host.exe" }, useEditor: true);

        Assert.Equal(@"'C:\Apps\Host.exe' --darkraise-editor", environment["GIT_EDITOR"]);
        Assert.False(environment.ContainsKey(GitEnvironment.EditorPipeVariable));
    }
}
