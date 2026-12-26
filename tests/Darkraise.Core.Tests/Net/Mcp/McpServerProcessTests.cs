using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Net.JsonRpc;
using Darkraise.Tests.Net.JsonRpc;

namespace Darkraise.Tests.Net.Mcp;

/// <summary>An MCP server as a program of its own, at the other end of its standard streams.</summary>
public sealed class McpServerProcessTests
{
    [Fact]
    public async Task A_client_starts_a_server_lists_and_calls_its_tools_and_ends_it_by_closing_its_input()
    {
        await using var peer = new ChildPeer("mcp");
        using var client = new JsonRpcConnection(peer.Output, peer.Input);
        var progress = 0;
        client.OnNotification(
            "notifications/progress",
            (_, _) =>
            {
                progress++;
                return Task.CompletedTask;
            }
        );
        var run = client.RunAsync(TestTimeout.Token);

        var hello = await client.SendRequestAsync("initialize", Json("""{"protocolVersion":"2025-06-18"}"""), TestTimeout.Token);
        await client.SendNotificationAsync("notifications/initialized", null, TestTimeout.Token);
        var list = await client.SendRequestAsync("tools/list", null, TestTimeout.Token);
        var call = await client.SendRequestAsync(
            "tools/call",
            Json("""{"name":"echo","arguments":{"text":"Grüße, 世界 🌍\n"},"_meta":{"progressToken":1}}"""),
            TestTimeout.Token
        );

        Assert.Equal("2025-06-18", hello!["protocolVersion"]!.GetValue<string>());
        Assert.Equal("peer", hello["serverInfo"]!["name"]!.GetValue<string>());
        Assert.Equal(
            new[] { "echo", "print", "report", "wait" },
            list!["tools"]!.AsArray().Select(tool => tool!["name"]!.GetValue<string>()).ToArray()
        );
        Assert.Equal("Grüße, 世界 🌍\n", call!["structuredContent"]!["text"]!.GetValue<string>());
        Assert.Equal(1, progress);
        Assert.Equal(0, await peer.EndAsync());
        await run.Limited();
        Assert.Null(await peer.ReadErrorLineAsync());
    }

    [Fact]
    public async Task What_a_tool_writes_to_the_console_goes_to_standard_error()
    {
        await using var peer = new ChildPeer("mcp");
        await SendAsync(peer, """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"print"}}""");

        Assert.Equal("printed by a tool", await peer.ReadErrorLineAsync());
        Assert.Equal("and once more", await peer.ReadErrorLineAsync());
        var messages = ReadToEndAsync(peer.Output);
        Assert.Equal(0, await peer.EndAsync());

        Assert.Equal("done", Assert.Single(await messages)["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_call_cancelled_while_nobody_reads_its_progress_leaves_whole_messages()
    {
        await using var peer = new ChildPeer("mcp");
        await SendAsync(
            peer,
            """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"report","_meta":{"progressToken":"p"}}}"""
        );
        // The first report has begun, and the rest of it finds no room.
        var begun = new byte[1000];
        await peer.Output.ReadExactlyAsync(begun, TestTimeout.Token);

        await SendAsync(peer, """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":7}}""");
        Assert.Equal("cancelled", await peer.ReadErrorLineAsync());
        await SendAsync(peer, """{"jsonrpc":"2.0","id":8,"method":"ping"}""");
        var messages = ReadToEndAsync(peer.Output, begun);
        Assert.Equal(0, await peer.EndAsync());

        var read = await messages;
        Assert.Equal(2, read.Length);
        Assert.Equal(1024 * 1024, read[0]["params"]!["message"]!.GetValue<string>().Length);
        Assert.Equal(8, read[1]["id"]!.GetValue<int>());
    }

    [Fact]
    public async Task When_the_program_is_killed_the_request_that_waits_fails_and_the_clients_run_ends()
    {
        await using var peer = new ChildPeer("mcp");
        using var client = new JsonRpcConnection(peer.Output, peer.Input);
        var run = client.RunAsync(TestTimeout.Token);
        var call = client.SendRequestAsync("tools/call", Json("""{"name":"wait"}"""), TestTimeout.Token);
        Assert.Equal("waiting", await peer.ReadErrorLineAsync());

        peer.Kill();

        await Assert.ThrowsAsync<EndOfStreamException>(() => call.Limited());
        await run.Limited();
    }

    [Fact]
    public async Task A_client_that_begins_with_a_byte_order_mark_is_served()
    {
        await using var peer = new ChildPeer("mcp");
        await peer.Input.WriteAsync(new byte[] { 0xEF, 0xBB, 0xBF }, TestTimeout.Token);
        await SendAsync(peer, """{"jsonrpc":"2.0","id":1,"method":"ping"}""");
        var messages = ReadToEndAsync(peer.Output);
        Assert.Equal(0, await peer.EndAsync());

        var reply = Assert.Single(await messages);
        Assert.Equal(1, reply["id"]!.GetValue<int>());
        Assert.NotNull(reply["result"]);
    }

    [Fact]
    public async Task With_Content_Length_a_program_asks_back_while_it_handles_a_notification()
    {
        await using var peer = new ChildPeer("rpc");
        using var client = new JsonRpcConnection(peer.Output, peer.Input, JsonRpcFraming.ContentLength);
        client.OnRequest("settings", (_, _) => Task.FromResult(Json("""{"language":"Tiếng Việt"}""")));
        var run = client.RunAsync(TestTimeout.Token);

        await client.SendNotificationAsync("ready", null, TestTimeout.Token);
        var report = await client.SendRequestAsync("report", null, TestTimeout.Token);

        Assert.Equal("Tiếng Việt", report!["language"]!.GetValue<string>());
        Assert.Equal(0, await peer.EndAsync());
        await run.Limited();
    }

    private static JsonNode? Json(string text) => JsonNode.Parse(text);

    private static async Task SendAsync(ChildPeer peer, string message)
    {
        await peer.Input.WriteAsync(Encoding.UTF8.GetBytes(message + "\n"), TestTimeout.Token);
        await peer.Input.FlushAsync(TestTimeout.Token);
    }

    /// <summary>Every message up to the end of the output. A cut or glued one, or a line that is none, throws.</summary>
    private static async Task<JsonNode[]> ReadToEndAsync(Stream output, byte[]? begun = null)
    {
        using var read = new MemoryStream();
        read.Write(begun ?? []);
        await output.CopyToAsync(read, TestTimeout.Token);
        return Encoding
            .UTF8.GetString(read.ToArray())
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonNode.Parse(line)!)
            .ToArray();
    }
}
