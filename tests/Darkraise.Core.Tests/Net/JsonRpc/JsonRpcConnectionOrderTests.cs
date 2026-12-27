using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Net.JsonRpc;

namespace Darkraise.Tests.Net.JsonRpc;

public sealed class JsonRpcConnectionOrderTests
{
    [Fact]
    public async Task A_notification_handler_may_wait_for_an_answer()
    {
        using var script = new JsonRpcScript();
        var answered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        script.Connection.OnNotification(
            "changed",
            async (_, token) =>
            {
                var answer = await script.Connection.SendRequestAsync("ask", null, token);
                answered.TrySetResult(answer!.GetValue<string>());
            }
        );
        var run = script.Connection.RunAsync(TestTimeout.Token);

        await script.SendAsync("""{"jsonrpc":"2.0","method":"changed"}""");
        Assert.Equal(1, (await script.ReceiveAsync())["id"]!.GetValue<int>());
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"result":"yes"}""");

        Assert.Equal("yes", await answered.Task.WaitAsync(TestTimeout.Token));
        script.Close();
        await run.Limited();
    }

    [Fact]
    public async Task A_message_behind_a_notification_waits_until_its_handler_has_ended()
    {
        using var script = new JsonRpcScript();
        var events = new ConcurrentQueue<string>();
        var held = new HeldNotification(script, () => events.Enqueue("first"));
        script.Connection.OnRequest(
            "second",
            (_, _) =>
            {
                events.Enqueue("second");
                return Task.FromResult<JsonNode?>(null);
            }
        );
        var run = script.Connection.RunAsync(TestTimeout.Token);

        await script.SendAsync("""{"jsonrpc":"2.0","method":"hold"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"second"}""");
        await held.EverythingReadAsync();
        Assert.Empty(events);

        held.Release();
        script.Close();
        await run.Limited();
        Assert.Equal(new[] { "first", "second" }, events.ToArray());
    }

    [Fact]
    public async Task The_handler_of_a_request_may_ask_the_other_side_back()
    {
        using var script = new JsonRpcScript();
        script.Connection.OnRequest("outer", (_, token) => script.Connection.SendRequestAsync("inner", null, token));
        var run = script.Connection.RunAsync(TestTimeout.Token);

        await script.SendAsync("""{"jsonrpc":"2.0","id":"a","method":"outer"}""");
        await script.AnswerAsync("inner", "\"result\":\"yes\"");

        var reply = await script.ReceiveAsync();
        Assert.Equal("a", reply["id"]!.GetValue<string>());
        Assert.Equal("yes", reply["result"]!.GetValue<string>());
        script.Close();
        await run.Limited();
    }

    [Theory]
    [InlineData("\"result\":\"yes\"", "yes")]
    [InlineData("\"error\":{\"code\":7,\"message\":\"no\"}", "no")]
    public async Task The_notifications_before_an_answer_are_handled_when_the_caller_goes_on(string answer, string expected)
    {
        using var script = new JsonRpcScript();
        var events = new ConcurrentQueue<string>();
        var held = new HeldNotification(script);
        script.Connection.OnNotification("partial", (_, _) => Record(events, "partial"));
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var asked = AskAsync(script.Connection, events);

        await script.SendAsync("""{"jsonrpc":"2.0","method":"hold"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","method":"partial"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","method":"partial"}""");
        await script.AnswerAsync("ask", answer);
        await held.EverythingReadAsync();
        Assert.Empty(events);

        held.Release();
        await asked;
        Assert.Equal(new[] { "partial", "partial", expected }, events.ToArray());
        script.Close();
        await run.Limited();
    }

    [Fact]
    public async Task The_first_of_two_answers_counts()
    {
        using var script = new JsonRpcScript();
        var held = new HeldNotification(script);
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var ask = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);
        await script.SendAsync("""{"jsonrpc":"2.0","method":"hold"}""");
        await script.AnswerAsync("ask", "\"result\":\"first\"");
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"result":"second"}""");
        await held.EverythingReadAsync();

        held.Release();

        Assert.Equal("first", (await ask)!.GetValue<string>());
        script.Close();
        await run.Limited();
    }

    [Fact]
    public Task What_a_callback_on_a_cancelled_requests_token_throws_is_observed() =>
        LateFailure.IsObservedAsync(async late =>
        {
            using var script = new JsonRpcScript();
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            script.Connection.OnRequest(
                "work",
                async (_, token) =>
                {
                    using var registration = token.Register(() =>
                    {
                        called.TrySetResult();
                        throw late;
                    });
                    started.TrySetResult();
                    await called.Task;
                    return null;
                }
            );
            var run = script.Connection.RunAsync(TestTimeout.Token);
            await script.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"work"}""");
            await started.Task.WaitAsync(TestTimeout.Token);

            Assert.True(script.Connection.CancelIncomingRequest(1));

            await called.Task.WaitAsync(TestTimeout.Token);
            script.Close();
            await run.Limited();
        });

    [Fact]
    public async Task An_answer_to_a_notifications_handler_comes_before_the_partial_results_it_stands_behind()
    {
        using var script = new JsonRpcScript();
        var events = new ConcurrentQueue<string>();
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        script.Connection.OnNotification(
            "changed",
            async (_, _) =>
            {
                await AskAsync(script.Connection, events);
                answered.TrySetResult();
            }
        );
        script.Connection.OnNotification("partial", (_, _) => Record(events, "partial"));
        var run = script.Connection.RunAsync(TestTimeout.Token);

        await script.SendAsync("""{"jsonrpc":"2.0","method":"changed"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","method":"partial"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","method":"partial"}""");
        await script.AnswerAsync("ask", "\"result\":\"yes\"");
        await answered.Task.WaitAsync(TestTimeout.Token); // Before the end, which would let the answer go.
        script.Close();
        await run.Limited();

        Assert.Equal(new[] { "yes", "partial", "partial" }, events.ToArray());
    }

    [Fact]
    public async Task An_answer_to_work_that_an_ended_handler_left_behind_keeps_its_place()
    {
        using var script = new JsonRpcScript();
        var events = new ConcurrentQueue<string>();
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var left = Task.CompletedTask;
        script.Connection.OnNotification(
            "start",
            (_, _) =>
            {
                left = AskLaterAsync();
                return Task.CompletedTask;
            }
        );
        var held = new HeldNotification(script, () => events.Enqueue("held"));
        var run = script.Connection.RunAsync(TestTimeout.Token);

        await script.SendAsync("""{"jsonrpc":"2.0","method":"start"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","method":"hold"}""");
        await held.Started; // So the handler of the first one has ended.
        go.SetResult();
        await script.AnswerAsync("ask", "\"result\":\"yes\"");
        await held.EverythingReadAsync();
        Assert.Empty(events);

        held.Release();
        await left.Limited();
        Assert.Equal(new[] { "held", "yes" }, events.ToArray());
        script.Close();
        await run.Limited();

        async Task AskLaterAsync()
        {
            await go.Task;
            await AskAsync(script.Connection, events);
        }
    }

    [Fact]
    public async Task An_answer_on_another_connection_than_the_handlers_keeps_its_place()
    {
        using var script = new JsonRpcScript();
        using var other = new JsonRpcScript();
        var events = new ConcurrentQueue<string>();
        script.Connection.OnNotification("changed", (_, _) => AskAsync(other.Connection, events));
        var held = new HeldNotification(other, () => events.Enqueue("held"));
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var otherRun = other.Connection.RunAsync(TestTimeout.Token);

        await script.SendAsync("""{"jsonrpc":"2.0","method":"changed"}""");
        await other.SendAsync("""{"jsonrpc":"2.0","method":"hold"}""");
        await other.AnswerAsync("ask", "\"result\":\"yes\"");
        await held.EverythingReadAsync();
        Assert.Empty(events);

        held.Release();
        script.Close();
        await run.Limited();
        Assert.Equal(new[] { "held", "yes" }, events.ToArray());
        other.Close();
        await otherRun.Limited();
    }

    [Fact]
    public async Task An_answer_whose_caller_gave_up_while_it_waited_is_dropped()
    {
        using var script = new JsonRpcScript();
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(TestTimeout.Token);
        var held = new HeldNotification(script);
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var ask = script.Connection.SendRequestAsync("ask", null, giveUp.Token);
        await script.SendAsync("""{"jsonrpc":"2.0","method":"hold"}""");
        await script.AnswerAsync("ask", "\"result\":\"yes\"");
        await held.EverythingReadAsync();

        await giveUp.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ask);
        held.Release();

        var next = script.Connection.SendRequestAsync("next", null, TestTimeout.Token);
        await script.AnswerAsync("next", "\"result\":\"still here\"");
        Assert.Equal("still here", (await next)!.GetValue<string>());
        script.Close();
        await run.Limited();
    }

    [Fact]
    public async Task An_answer_and_the_end_of_the_input_behind_2000_waiting_messages_are_read()
    {
        const int Waiting = 2000;
        string[] lines =
        [
            """{"jsonrpc":"2.0","method":"hold"}""",
            .. Enumerable.Range(1, Waiting).Select(id => $$"""{"jsonrpc":"2.0","id":{{id}},"method":"ping"}"""),
            """{"jsonrpc":"2.0","id":1,"result":"yes"}""",
        ];
        using var input = new LineStream(lines);
        using var output = new MemoryStream();
        using var connection = new JsonRpcConnection(input, output);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.OnNotification("hold", (_, _) => release.Task);
        connection.OnRequest("ping", (_, _) => Task.FromResult<JsonNode?>("pong"));
        var ask = connection.SendRequestAsync("ask", null, TestTimeout.Token);
        var unanswered = connection.SendRequestAsync("unanswered", null, TestTimeout.Token);
        var run = connection.RunAsync(TestTimeout.Token);

        await Assert.ThrowsAsync<EndOfStreamException>(() => unanswered); // The end has been seen, and the handler still runs.
        Assert.False(run.IsCompleted);

        release.TrySetResult();
        Assert.Equal("yes", (await ask)!.GetValue<string>());
        await run.Limited();
        Assert.Equal(2 + Waiting, output.ToArray().Count(value => value == (byte)'\n'));
    }

    [Fact]
    public async Task A_reply_that_is_stuck_keeps_no_answer_from_its_request()
    {
        using var output = new HeldOutputStream(passing: 1);
        using var script = new JsonRpcScript(output);
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var ask = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);

        await script.SendAsync("{not json");
        await output.Held;
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"result":"yes"}""");

        Assert.Equal("yes", (await ask)!.GetValue<string>());
        output.Release();
        script.Close();
        await run.Limited();
        Assert.Equal(2, output.Messages().Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_reply_to_an_id_in_use_that_is_stuck_keeps_no_answer_from_its_request(bool blocks)
    {
        using var output = new HeldOutputStream(passing: 1, blocks: blocks);
        using var script = new JsonRpcScript(output);
        var release = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        script.Connection.OnRequest("busy", (_, _) => release.Task);
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var ask = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);

        await script.SendAsync("""{"jsonrpc":"2.0","id":5,"method":"busy"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","id":5,"method":"busy"}""");
        await output.Held;
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"result":"yes"}""");

        Assert.Equal("yes", (await ask)!.GetValue<string>());
        output.Release();
        release.TrySetResult("done");
        script.Close();
        await run.Limited();
        var messages = output.Messages();
        Assert.Equal(3, messages.Length);
        Assert.Equal(JsonRpcErrorCodes.InvalidRequest, messages[1]["error"]!["code"]!.GetValue<int>());
        Assert.Equal("done", messages[2]["result"]!.GetValue<string>());
    }

    private static Task Record(ConcurrentQueue<string> events, string what)
    {
        events.Enqueue(what);
        return Task.CompletedTask;
    }

    // Records the answer, or the message of the error that came as one.
    private static async Task AskAsync(JsonRpcConnection connection, ConcurrentQueue<string> events)
    {
        try
        {
            events.Enqueue((await connection.SendRequestAsync("ask", null, TestTimeout.Token))!.GetValue<string>());
        }
        catch (JsonRpcException exception)
        {
            events.Enqueue(exception.Message);
        }
    }

    /// <summary>Gives one line to each read, and then the end.</summary>
    private sealed class LineStream(string[] lines) : MemoryStream
    {
        private int _reads;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_reads == lines.Length)
                return ValueTask.FromResult(0);
            var line = Encoding.UTF8.GetBytes(lines[_reads++] + "\n");
            line.CopyTo(buffer);
            return ValueTask.FromResult(line.Length);
        }
    }
}
