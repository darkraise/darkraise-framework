using System.Text;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class GitOperationIdTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // Prints the operation id git's own environment carries, so the test sees what an askpass helper would.
    private GitInvocation PrintOperationId(string? operationId) =>
        new(_environment.Root, ["-c", "alias.opid=!printf '%s' \"$DARKRAISE_GIT_OPERATION_ID\"", "opid"])
        {
            OperationId = operationId,
        };

    [Fact]
    public async Task A_given_operation_id_reaches_git_and_the_result()
    {
        var result = await _environment.Runner.RunAsync(PrintOperationId("op-42"));

        Assert.True(result.Success, result.StandardError);
        Assert.Equal("op-42", result.OutputText);
        Assert.Equal("op-42", result.OperationId);
    }

    [Fact]
    public async Task A_missing_operation_id_is_generated_per_run()
    {
        var first = await _environment.Runner.RunAsync(PrintOperationId(null));
        var second = await _environment.Runner.RunAsync(PrintOperationId(null));

        Assert.Matches("^[0-9a-f]{32}$", first.OperationId);
        Assert.Equal(first.OperationId, first.OutputText);
        Assert.Equal(second.OperationId, second.OutputText);
        Assert.NotEqual(first.OperationId, second.OperationId);
    }

    [Fact]
    public async Task An_empty_operation_id_is_treated_as_absent()
    {
        var result = await _environment.Runner.RunAsync(PrintOperationId(""));

        Assert.True(result.Success, result.StandardError);
        Assert.False(string.IsNullOrEmpty(result.OperationId));
        Assert.Equal(result.OperationId, result.OutputText);
    }

    [Fact]
    public async Task A_started_process_carries_its_operation_id_to_completion()
    {
        await using var process = _environment.Runner.Start(PrintOperationId("op-stream"));
        using var reader = new StreamReader(process.StandardOutput, Encoding.UTF8);

        var printed = await reader.ReadToEndAsync();
        var result = await process.Completion;

        Assert.Equal("op-stream", printed);
        Assert.Equal("op-stream", result.OperationId);
    }

    [Fact]
    public void Results_built_by_hand_have_an_empty_operation_id()
    {
        var result = new GitRunResult(["status"], 0, [], "", TimeSpan.Zero);

        Assert.Equal("", result.OperationId);
    }

    public void Dispose() => _environment.Dispose();
}
