using System.IO.Pipelines;
using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Net.JsonRpc;

namespace Darkraise.Tests.Net.JsonRpc;

public sealed class JsonRpcConnectionTests
{
    [Fact]
    public async Task Request_IsAnsweredWithTheHandlersResult()
    {
        await using var pair = new Pair(JsonRpcFraming.NewlineDelimited);
        pair.Server.OnRequest(
            "add",
            (parameters, _) => Task.FromResult<JsonNode?>(parameters!["a"]!.GetValue<int>() + parameters["b"]!.GetValue<int>())
        );
        pair.Start();

        var result = await pair.Client.SendRequestAsync("add", new JsonObject { ["a"] = 2, ["b"] = 3 }, TestTimeout.Token);

        Assert.Equal(5, result!.GetValue<int>());
    }

    [Fact]
    public async Task Request_WorksWithContentLengthFraming()
    {
        await using var pair = new Pair(JsonRpcFraming.ContentLength);
        pair.Server.OnRequest("echo", (parameters, _) => Task.FromResult(parameters?.DeepClone()));
        pair.Start();

        var result = await pair.Client.SendRequestAsync("echo", new JsonObject { ["text"] = "line\nbreak é" }, TestTimeout.Token);

        Assert.Equal("line\nbreak é", result!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Request_MapsHandlerFailuresToErrorObjects()
    {
        await using var pair = new Pair(JsonRpcFraming.NewlineDelimited);
        pair.Server.OnRequest(
            "bad",
            (_, _) => throw new JsonRpcException(JsonRpcErrorCodes.InvalidParams, "no", new JsonObject { ["why"] = "x" })
        );
        pair.Server.OnRequest("crash", (_, _) => throw new InvalidOperationException("boom"));
        pair.Start();

        var invalid = await Assert.ThrowsAsync<JsonRpcException>(() =>
            pair.Client.SendRequestAsync("bad", null, TestTimeout.Token)
        );
        var crash = await Assert.ThrowsAsync<JsonRpcException>(() =>
            pair.Client.SendRequestAsync("crash", null, TestTimeout.Token)
        );
        var missing = await Assert.ThrowsAsync<JsonRpcException>(() =>
            pair.Client.SendRequestAsync("nope", null, TestTimeout.Token)
        );

        Assert.Equal(JsonRpcErrorCodes.InvalidParams, invalid.Code);
        Assert.Equal("x", invalid.ErrorData!["why"]!.GetValue<string>());
        Assert.Equal(JsonRpcErrorCodes.InternalError, crash.Code);
        Assert.Equal("boom", crash.Message);
        Assert.Equal(JsonRpcErrorCodes.MethodNotFound, missing.Code);
    }

    [Fact]
    public async Task Notification_ReachesItsHandler()
    {
        await using var pair = new Pair(JsonRpcFraming.NewlineDelimited);
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        pair.Server.OnNotification(
            "note",
            (parameters, _) =>
            {
                received.TrySetResult(parameters!["text"]!.GetValue<string>());
                return Task.CompletedTask;
            }
        );
        pair.Start();

        await pair.Client.SendNotificationAsync("note", new JsonObject { ["text"] = "hi" }, TestTimeout.Token);

        Assert.Equal("hi", await received.Task.WaitAsync(TestTimeout.Token));
    }

    [Fact]
    public async Task CancelIncomingRequest_CancelsTheHandlerAndAnswersWhenAsked()
    {
        await using var pair = new Pair(JsonRpcFraming.NewlineDelimited);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pair.Server.OnRequest(
            "wait",
            async context =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, context.CancellationToken);
                return null;
            }
        );
        pair.Server.OnNotification(
            "$/cancelRequest",
            (parameters, _) =>
            {
                pair.Server.CancelIncomingRequest(parameters!["id"], suppressResponse: false);
                return Task.CompletedTask;
            }
        );
        pair.Start();

        var pending = pair.Client.SendRequestAsync("wait", null, TestTimeout.Token);
        await started.Task.WaitAsync(TestTimeout.Token);
        await pair.Client.SendNotificationAsync("$/cancelRequest", new JsonObject { ["id"] = 1 }, TestTimeout.Token);

        var error = await Assert.ThrowsAsync<JsonRpcException>(() => pending);
        Assert.Equal(JsonRpcErrorCodes.RequestCancelled, error.Code);
    }

    [Fact]
    public async Task CancelIncomingRequest_DoesNotWaitForAHandlerThatCleansUpSlowly()
    {
        using var script = new JsonRpcScript();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleaning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleaned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        script.Connection.OnRequest(
            "work",
            async context =>
            {
                context.CancellationToken.UnsafeRegister(
                    _ =>
                    {
                        cleaning.TrySetResult();
                        release.Wait(TimeSpan.FromSeconds(30));
                        cleaned.TrySetResult();
                        throw new InvalidOperationException("The clean-up failed.");
                    },
                    null
                );
                started.TrySetResult();
                await cleaning.Task;
                return "ended"; // So the source of the token is disposed while the clean-up still runs.
            }
        );
        script.Connection.OnRequest("ping", (_, _) => Task.FromResult<JsonNode?>("pong"));
        script.Connection.OnNotification(
            "cancel",
            (parameters, _) =>
            {
                script.Connection.CancelIncomingRequest(parameters!["id"], suppressResponse: false);
                return Task.CompletedTask;
            }
        );
        var run = script.Connection.RunAsync(TestTimeout.Token);
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"work"}""");
        await started.Task.WaitAsync(TestTimeout.Token);

        await script.SendAsync("""{"jsonrpc":"2.0","method":"cancel","params":{"id":1}}""");
        try
        {
            Assert.Equal("ended", (await script.ReceiveAsync())["result"]!.GetValue<string>());
            await script.SendAsync("""{"jsonrpc":"2.0","id":2,"method":"ping"}""");
            Assert.Equal("pong", (await script.ReceiveAsync())["result"]!.GetValue<string>());
            Assert.False(cleaned.Task.IsCompleted);
        }
        finally
        {
            release.Set();
        }

        await cleaned.Task.WaitAsync(TestTimeout.Token);
        script.Close();
        await run.Limited();
    }

    [Fact]
    public async Task RunAsync_AnswersMalformedInputAndEndsAtEndOfInput()
    {
        var lines = await RunRawAsync(
            "{not json\n"
                + "[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}]\n"
                + "{\"jsonrpc\":\"1.0\",\"id\":2,\"method\":\"ping\"}\n"
                + "\r\n"
                + "{\"jsonrpc\":\"2.0\",\"method\":\"unknown/notification\"}\n"
                + "{\"jsonrpc\":\"2.0\",\"id\":\"s\",\"method\":\"ping\"}"
        );

        Assert.Equal(4, lines.Count);
        Assert.Equal(JsonRpcErrorCodes.ParseError, lines[0]["error"]!["code"]!.GetValue<int>());
        Assert.Null(lines[0]["id"]);
        Assert.Equal(JsonRpcErrorCodes.InvalidRequest, lines[1]["error"]!["code"]!.GetValue<int>());
        Assert.Equal(JsonRpcErrorCodes.InvalidRequest, lines[2]["error"]!["code"]!.GetValue<int>());
        Assert.Equal(2, lines[2]["id"]!.GetValue<int>());
        Assert.Equal("s", lines[3]["id"]!.GetValue<string>());
        Assert.Equal("pong", lines[3]["result"]!.GetValue<string>());
    }

    [Fact]
    public async Task RunAsync_AnswersAMessageNestedTooDeepAndOneWithAMemberTwice()
    {
        var deep = new string('[', 65) + new string(']', 65);

        var lines = await RunRawAsync(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"params\":"
                + deep
                + "}\n"
                + "{\"jsonrpc\":\"2.0\",\"id\":2,\"id\":3,\"method\":\"ping\"}\n"
                + "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"ping\"}\n"
        );

        Assert.Equal(3, lines.Count);
        Assert.All(
            lines.Take(2),
            line =>
            {
                Assert.Equal(JsonRpcErrorCodes.ParseError, line["error"]!["code"]!.GetValue<int>());
                Assert.Null(line["id"]);
            }
        );
        Assert.Equal("pong", lines[2]["result"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(JsonRpcFraming.NewlineDelimited)]
    [InlineData(JsonRpcFraming.ContentLength)]
    public async Task RunAsync_SkipsAByteOrderMarkBeforeTheFirstMessage(JsonRpcFraming framing)
    {
        using var script = new JsonRpcScript(framing: framing);
        script.Connection.OnRequest("ping", (_, _) => Task.FromResult<JsonNode?>("pong"));
        var run = script.Connection.RunAsync(TestTimeout.Token);

        await script.SendRawAsync([0xEF, 0xBB, 0xBF]);
        for (var id = 1; id <= 2; id++)
        {
            await script.SendAsync($$"""{"jsonrpc":"2.0","id":{{id}},"method":"ping"}""");
            var reply = await script.ReceiveAsync();
            Assert.Equal("pong", reply["result"]?.GetValue<string>());
            Assert.Equal(id, reply["id"]!.GetValue<int>());
        }

        script.Close();
        await run.Limited();
    }

    [Fact]
    public async Task RunAsync_SkipsAMessageLongerThanTheBound()
    {
        var input =
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"params\":{\"pad\":\""
            + new string('x', 400)
            + "\"}}\n"
            + "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"ping\"}\n";

        var lines = await RunRawAsync(input, maxMessageBytes: 128);

        Assert.Equal(2, lines.Count);
        Assert.Equal(JsonRpcErrorCodes.InvalidRequest, lines[0]["error"]!["code"]!.GetValue<int>());
        Assert.Equal("pong", lines[1]["result"]!.GetValue<string>());
    }

    [Fact]
    public async Task SendRequestAsync_FailsWhenTheConnectionEnds()
    {
        using var input = new MemoryStream();
        using var output = new MemoryStream();
        using var connection = new JsonRpcConnection(input, output);
        await connection.RunAsync(TestTimeout.Token);

        await Assert.ThrowsAsync<EndOfStreamException>(() => connection.SendRequestAsync("late", null, TestTimeout.Token));
    }

    private static async Task<List<JsonNode>> RunRawAsync(
        string text,
        int maxMessageBytes = JsonRpcConnection.DefaultMaxMessageBytes
    )
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(text));
        using var output = new MemoryStream();
        using var connection = new JsonRpcConnection(input, output, JsonRpcFraming.NewlineDelimited, maxMessageBytes);
        connection.OnRequest("ping", (_, _) => Task.FromResult<JsonNode?>("pong"));
        await connection.RunAsync(TestTimeout.Token);
        return Encoding
            .UTF8.GetString(output.ToArray())
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonNode.Parse(line)!)
            .ToList();
    }

    /// <summary>Two connections wired to each other through pipes.</summary>
    private sealed class Pair : IAsyncDisposable
    {
        private readonly Pipe _toServer = new();
        private readonly Pipe _toClient = new();
        private Task _serverRun = Task.CompletedTask;
        private Task _clientRun = Task.CompletedTask;

        public Pair(JsonRpcFraming framing)
        {
            Server = new JsonRpcConnection(_toServer.Reader.AsStream(), _toClient.Writer.AsStream(), framing);
            Client = new JsonRpcConnection(_toClient.Reader.AsStream(), _toServer.Writer.AsStream(), framing);
        }

        public JsonRpcConnection Server { get; }

        public JsonRpcConnection Client { get; }

        public void Start()
        {
            _serverRun = Server.RunAsync();
            _clientRun = Client.RunAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await _toServer.Writer.CompleteAsync();
            await _serverRun.WaitAsync(TestTimeout.Token);
            await _toClient.Writer.CompleteAsync();
            await _clientRun.WaitAsync(TestTimeout.Token);
            Server.Dispose();
            Client.Dispose();
        }
    }
}

/// <summary>A generous bound so a broken connection fails a test instead of hanging the run.</summary>
internal static class TestTimeout
{
    public static CancellationToken Token => new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token;
}
