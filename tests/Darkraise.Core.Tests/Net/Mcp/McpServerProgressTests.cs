using System.IO.Pipelines;
using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Net.Mcp;
using Darkraise.Tests.Net.JsonRpc;

namespace Darkraise.Tests.Net.Mcp;

public sealed class McpServerProgressTests
{
    [Fact]
    public async Task A_call_cancelled_while_it_reports_progress_leaves_no_half_message()
    {
        var server = new McpServer(new McpServerInfo("test", "1"));
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.AddTool(
            new McpTool(
                "work",
                "Reports progress.",
                new JsonObject { ["type"] = "object" },
                async (_, context) =>
                {
                    try
                    {
                        await context.ReportProgressAsync(1);
                    }
                    catch (OperationCanceledException)
                    {
                        cancelled.TrySetResult();
                        throw;
                    }
                    return McpToolResult.FromText("late");
                }
            )
        );
        var input = new Pipe();
        using var output = new HeldOutputStream();
        var run = server.RunAsync(input.Reader.AsStream(), output, TestTimeout.Token);

        await WriteLineAsync(
            input,
            """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"work","_meta":{"progressToken":"p"}}}"""
        );
        await output.Held;
        await WriteLineAsync(input, """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":7}}""");
        await cancelled.Task.WaitAsync(TestTimeout.Token);
        await WriteLineAsync(input, """{"jsonrpc":"2.0","id":8,"method":"ping"}""");
        output.Release();
        await input.Writer.CompleteAsync();
        await run.Limited();

        var messages = output.Messages();
        Assert.Equal(2, messages.Length);
        Assert.Equal("notifications/progress", messages[0]["method"]!.GetValue<string>());
        Assert.Equal(8, messages[1]["id"]!.GetValue<int>());
    }

    [Fact]
    public async Task Progress_of_a_call_that_has_finished_is_not_sent()
    {
        var server = new McpServer(new McpServerInfo("test", "1"));
        McpToolContext? kept = null;
        server.AddTool(
            new McpTool(
                "work",
                "Keeps its context.",
                new JsonObject { ["type"] = "object" },
                async (_, context) =>
                {
                    kept = context;
                    await context.ReportProgressAsync(1);
                    return McpToolResult.FromText("done");
                }
            )
        );
        var input = new Pipe();
        var output = new Pipe();
        var run = server.RunAsync(input.Reader.AsStream(), output.Writer.AsStream(), TestTimeout.Token);
        using var lines = new StreamReader(output.Reader.AsStream());

        await WriteLineAsync(
            input,
            """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"work","_meta":{"progressToken":"p"}}}"""
        );
        Assert.Contains("notifications/progress", await lines.ReadLineAsync(TestTimeout.Token));
        Assert.Contains("done", await lines.ReadLineAsync(TestTimeout.Token));
        await kept!.ReportProgressAsync(2);
        await WriteLineAsync(input, """{"jsonrpc":"2.0","id":8,"method":"ping"}""");

        Assert.Contains("\"id\":8", await lines.ReadLineAsync(TestTimeout.Token));
        await input.Writer.CompleteAsync();
        await run.Limited();
    }

    [Fact]
    public async Task A_host_stops_a_server_that_nobody_asks_with_its_token()
    {
        var server = new McpServer(new McpServerInfo("test", "1"));
        using var host = new CancellationTokenSource();
        var run = server.RunAsync(new Pipe().Reader.AsStream(), Stream.Null, host.Token);
        Assert.False(run.IsCompleted);

        await host.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.Limited());
    }

    private static async Task WriteLineAsync(Pipe pipe, string line) =>
        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));
}
