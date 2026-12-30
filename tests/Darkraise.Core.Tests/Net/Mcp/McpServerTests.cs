using System.IO.Pipelines;
using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Net.Mcp;
using Darkraise.Tests.Net.JsonRpc;

namespace Darkraise.Tests.Net.Mcp;

public sealed class McpServerTests
{
    private const string ModernMeta =
        "\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\",\"io.modelcontextprotocol/clientCapabilities\":{}}";

    [Fact]
    public async Task Initialize_AnswersWithTheClientsRevisionWhenSupportedAndTheLatestHandshakeRevisionOtherwise()
    {
        var replies = await ExchangeAsync(
            CreateServer(),
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{}}}",
            "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2099-01-01\",\"capabilities\":{}}}",
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"ping\"}"
        );

        var first = Reply(replies, 1)["result"]!;
        Assert.Equal("2025-06-18", first["protocolVersion"]!.GetValue<string>());
        Assert.Equal("test", first["serverInfo"]!["name"]!.GetValue<string>());
        Assert.Equal("Test", first["serverInfo"]!["title"]!.GetValue<string>());
        Assert.Equal("1.2.3", first["serverInfo"]!["version"]!.GetValue<string>());
        Assert.Equal("Call echo.", first["instructions"]!.GetValue<string>());
        Assert.NotNull(first["capabilities"]!["tools"]);
        Assert.Null(first["capabilities"]!["resources"]);
        Assert.Equal(
            McpServer.LatestHandshakeProtocolVersion,
            Reply(replies, 2)["result"]!["protocolVersion"]!.GetValue<string>()
        );
        Assert.Empty(Reply(replies, 3)["result"]!.AsObject());
    }

    [Fact]
    public async Task ToolsList_DescribesEveryToolInOrder()
    {
        var replies = await ExchangeAsync(
            CreateServer(),
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\",\"params\":{\"cursor\":\"ignored\"}}"
        );

        var tools = Reply(replies, 1)["result"]!["tools"]!.AsArray();
        Assert.Equal(new[] { "echo", "fail", "image" }, tools.Select(tool => tool!["name"]!.GetValue<string>()).ToArray());
        Assert.Equal("Echo", tools[0]!["title"]!.GetValue<string>());
        Assert.Equal("Echoes text.", tools[0]!["description"]!.GetValue<string>());
        Assert.Equal("object", tools[0]!["inputSchema"]!["type"]!.GetValue<string>());
        Assert.True(tools[0]!["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        Assert.Null(tools[1]!["annotations"]);
    }

    [Fact]
    public async Task ToolsCall_ReturnsContentStructuredContentAndProgress()
    {
        var replies = await ExchangeAsync(
            CreateServer(),
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":{\"text\":\"hi\"},\"_meta\":{\"progressToken\":\"p\"}}}"
        );

        var progress = Assert.Single(replies, reply => reply["method"]?.GetValue<string>() == "notifications/progress")[
            "params"
        ]!;
        Assert.Equal("p", progress["progressToken"]!.GetValue<string>());
        Assert.Equal(1, progress["progress"]!.GetValue<double>());
        Assert.Equal(2, progress["total"]!.GetValue<double>());
        Assert.Equal("half", progress["message"]!.GetValue<string>());

        var result = Reply(replies, 1)["result"]!;
        Assert.False(result["isError"]!.GetValue<bool>());
        Assert.Equal("{\"echo\":\"hi\"}", result["content"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("hi", result["structuredContent"]!["echo"]!.GetValue<string>());
        Assert.Null(result["resultType"]);
    }

    [Fact]
    public async Task ToolsCall_WithoutArgumentsOrProgressTokenPassesAnEmptyObjectAndSendsNoProgress()
    {
        var replies = await ExchangeAsync(
            CreateServer(),
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\"}}"
        );

        Assert.Single(replies);
        Assert.Equal("{\"echo\":null}", Reply(replies, 1)["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task ToolsCall_TurnsAHandlerExceptionIntoAnErrorResultAndAnUnknownToolIntoAProtocolError()
    {
        var replies = await ExchangeAsync(
            CreateServer(),
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"fail\"}}",
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"missing\"}}",
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":[1]}}"
        );

        var failed = Reply(replies, 1)["result"]!;
        Assert.True(failed["isError"]!.GetValue<bool>());
        Assert.Equal("kaboom", failed["content"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(-32602, Reply(replies, 2)["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, Reply(replies, 3)["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task ToolsCall_SendsImagesAsBase64()
    {
        var replies = await ExchangeAsync(
            CreateServer(),
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"image\"}}"
        );

        var block = Reply(replies, 1)["result"]!["content"]![0]!;
        Assert.Equal("image", block["type"]!.GetValue<string>());
        Assert.Equal("AQID", block["data"]!.GetValue<string>());
        Assert.Equal("image/png", block["mimeType"]!.GetValue<string>());
    }

    [Fact]
    public async Task Cancelled_CancelsTheRunningCallAndSendsNoResponse()
    {
        var server = new McpServer(new McpServerInfo("test", "1"));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.AddTool(
            new McpTool(
                "wait",
                "Waits.",
                new JsonObject { ["type"] = "object" },
                async (_, context) =>
                {
                    started.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, context.CancellationToken);
                    }
                    finally
                    {
                        cancelled.TrySetResult();
                    }
                    return McpToolResult.FromText("late");
                }
            )
        );
        var input = new Pipe();
        using var output = new MemoryStream();
        var run = server.RunAsync(input.Reader.AsStream(), output, TestTimeout.Token);

        await WriteLineAsync(input, "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"wait\"}}");
        await started.Task.WaitAsync(TestTimeout.Token);
        await WriteLineAsync(
            input,
            "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":7,\"reason\":\"user\"}}"
        );
        await cancelled.Task.WaitAsync(TestTimeout.Token);
        await WriteLineAsync(input, "{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"ping\"}");
        await input.Writer.CompleteAsync();
        await run;

        var replies = Parse(output);
        Assert.Equal(8, Assert.Single(replies)["id"]!.GetValue<int>());
    }

    [Fact]
    public async Task ModernRequest_IsServedStatelesslyWithResultTypeAndServerInfo()
    {
        var replies = await ExchangeAsync(
            CreateServer(),
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"server/discover\",\"params\":{" + ModernMeta + "}}",
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\",\"params\":{" + ModernMeta + "}}",
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\"," + ModernMeta + "}}",
            "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"server/discover\"}"
        );

        var discover = Reply(replies, 1)["result"]!;
        Assert.Equal("complete", discover["resultType"]!.GetValue<string>());
        Assert.Equal(McpServer.ModernProtocolVersion, discover["supportedVersions"]![0]!.GetValue<string>());
        Assert.NotNull(discover["capabilities"]!["tools"]);
        Assert.Equal("test", discover["_meta"]!["io.modelcontextprotocol/serverInfo"]!["name"]!.GetValue<string>());
        Assert.Equal(0, discover["ttlMs"]!.GetValue<int>());
        Assert.Equal("public", discover["cacheScope"]!.GetValue<string>());

        var list = Reply(replies, 2)["result"]!;
        Assert.Equal("complete", list["resultType"]!.GetValue<string>());
        Assert.NotNull(list["ttlMs"]);

        var call = Reply(replies, 3)["result"]!;
        Assert.Equal("complete", call["resultType"]!.GetValue<string>());
        Assert.Null(call["ttlMs"]);
        Assert.Equal(-32602, Reply(replies, 4)["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task ModernRequest_WithAnotherRevisionOrNoCapabilitiesIsRejected()
    {
        var replies = await ExchangeAsync(
            CreateServer(),
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\",\"params\":{\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"1900-01-01\",\"io.modelcontextprotocol/clientCapabilities\":{}}}}",
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\",\"params\":{\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\"}}}"
        );

        var error = Reply(replies, 1)["error"]!;
        Assert.Equal(McpServer.UnsupportedProtocolVersionCode, error["code"]!.GetValue<int>());
        Assert.Equal("1900-01-01", error["data"]!["requested"]!.GetValue<string>());
        Assert.Contains("2026-07-28", error["data"]!["supported"]!.AsArray().Select(version => version!.GetValue<string>()));
        Assert.Equal(-32602, Reply(replies, 2)["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task UnadvertisedLists_AreEmptyAndLoggingSetLevelIsAccepted()
    {
        var replies = await ExchangeAsync(
            CreateServer(),
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"resources/list\"}",
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"prompts/list\"}",
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"logging/setLevel\",\"params\":{\"level\":\"debug\"}}",
            "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"resources/templates/list\"}"
        );

        Assert.Empty(Reply(replies, 1)["result"]!["resources"]!.AsArray());
        Assert.Empty(Reply(replies, 2)["result"]!["prompts"]!.AsArray());
        Assert.Empty(Reply(replies, 3)["result"]!.AsObject());
        Assert.Empty(Reply(replies, 4)["result"]!["resourceTemplates"]!.AsArray());
    }

    [Fact]
    public void AddTool_RejectsInvalidAndDuplicateNames()
    {
        var server = CreateServer();
        static Task<McpToolResult> Handler(JsonObject arguments, McpToolContext context) =>
            Task.FromResult(McpToolResult.FromText("ok"));

        Assert.Throws<ArgumentException>(() => server.AddTool(new McpTool("has space", "", new JsonObject(), Handler)));
        Assert.Throws<ArgumentException>(() => server.AddTool(new McpTool("dot.name", "", new JsonObject(), Handler)));
        Assert.Throws<ArgumentException>(() => server.AddTool(new McpTool("", "", new JsonObject(), Handler)));
        Assert.Throws<ArgumentException>(() => server.AddTool(new McpTool(new string('a', 65), "", new JsonObject(), Handler)));
        Assert.Throws<ArgumentException>(() => server.AddTool(new McpTool("echo", "", new JsonObject(), Handler)));
        server.AddTool(new McpTool(new string('a', 64), "", new JsonObject(), Handler));
        server.AddTool(new McpTool("A_b-9", "", new JsonObject(), Handler));

        Assert.Equal(5, server.Tools.Count);
    }

    [Fact]
    public void ToolResult_FromJsonKeepsOnlyObjectsAsStructuredContent()
    {
        var fromObject = McpToolResult.FromJson(new JsonObject { ["a"] = 1 });
        var fromArray = McpToolResult.FromJson(new JsonArray(1, 2));
        var fromNull = McpToolResult.FromJson(null);

        Assert.Equal("{\"a\":1}", Assert.Single(fromObject.Content).TextValue);
        Assert.NotNull(fromObject.StructuredContent);
        Assert.Equal("[1,2]", Assert.Single(fromArray.Content).TextValue);
        Assert.Null(fromArray.StructuredContent);
        Assert.Equal("null", Assert.Single(fromNull.Content).TextValue);
        Assert.True(McpToolResult.FromText("bad", isError: true).IsError);
    }

    [Fact]
    public async Task ToolsCall_WhoseResultCannotBeWrittenIsAnsweredWithAnErrorAndTheServerGoesOn()
    {
        var server = CreateServer();
        server.AddTool(
            new McpTool(
                "ratio",
                "Divides by zero.",
                new JsonObject { ["type"] = "object" },
                (_, _) =>
                    Task.FromResult(
                        new McpToolResult
                        {
                            Content = [McpContent.Text("0/0")],
                            StructuredContent = new JsonObject { ["ratio"] = double.NaN },
                        }
                    )
            )
        );

        var replies = await ExchangeAsync(
            server,
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"ratio\"}}",
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}"
        );

        var error = Reply(replies, 1)["error"]!;
        Assert.Equal(-32603, error["code"]!.GetValue<int>());
        Assert.NotEqual("", error["message"]!.GetValue<string>());
        Assert.NotNull(Reply(replies, 2)["result"]);
    }

    private static McpServer CreateServer()
    {
        var server = new McpServer(new McpServerInfo("test", "1.2.3") { Title = "Test", Instructions = "Call echo." });
        var schema = new JsonObject { ["type"] = "object" };
        server.AddTool(
            new McpTool(
                "echo",
                "Echoes text.",
                schema,
                async (arguments, context) =>
                {
                    await context.ReportProgressAsync(1, 2, "half");
                    return McpToolResult.FromJson(new JsonObject { ["echo"] = arguments["text"]?.DeepClone() });
                }
            )
            {
                Title = "Echo",
                ReadOnly = true,
            }
        );
        server.AddTool(
            new McpTool(
                "fail",
                "Throws.",
                new JsonObject { ["type"] = "object" },
                (_, _) => throw new InvalidOperationException("kaboom")
            )
        );
        server.AddTool(
            new McpTool(
                "image",
                "Returns an image.",
                new JsonObject { ["type"] = "object" },
                (_, _) => Task.FromResult(new McpToolResult { Content = [McpContent.Image(new byte[] { 1, 2, 3 }, "image/png")] })
            )
        );
        return server;
    }

    /// <summary>Feeds every line, lets the server end at the end of input, and returns what it wrote.</summary>
    private static async Task<List<JsonNode>> ExchangeAsync(McpServer server, params string[] lines)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(string.Join('\n', lines) + "\n"));
        using var output = new MemoryStream();
        await server.RunAsync(input, output, TestTimeout.Token);
        return Parse(output);
    }

    private static List<JsonNode> Parse(MemoryStream output)
    {
        var bytes = output.ToArray();
        Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        return Encoding
            .UTF8.GetString(bytes)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonNode.Parse(line)!)
            .ToList();
    }

    private static JsonNode Reply(List<JsonNode> replies, int id) =>
        Assert.Single(replies, reply => reply["method"] is null && reply["id"]?.GetValue<int>() == id);

    private static async Task WriteLineAsync(Pipe pipe, string line) =>
        await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));
}
