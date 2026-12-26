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
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        script.Connection.OnNotification(
            "first",
            async (_, _) =>
            {
                started.TrySetResult();
                await release.Task;
                events.Enqueue("first");
            }
        );
        script.Connection.OnRequest(
            "second",
            (_, _) =>
            {
                events.Enqueue("second");
                return Task.FromResult<JsonNode?>(null);
            }
        );
        var run = script.Connection.RunAsync(TestTimeout.Token);
        var ask = script.Connection.SendRequestAsync("ask", null, TestTimeout.Token);

        await script.SendAsync("""{"jsonrpc":"2.0","method":"first"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"second"}""");
        await script.SendAsync("""{"jsonrpc":"2.0","id":1,"result":"yes"}""");
        await ask; // Whatever came before the answer has been read.
        await started.Task.WaitAsync(TestTimeout.Token);
        Assert.Empty(events);

        release.TrySetResult();
        script.Close();
        await run.Limited();
        Assert.Equal(new[] { "first", "second" }, events.ToArray());
    }

    [Fact]
    public async Task An_answer_behind_128_waiting_messages_is_read()
    {
        using var input = new LineStream(HeldLines(waiting: 128), awaitedRead: 1);
        using var output = new MemoryStream();
        using var connection = new JsonRpcConnection(input, output);
        var release = Hold(connection, out _);
        var ask = connection.SendRequestAsync("ask", null, TestTimeout.Token);
        var run = connection.RunAsync(TestTimeout.Token);

        Assert.Equal("yes", (await ask)!.GetValue<string>());
        Assert.False(run.IsCompleted);

        release.TrySetResult();
        await run.Limited();
        Assert.Equal(1 + 128, CountLines(output));
    }

    [Fact]
    public async Task Reading_stops_when_128_messages_wait_and_goes_on_when_they_are_handled()
    {
        using var input = new LineStream(HeldLines(waiting: 129), awaitedRead: 1 + 129);
        using var output = new MemoryStream();
        using var connection = new JsonRpcConnection(input, output);
        var release = Hold(connection, out var held);
        var ask = connection.SendRequestAsync("ask", null, TestTimeout.Token);
        var run = connection.RunAsync(TestTimeout.Token);

        await held.WaitAsync(TestTimeout.Token);
        await input.Reached.WaitAsync(TestTimeout.Token);
        Assert.Equal(1 + 129, input.Reads);
        Assert.False(ask.IsCompleted);

        release.TrySetResult();
        Assert.Equal("yes", (await ask)!.GetValue<string>());
        await run.Limited();
        Assert.Equal(1 + 129, CountLines(output));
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

    // A notification whose handler waits, then a number of requests, then the answer to the first request of this side.
    private static string[] HeldLines(int waiting) =>
        [
            """{"jsonrpc":"2.0","method":"hold"}""",
            .. Enumerable.Range(1, waiting).Select(id => $$"""{"jsonrpc":"2.0","id":{{id}},"method":"ping"}"""),
            """{"jsonrpc":"2.0","id":1,"result":"yes"}""",
        ];

    private static TaskCompletionSource Hold(JsonRpcConnection connection, out Task held)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.OnNotification(
            "hold",
            (_, _) =>
            {
                started.TrySetResult();
                return release.Task;
            }
        );
        connection.OnRequest("ping", (_, _) => Task.FromResult<JsonNode?>("pong"));
        held = started.Task;
        return release;
    }

    private static int CountLines(MemoryStream output) => output.ToArray().Count(value => value == (byte)'\n');

    /// <summary>Gives one line to each read, and tells when a read of a given number has begun.</summary>
    private sealed class LineStream(string[] lines, int awaitedRead) : MemoryStream
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;

        public Task Reached => _reached.Task;

        public int Reads => Volatile.Read(ref _reads);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = Interlocked.Increment(ref _reads);
            if (read == awaitedRead)
                _reached.TrySetResult();
            if (read > lines.Length)
                return ValueTask.FromResult(0);
            var line = Encoding.UTF8.GetBytes(lines[read - 1] + "\n");
            line.CopyTo(buffer);
            return ValueTask.FromResult(line.Length);
        }
    }
}
