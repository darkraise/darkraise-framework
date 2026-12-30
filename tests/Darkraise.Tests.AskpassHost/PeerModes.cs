using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Net.JsonRpc;
using Darkraise.Net.Mcp;
using Microsoft.Win32.SafeHandles;

/// <summary>The other side of the tests that need a second program speaking over its standard streams.</summary>
internal static class PeerModes
{
    /// <summary>What the program returns when it did not end by itself in time.</summary>
    private const int Overdue = 3;

    /// <summary>Runs the mode that <paramref name="args"/> name, or returns <see langword="null"/> when they name none.</summary>
    public static async Task<int?> RunAsync(string[] args)
    {
        if (args is not ["mcp" or "rpc"])
            return null;

        // Whatever a test does or leaves undone, no program stays behind.
        using var limit = new Timer(_ => Environment.Exit(Overdue), null, TimeSpan.FromMinutes(1), Timeout.InfiniteTimeSpan);
        await (args[0] == "mcp" ? CreateServer().RunStdioAsync() : RunRpcAsync());
        return 0;
    }

    private static McpServer CreateServer()
    {
        var server = new McpServer(new McpServerInfo("peer", "1"));
        Add(
            "echo",
            async (arguments, context) =>
            {
                await context.ReportProgressAsync(1);
                return McpToolResult.FromJson(arguments);
            }
        );
        Add(
            "print",
            (_, _) =>
            {
                Console.WriteLine("printed by a tool");
                Console.Out.Write("and ");
                Console.WriteLine("once more");
                return Task.FromResult(McpToolResult.FromText("done"));
            }
        );
        // No pipe holds one of its reports, so it waits in the middle of the first until the client reads.
        Add(
            "report",
            async (_, context) =>
            {
                var large = new string('x', 1024 * 1024);
                try
                {
                    for (var step = 1; ; step++)
                        await context.ReportProgressAsync(step, message: large);
                }
                catch (OperationCanceledException)
                {
                    WriteErrorLinePastTheConsole("cancelled");
                    throw;
                }
            }
        );
        Add(
            "wait",
            async (_, context) =>
            {
                Console.Error.WriteLine("waiting");
                await Task.Delay(Timeout.Infinite, context.CancellationToken);
                return McpToolResult.FromText("late");
            }
        );
        return server;

        void Add(string name, Func<JsonObject, McpToolContext, Task<McpToolResult>> handler) =>
            server.AddTool(new McpTool(name, $"The tool {name}.", new JsonObject { ["type"] = "object" }, handler));
    }

    /// <summary>
    /// Writes to standard error also while a write to standard output is stuck. Outside Windows .NET's console takes one
    /// lock for both, so there <see cref="Console.Error"/> waits until somebody reads the output.
    /// </summary>
    private static void WriteErrorLinePastTheConsole(string line)
    {
        if (OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine(line);
            return;
        }
        using var handle = new SafeFileHandle(2, ownsHandle: false);
        using var error = new FileStream(handle, FileAccess.Write, bufferSize: 0);
        error.Write(Encoding.UTF8.GetBytes(line + "\n"));
    }

    /// <summary>A server that asks for its settings while it handles the notification that the client is ready.</summary>
    private static async Task RunRpcAsync()
    {
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        using var connection = new JsonRpcConnection(input, output, JsonRpcFraming.ContentLength);
        JsonNode? settings = null;
        connection.OnNotification(
            "ready",
            async (_, token) => settings = await connection.SendRequestAsync("settings", null, token)
        );
        connection.OnRequest("report", (_, _) => Task.FromResult(settings?.DeepClone()));
        await connection.RunAsync();
    }
}
