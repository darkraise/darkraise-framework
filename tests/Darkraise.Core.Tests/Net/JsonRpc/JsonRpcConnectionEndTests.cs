using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Net.JsonRpc;

namespace Darkraise.Tests.Net.JsonRpc;

public sealed class JsonRpcConnectionEndTests
{
    [Fact]
    public async Task A_handler_that_waits_for_an_answer_ends_when_the_other_side_goes_away()
    {
        using var script = new JsonRpcScript();
        script.Connection.OnRequest("outer", (_, token) => script.Connection.SendRequestAsync("inner", null, token));
        var run = script.Connection.RunAsync(TestTimeout.Token);
        await script.SendAsync("""{"jsonrpc":"2.0","id":"a","method":"outer"}""");
        Assert.Equal("inner", (await script.ReceiveAsync())["method"]!.GetValue<string>());

        script.Close();
        await run.Limited();

        var reply = await script.ReceiveAsync();
        Assert.Equal("a", reply["id"]!.GetValue<string>());
        Assert.Equal(JsonRpcErrorCodes.InternalError, reply["error"]!["code"]!.GetValue<int>());
        Assert.Equal("The JSON-RPC connection has ended.", reply["error"]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_end_of_the_input_fails_pending_requests_before_it_waits_for_the_handlers()
    {
        var ending = await EndWithABusyHandlerAsync(
            JsonRpcFraming.NewlineDelimited,
            (script, _) =>
            {
                script.Close();
                return Task.CompletedTask;
            }
        );

        Assert.Null(ending);
    }

    [Fact]
    public async Task Cancelling_the_run_fails_pending_requests_before_it_waits_for_the_handlers()
    {
        var ending = await EndWithABusyHandlerAsync(JsonRpcFraming.NewlineDelimited, (_, stop) => stop.CancelAsync());

        Assert.IsAssignableFrom<OperationCanceledException>(ending);
    }

    [Fact]
    public async Task A_malformed_header_fails_pending_requests_before_it_waits_for_the_handlers()
    {
        var ending = await EndWithABusyHandlerAsync(
            JsonRpcFraming.ContentLength,
            (script, _) => script.SendRawAsync(Encoding.ASCII.GetBytes("Content-Length: many\r\n"))
        );

        Assert.IsType<InvalidDataException>(ending);
    }

    [Fact]
    public async Task Cancelling_after_the_end_of_the_input_still_ends_the_run()
    {
        using var script = new JsonRpcScript();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestTimeout.Token);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        script.Connection.OnRequest(
            "wait",
            async (_, token) =>
            {
                started.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                finally
                {
                    cancelled.TrySetResult();
                }
                return null;
            }
        );
        var run = script.Connection.RunAsync(stop.Token);
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"wait"}""");
        await started.Task.WaitAsync(TestTimeout.Token);
        var pending = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);
        script.Close();
        await Assert.ThrowsAsync<EndOfStreamException>(() => pending);
        Assert.False(run.IsCompleted);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.Limited());
        await cancelled.Task.WaitAsync(TestTimeout.Token);
    }

    [Fact]
    public async Task Messages_that_were_read_before_the_end_are_still_answered()
    {
        using var script = new JsonRpcScript();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        script.Connection.OnNotification("hold", (_, _) => release.Task);
        script.Connection.OnRequest("ping", (_, _) => Task.FromResult<JsonNode?>("pong"));
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var pending = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);
        Assert.Equal("ask", (await script.ReceiveAsync())["method"]!.GetValue<string>());
        await script.SendAsync("""{"jsonrpc":"2.0","method":"hold"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","id":2,"method":"ping"}""");
        await script.SendAsync("{not json");
        script.Close();
        await Assert.ThrowsAsync<EndOfStreamException>(() => pending); // The end has been seen.

        release.TrySetResult();
        await run.Limited();

        // The two replies are independent of each other, so either may come first.
        JsonNode[] replies = [await script.ReceiveAsync(), await script.ReceiveAsync()];
        Assert.Equal("pong", Assert.Single(replies, reply => reply["error"] is null)["result"]!.GetValue<string>());
        Assert.Equal(
            JsonRpcErrorCodes.ParseError,
            Assert.Single(replies, reply => reply["error"] is not null)["error"]!["code"]!.GetValue<int>()
        );
    }

    [Fact]
    public async Task An_answer_that_was_read_before_the_end_is_delivered_in_its_place()
    {
        using var script = new JsonRpcScript();
        var held = new HeldNotification(script);
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var ask = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);
        await script.SendAsync("""{"jsonrpc":"2.0","method":"hold"}""");
        await script.AnswerAsync("ask", "\"result\":\"yes\"");
        var unanswered = script.Connection.SendRequestAsync("unanswered", null, TestTimeout.Token);
        script.Close();
        await Assert.ThrowsAsync<EndOfStreamException>(() => unanswered); // The end has been seen.
        Assert.False(ask.IsCompleted);

        held.Release();

        Assert.Equal("yes", (await ask)!.GetValue<string>());
        await run.Limited();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_that_still_waits_fails_when_the_run_is_cancelled_or_its_reader_fails(bool cancelled)
    {
        using var script = new JsonRpcScript(framing: JsonRpcFraming.ContentLength);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestTimeout.Token);
        var held = new HeldNotification(script);
        var run = script.Connection.RunAsync(stop.Token);
        var ask = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);
        await script.SendAsync("""{"jsonrpc":"2.0","method":"hold"}""");
        await script.AnswerAsync("ask", "\"result\":\"yes\"");
        await held.EverythingReadAsync();

        if (cancelled)
            await stop.CancelAsync();
        else
            await script.SendRawAsync(Encoding.ASCII.GetBytes("Content-Length: many\r\n"));

        await Assert.ThrowsAsync<EndOfStreamException>(() => ask);
        held.Release();
        var ending = await Record.ExceptionAsync(() => run.Limited());
        if (cancelled)
            Assert.IsAssignableFrom<OperationCanceledException>(ending);
        else
            Assert.IsType<InvalidDataException>(ending);
    }

    [Fact]
    public async Task Five_seconds_after_the_end_an_answer_that_a_handler_waits_for_through_other_code_is_delivered()
    {
        var clock = new ManualClock();
        using var script = new JsonRpcScript(clock: clock);
        var ask = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);
        script.Connection.OnNotification("wait", (_, _) => ask);
        script.Connection.OnRequest("ping", (_, _) => Task.FromResult<JsonNode?>("pong"));
        var run = script.Connection.RunAsync(TestTimeout.Token);
        await script.SendAsync("""{"jsonrpc":"2.0","method":"wait"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","id":"p","method":"ping"}""");
        await script.AnswerAsync("ask", "\"result\":\"yes\"");
        script.Close();

        await clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(5) - TimeSpan.FromTicks(1));
        Assert.False(ask.IsCompleted);
        Assert.Equal(1, clock.Armed);
        clock.Advance(TimeSpan.FromTicks(1));

        Assert.Equal("yes", (await ask)!.GetValue<string>());
        await run.Limited();
        Assert.Equal("pong", (await script.ReceiveAsync())["result"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_request_that_the_output_holds_up_fails_at_the_end_and_is_not_sent_after_it()
    {
        using var output = new HeldOutputStream();
        using var script = new JsonRpcScript(output);
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var stuck = script.Connection.SendRequestAsync("stuck", null, TestTimeout.Token);
        await output.Held;
        var waiting = script.Connection.SendRequestAsync("waiting", null, TestTimeout.Token);

        script.Close();
        await Assert.ThrowsAsync<EndOfStreamException>(() => stuck);
        await Assert.ThrowsAsync<EndOfStreamException>(() => waiting);
        await run.Limited();

        // The output is still open for this side, and the message that was begun is ended first.
        var last = script.Connection.SendNotificationAsync("last", null, TestTimeout.Token);
        output.Release();
        await last;
        Assert.Equal(new[] { "stuck", "last" }, output.Methods());
    }

    [Fact]
    public async Task Cancelling_the_run_ends_a_read_of_an_input_that_looks_at_no_token()
    {
        using var connection = new JsonRpcConnection(new DeafInputStream(), Stream.Null);
        using var stop = new CancellationTokenSource();
        var run = connection.RunAsync(stop.Token);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.Limited());
    }

    [Fact]
    public async Task A_malformed_header_cancels_the_handlers_that_run()
    {
        using var script = new JsonRpcScript(framing: JsonRpcFraming.ContentLength);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        script.Connection.OnRequest(
            "wait",
            async (_, token) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
                return null;
            }
        );
        // Without the test's token, whose end would cancel the handler too.
        var run = script.Connection.RunAsync(CancellationToken.None);
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"wait"}""");
        await started.Task.WaitAsync(TestTimeout.Token);

        await script.SendRawAsync(Encoding.ASCII.GetBytes("Content-Length: many\r\n"));

        await Assert.ThrowsAsync<InvalidDataException>(() => run.Limited());
    }

    [Fact]
    public async Task Messages_that_wait_are_dropped_when_the_run_is_cancelled()
    {
        using var script = new JsonRpcScript();
        using var stop = new CancellationTokenSource();
        var held = new HeldNotification(script);
        var handled = 0;
        script.Connection.OnRequest(
            "delete",
            (_, _) =>
            {
                Interlocked.Increment(ref handled);
                return Task.FromResult<JsonNode?>(null);
            }
        );
        var run = script.Connection.RunAsync(stop.Token);
        await script.SendAsync("""{"jsonrpc":"2.0","method":"hold"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"delete"}""");
        await held.EverythingReadAsync();

        await stop.CancelAsync();
        held.Release();

        // The run waits for whatever it has started.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.Limited());
        Assert.Equal(0, handled);
    }

    [Fact]
    public async Task Dispose_fails_a_request_whose_answer_waits()
    {
        using var script = new JsonRpcScript();
        var held = new HeldNotification(script);
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var ask = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);
        await script.SendAsync("""{"jsonrpc":"2.0","method":"hold"}""");
        await script.AnswerAsync("ask", "\"result\":\"yes\"");
        await held.EverythingReadAsync();
        Assert.False(ask.IsCompleted);

        script.Connection.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => ask.Limited());
        held.Release();
        script.Close();
        await run.Limited();
    }

    // Ends a connection whose handler runs on until this method lets it go, so what is seen before that did not wait for it.
    private static async Task<Exception?> EndWithABusyHandlerAsync(
        JsonRpcFraming framing,
        Func<JsonRpcScript, CancellationTokenSource, Task> end
    )
    {
        using var script = new JsonRpcScript(framing: framing);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestTimeout.Token);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        script.Connection.OnRequest(
            "busy",
            (_, _) =>
            {
                started.TrySetResult();
                return release.Task;
            }
        );
        var run = script.Connection.RunAsync(stop.Token);
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"busy"}""");
        await started.Task.WaitAsync(TestTimeout.Token);
        var pending = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);

        await end(script, stop);

        await Assert.ThrowsAsync<EndOfStreamException>(() => pending);
        await Assert.ThrowsAsync<EndOfStreamException>(() => script.Connection.SendRequestAsync("late", null, TestTimeout.Token));
        Assert.False(run.IsCompleted);
        release.TrySetResult(null);
        return await Record.ExceptionAsync(() => run.Limited());
    }

    /// <summary>An input without a byte whose read ignores the token, as that of a console does.</summary>
    private sealed class DeafInputStream : MemoryStream
    {
        private readonly TaskCompletionSource<int> _never = new();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(_never.Task);
    }
}
