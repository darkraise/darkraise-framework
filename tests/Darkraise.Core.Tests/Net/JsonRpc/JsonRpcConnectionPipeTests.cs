using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Net.JsonRpc;

namespace Darkraise.Tests.Net.JsonRpc;

/// <summary>Connections over the pipes of the operating system, as the standard streams of a child process are.</summary>
public sealed class JsonRpcConnectionPipeTests
{
    [Theory]
    [InlineData(JsonRpcFraming.NewlineDelimited)]
    [InlineData(JsonRpcFraming.ContentLength)]
    public async Task Two_sides_ask_and_answer_each_other(JsonRpcFraming framing)
    {
        using var toServer = new SystemPipe();
        using var toClient = new SystemPipe();
        using var server = new JsonRpcConnection(toServer.Reader, toClient.Writer, framing);
        using var client = new JsonRpcConnection(toClient.Reader, toServer.Writer, framing);
        var handled = 0;
        client.OnRequest("factor", (_, _) => Task.FromResult<JsonNode?>(3));
        client.OnNotification(
            "progress",
            (_, _) =>
            {
                handled++;
                return Task.CompletedTask;
            }
        );
        server.OnRequest(
            "multiply",
            async (parameters, token) =>
            {
                await server.SendNotificationAsync("progress", null, token);
                var factor = await server.SendRequestAsync("factor", null, token);
                return parameters![0]!.GetValue<int>() * factor!.GetValue<int>();
            }
        );
        server.OnRequest("echo", (parameters, _) => Task.FromResult(parameters));
        var serverRun = server.RunAsync(TestTimeout.Token);
        var clientRun = client.RunAsync(TestTimeout.Token);

        for (var value = 1; value <= 20; value++)
        {
            var product = await client.SendRequestAsync("multiply", new JsonArray(value), TestTimeout.Token);
            Assert.Equal(3 * value, product!.GetValue<int>());
            Assert.Equal(value, handled);
        }

        // More than a pipe holds, in both directions and at the same time.
        var large = new string('ü', 300_000);
        var echoes = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => client.SendRequestAsync("echo", new JsonArray(large), TestTimeout.Token))
        );
        Assert.All(echoes, echo => Assert.Equal(large, echo![0]!.GetValue<string>()));

        toServer.Writer.Dispose();
        await serverRun.Limited();
        toClient.Writer.Dispose();
        await clientRun.Limited();
    }

    [Fact]
    public async Task When_the_other_side_closes_its_end_requests_fail_replies_are_written_and_the_run_ends()
    {
        using var input = new SystemPipe();
        using var output = new SystemPipe();
        using var connection = new JsonRpcConnection(input.Reader, output.Writer);
        using var replies = new StreamReader(output.Reader);
        connection.OnRequest("outer", (_, token) => connection.SendRequestAsync("inner", null, token));
        var run = connection.RunAsync(TestTimeout.Token);
        var waiting = connection.SendRequestAsync("ask", null, TestTimeout.Token);
        Assert.Equal("ask", (await ReceiveAsync())["method"]!.GetValue<string>());
        await input.Writer.WriteAsync("""{"jsonrpc":"2.0","id":"a","method":"outer"}"""u8.ToArray(), TestTimeout.Token);
        await input.Writer.WriteAsync("\n"u8.ToArray(), TestTimeout.Token);
        Assert.Equal("inner", (await ReceiveAsync())["method"]!.GetValue<string>());

        input.Writer.Dispose();

        await Assert.ThrowsAsync<EndOfStreamException>(() => waiting);
        var reply = await ReceiveAsync();
        Assert.Equal("a", reply["id"]!.GetValue<string>());
        Assert.Equal("The JSON-RPC connection has ended.", reply["error"]!["message"]!.GetValue<string>());
        await run.Limited();

        async Task<JsonNode> ReceiveAsync() => JsonNode.Parse((await replies.ReadLineAsync(TestTimeout.Token))!)!;
    }

    [Fact]
    public async Task A_message_cancelled_in_the_middle_of_a_full_pipe_goes_out_whole_and_one_before_its_turn_not_at_all()
    {
        using var output = new SystemPipe();
        using var connection = new JsonRpcConnection(Stream.Null, output.Writer);
        using var cancel = new CancellationTokenSource();
        var large = new string('x', 1024 * 1024);
        var first = connection.SendNotificationAsync("first", new JsonArray(large), cancel.Token);
        // The first part is read before the cancel: a write that nobody has read from is withdrawn whole and cuts nothing.
        var part = new byte[100_000];
        await output.Reader.ReadExactlyAsync(part, TestTimeout.Token);
        var withdrawn = connection.SendNotificationAsync("withdrawn", null, cancel.Token);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.Limited());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => withdrawn.Limited());
        var rest = ReadToEndAsync();
        await connection.SendNotificationAsync("last", null, TestTimeout.Token);
        output.Writer.Dispose();

        var text = Encoding.UTF8.GetString([.. part, .. await rest]);
        var messages = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!).ToArray();
        Assert.Equal(new[] { "first", "last" }, messages.Select(message => message["method"]!.GetValue<string>()).ToArray());
        Assert.Equal(large, messages[0]["params"]![0]!.GetValue<string>());

        async Task<byte[]> ReadToEndAsync()
        {
            using var read = new MemoryStream();
            await output.Reader.CopyToAsync(read, TestTimeout.Token);
            return read.ToArray();
        }
    }

    [Fact]
    public async Task When_the_other_side_stops_reading_and_closes_every_later_message_and_the_run_name_the_failed_write()
    {
        using var input = new SystemPipe();
        using var output = new SystemPipe();
        using var connection = new JsonRpcConnection(input.Reader, output.Writer);
        connection.OnRequest("large", (_, _) => Task.FromResult<JsonNode?>(new string('x', 1024 * 1024)));
        var run = connection.RunAsync(TestTimeout.Token);
        await input.Writer.WriteAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"large\"}\n"u8.ToArray(), TestTimeout.Token);
        await output.Reader.ReadExactlyAsync(new byte[100_000], TestTimeout.Token);

        output.Reader.Dispose();

        var next = await Assert.ThrowsAsync<IOException>(() =>
            connection.SendNotificationAsync("next", null, TestTimeout.Token).Limited()
        );
        var later = await Assert.ThrowsAsync<IOException>(() =>
            connection.SendRequestAsync("later", null, TestTimeout.Token).Limited()
        );
        input.Writer.Dispose();
        var ending = await Assert.ThrowsAsync<IOException>(() => run.Limited());
        Assert.IsAssignableFrom<IOException>(next.InnerException);
        Assert.Same(next.InnerException, later.InnerException);
        Assert.Same(next.InnerException, ending.InnerException);
    }

    private sealed class SystemPipe : IDisposable
    {
        public SystemPipe()
        {
            Writer = new AnonymousPipeServerStream(PipeDirection.Out);
            Reader = new AnonymousPipeClientStream(PipeDirection.In, Writer.ClientSafePipeHandle);
        }

        public AnonymousPipeServerStream Writer { get; }

        public AnonymousPipeClientStream Reader { get; }

        public void Dispose()
        {
            Writer.Dispose();
            Reader.Dispose();
        }
    }
}
