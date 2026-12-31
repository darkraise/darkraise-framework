using System.Buffers;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Net.JsonRpc;

namespace Darkraise.Tests.Net.JsonRpc;

public sealed class JsonRpcConnectionWriteTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancelled_message_whose_turn_has_come_still_goes_out_whole(bool request)
    {
        using var output = new HeldOutputStream();
        using var connection = new JsonRpcConnection(Stream.Null, output);
        using var cancel = new CancellationTokenSource();
        Task first = request
            ? connection.SendRequestAsync("first", null, cancel.Token)
            : connection.SendNotificationAsync("first", null, cancel.Token);
        await output.Held;

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.Limited());
        var second = connection.SendNotificationAsync("second", null, TestTimeout.Token);
        output.Release();
        await second;

        Assert.Equal(new[] { "first", "second" }, output.Methods());
    }

    [Fact]
    public async Task A_cancelled_message_whose_turn_has_not_come_is_not_sent()
    {
        using var output = new HeldOutputStream();
        using var connection = new JsonRpcConnection(Stream.Null, output);
        using var cancel = new CancellationTokenSource();
        var first = connection.SendNotificationAsync("first", null, TestTimeout.Token);
        await output.Held;
        var notification = connection.SendNotificationAsync("withdrawn notification", null, cancel.Token);
        var request = connection.SendRequestAsync("withdrawn request", null, cancel.Token);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => notification.Limited());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.Limited());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            connection.SendNotificationAsync("cancelled before", null, cancel.Token).Limited()
        );
        var last = connection.SendNotificationAsync("last", null, TestTimeout.Token);
        output.Release();
        await first;
        await last;

        Assert.Equal(new[] { "first", "last" }, output.Methods());
    }

    [Fact]
    public async Task Cancelling_the_run_cuts_a_message_that_is_stuck_and_ends_the_output()
    {
        var ending = await EndWithAStuckMessageAsync(JsonRpcFraming.NewlineDelimited, (_, stop) => stop.CancelAsync());

        Assert.IsAssignableFrom<OperationCanceledException>(ending);
    }

    [Fact]
    public async Task A_malformed_header_cuts_a_message_that_is_stuck_and_ends_the_output()
    {
        var ending = await EndWithAStuckMessageAsync(
            JsonRpcFraming.ContentLength,
            (script, _) => script.SendRawAsync(Encoding.ASCII.GetBytes("Content-Length: many\r\n"))
        );

        Assert.IsType<InvalidDataException>(ending);
    }

    [Fact]
    public async Task Nothing_goes_out_once_a_cancelled_run_has_ended()
    {
        using var output = new HeldOutputStream(passing: int.MaxValue);
        using var script = new JsonRpcScript(output);
        using var stop = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        script.Connection.OnRequest(
            "wait",
            async (_, token) =>
            {
                // Not Task.Delay, whose wait goes on elsewhere when it is cancelled.
                var wait = new TaskCompletionSource().Task.WaitAsync(token);
                started.TrySetResult();
                await wait.ConfigureAwait(false);
                return null;
            }
        );
        var late = SendWhenTheRunHasEndedAsync();
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"wait"}""");
        await started.Task.WaitAsync(TestTimeout.Token);
        var pending = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);
        script.Close();
        await Assert.ThrowsAsync<EndOfStreamException>(() => pending);

        // On this thread: the handler, the run and what waits for it go on inside this call, one in the other.
        stop.Cancel();

        await Assert.ThrowsAsync<IOException>(() => late.Limited());
        Assert.Equal(new[] { "ask" }, output.Methods());

        async Task SendWhenTheRunHasEndedAsync()
        {
            try
            {
                await script.Connection.RunAsync(stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The end that is meant.
            }
            await script.Connection.SendNotificationAsync("late", null, TestTimeout.Token).ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task Every_message_is_flushed()
    {
        using var output = new FlushCountingStream();
        using var connection = new JsonRpcConnection(Stream.Null, output);

        await connection.SendNotificationAsync("first", null, TestTimeout.Token);
        Assert.Equal(1, output.Flushes);
        await connection.SendNotificationAsync("second", null, TestTimeout.Token);

        Assert.Equal(2, output.Flushes);
    }

    [Fact]
    public async Task Cancelling_the_run_does_not_wait_for_an_output_that_looks_at_no_token()
    {
        using var output = new HeldOutputStream(deaf: true);
        using var script = new JsonRpcScript(output);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestTimeout.Token);
        script.Connection.OnRequest(
            "tell",
            async (_, _) =>
            {
                // Without the handler's token: it is the connection that has to give the write up.
                await script.Connection.SendNotificationAsync("told", null, CancellationToken.None);
                return null;
            }
        );
        var run = script.Connection.RunAsync(stop.Token);
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tell"}""");
        await output.Held;

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.Limited());
        output.Release();
    }

    [Fact]
    public async Task After_a_failed_message_every_later_one_and_the_run_name_the_first_failure()
    {
        var failure = new TimeoutException("The first failure.");
        using var output = new FailingOutputStream(failure);
        using var connection = new JsonRpcConnection(Stream.Null, output);

        var first = await Assert.ThrowsAsync<IOException>(() =>
            connection.SendNotificationAsync("first", null, TestTimeout.Token)
        );
        var later = await Assert.ThrowsAsync<IOException>(() =>
            connection.SendNotificationAsync("later", null, TestTimeout.Token)
        );
        var request = await Assert.ThrowsAsync<IOException>(() =>
            connection.SendRequestAsync("request", null, TestTimeout.Token)
        );
        var run = await Assert.ThrowsAsync<IOException>(() => connection.RunAsync(TestTimeout.Token));

        Assert.Same(failure, first.InnerException);
        Assert.Same(failure, later.InnerException);
        Assert.Same(failure, request.InnerException);
        Assert.Same(failure, run.InnerException);
        Assert.Equal(1, output.Writes);
    }

    [Fact]
    public async Task Dispose_ends_the_messages_under_way_and_refuses_later_ones()
    {
        using var output = new HeldOutputStream();
        using var connection = new JsonRpcConnection(Stream.Null, output);
        var stuck = connection.SendNotificationAsync("stuck", null, TestTimeout.Token);
        await output.Held;
        var waiting = connection.SendNotificationAsync("waiting", null, TestTimeout.Token);
        var request = connection.SendRequestAsync("request", null, TestTimeout.Token);

        connection.Dispose();
        connection.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => stuck);
        await output.Cut;
        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => request);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            connection.SendNotificationAsync("late", null, TestTimeout.Token)
        );
        await Assert.ThrowsAsync<ObjectDisposedException>(() => connection.SendRequestAsync("late", null, TestTimeout.Token));
        Assert.True(output.CanWrite);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_fails_the_requests_that_wait_for_an_answer(bool running)
    {
        using var script = new JsonRpcScript();
        var run = running ? script.Connection.RunAsync(TestTimeout.Token) : Task.CompletedTask;
        var first = script.Connection.SendRequestAsync("first", null, CancellationToken.None);
        var second = script.Connection.SendRequestAsync("second", null, CancellationToken.None);
        await script.ReceiveAsync();
        await script.ReceiveAsync();

        script.Connection.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => first.Limited());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => second.Limited());
        script.Close();
        await run.Limited();
    }

    [Fact]
    public async Task Dispose_ends_a_run_that_waits_for_a_reply_that_is_stuck()
    {
        using var output = new HeldOutputStream();
        using var script = new JsonRpcScript(output);
        var run = script.Connection.RunAsync(TestTimeout.Token);
        await script.SendAsync("{not json");
        await output.Held;
        script.Close();

        script.Connection.Dispose();

        await Assert.ThrowsAsync<IOException>(() => run.Limited());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_runs_no_code_that_waits_for_a_message(bool deaf)
    {
        using var output = new HeldOutputStream(deaf: deaf);
        using var connection = new JsonRpcConnection(Stream.Null, output);
        var disposing = 0;
        var ranInside = false;
        var stuck = connection.SendNotificationAsync("stuck", null, TestTimeout.Token);
        var sender = WaitForTheMessageAsync();
        await output.Held;

        Volatile.Write(ref disposing, Environment.CurrentManagedThreadId);
        connection.Dispose();
        Volatile.Write(ref disposing, 0);

        await sender.Limited();
        Assert.False(ranInside);

        async Task WaitForTheMessageAsync()
        {
            try
            {
                await stuck.ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                ranInside = Volatile.Read(ref disposing) == Environment.CurrentManagedThreadId;
                return;
            }
            throw new InvalidOperationException("The message has gone out.");
        }
    }

    [Fact]
    public async Task A_reply_that_fails_with_any_exception_is_kept_until_the_input_has_ended()
    {
        // The stream of a completed PipeWriter throws InvalidOperationException.
        var output = new Pipe();
        using var script = new JsonRpcScript(output.Writer.AsStream());
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var pending = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);
        await script.Connection.SendNotificationAsync("behind it", null, TestTimeout.Token); // So the request is flushed.
        await output.Writer.CompleteAsync();

        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"unknown"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"result":"yes"}""");

        Assert.Equal("yes", (await pending)!.GetValue<string>());
        script.Close();
        var failure = await Assert.ThrowsAsync<IOException>(() => run.Limited());
        Assert.IsAssignableFrom<InvalidOperationException>(failure.InnerException);
    }

    [Fact]
    public async Task What_cannot_be_written_as_JSON_is_answered_with_the_reason_and_is_no_failed_write()
    {
        using var script = new JsonRpcScript();
        script.Connection.OnRequest("result", (_, _) => Task.FromResult<JsonNode?>(JsonValue.Create(double.NaN)));
        script.Connection.OnRequest(
            "data",
            (_, _) => throw new JsonRpcException(JsonRpcErrorCodes.InvalidParams, "no", JsonValue.Create(double.NaN))
        );
        script.Connection.OnRequest("echo", (parameters, _) => Task.FromResult(parameters?.DeepClone()));
        script.Connection.OnRequest("ping", (_, _) => Task.FromResult<JsonNode?>("pong"));
        var run = script.Connection.RunAsync(TestTimeout.Token);

        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"result"}""");
        AssertRefused(await script.ReceiveAsync(), 1, Refusal(JsonValue.Create(double.NaN)));
        await script.SendAsync("""{"jsonrpc":"2.0","id":2,"method":"data"}""");
        AssertRefused(await script.ReceiveAsync(), 2, Refusal(JsonValue.Create(double.NaN)));
        await script.SendAsync("""{"jsonrpc":"2.0","id":3,"method":"echo","params":["\ud800"]}""");
        AssertRefused(await script.ReceiveAsync(), 3, Refusal(JsonNode.Parse("""["\ud800"]""")!));
        await script.SendAsync("""{"jsonrpc":"2.0","id":4,"method":"ping"}""");
        Assert.Equal("pong", (await script.ReceiveAsync())["result"]!.GetValue<string>());

        script.Close();
        await run.Limited();
    }

    // Ends a connection while half of a message is out, and looks at what became of it and of a later one.
    private static async Task<Exception?> EndWithAStuckMessageAsync(
        JsonRpcFraming framing,
        Func<JsonRpcScript, CancellationTokenSource, Task> end
    )
    {
        using var output = new HeldOutputStream();
        using var script = new JsonRpcScript(output, framing);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestTimeout.Token);
        var run = script.Connection.RunAsync(stop.Token);
        var stuck = script.Connection.SendNotificationAsync("stuck", null, TestTimeout.Token);
        await output.Held;
        var written = output.Length;

        await end(script, stop);

        await Assert.ThrowsAsync<IOException>(() => stuck);
        await output.Cut;
        var ending = await Record.ExceptionAsync(() => run.Limited());
        await Assert.ThrowsAsync<IOException>(() => script.Connection.SendNotificationAsync("late", null, TestTimeout.Token));
        Assert.Equal(written, output.Length);
        return ending;
    }

    private static void AssertRefused(JsonNode reply, int id, string reason)
    {
        Assert.Equal(id, reply["id"]!.GetValue<int>());
        Assert.Equal(JsonRpcErrorCodes.InternalError, reply["error"]!["code"]!.GetValue<int>());
        Assert.Equal(reason, reply["error"]!["message"]!.GetValue<string>());
    }

    /// <summary>What .NET says when it cannot write the value.</summary>
    private static string Refusal(JsonNode value)
    {
        var refusal = Record.Exception(() =>
        {
            using var writer = new Utf8JsonWriter(new ArrayBufferWriter<byte>());
            value.WriteTo(writer);
        });
        Assert.NotNull(refusal);
        return refusal!.Message;
    }

    private sealed class FailingOutputStream(Exception failure) : MemoryStream
    {
        public int Writes { get; private set; }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Writes++;
            return Writes == 1 ? ValueTask.FromException(failure) : base.WriteAsync(buffer, cancellationToken);
        }
    }

    private sealed class FlushCountingStream : MemoryStream
    {
        public int Flushes { get; private set; }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            Flushes++;
            return base.FlushAsync(cancellationToken);
        }
    }
}
