using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitEditorOptInTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private GitRunner BridgedRunner() =>
        new(
            _environment.Runner.Git,
            new GitRunnerOptions
            {
                Isolation = _environment.Runner.Options.Isolation,
                EditorExecutable = @"C:\Apps\Host.exe",
                EditorPipeName = "pipe-7",
            }
        );

    private static async Task<string> VariableAsync(GitRunner runner, string repository, string name, bool useEditor)
    {
        var result = await runner.RunAsync(new GitInvocation(repository, ["var", name]) { UseEditor = useEditor });
        Assert.True(result.Success, result.StandardError);
        return result.OutputText.Trim();
    }

    [Fact]
    public void Invocations_do_not_use_the_editor_unless_asked()
    {
        Assert.False(new GitInvocation(_environment.Root, ["status"]).UseEditor);
    }

    [Fact]
    public async Task Git_sees_the_bridge_only_in_a_run_that_opted_in()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var runner = BridgedRunner();

        var editor = await VariableAsync(runner, repository, "GIT_EDITOR", useEditor: true);
        var sequence = await VariableAsync(runner, repository, "GIT_SEQUENCE_EDITOR", useEditor: true);
        var other = await VariableAsync(runner, repository, "GIT_EDITOR", useEditor: false);
        var otherSequence = await VariableAsync(runner, repository, "GIT_SEQUENCE_EDITOR", useEditor: false);

        Assert.Equal(@"'C:\Apps\Host.exe' --darkraise-editor", editor);
        Assert.Equal(@"'C:\Apps\Host.exe' --darkraise-editor", sequence);
        Assert.Equal(("true", "true"), (other, otherSequence));
    }

    [Fact]
    public async Task Opting_in_without_a_bridge_keeps_the_accepting_editor()
    {
        var repository = await _environment.InitRepositoryAsync("repo");

        Assert.Equal("true", await VariableAsync(_environment.Runner, repository, "GIT_EDITOR", useEditor: true));
    }

    public void Dispose() => _environment.Dispose();
}
