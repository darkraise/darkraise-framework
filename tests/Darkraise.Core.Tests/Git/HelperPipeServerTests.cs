using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using Darkraise.Git.Credentials;
using Darkraise.Git.Execution;

namespace Darkraise.Tests.Git;

public sealed class HelperPipeServerTests
{
    [Fact]
    public void A_connect_timeout_becomes_milliseconds_a_pipe_accepts()
    {
        Assert.Equal(5000, HelperPipeServer.ConnectMilliseconds(TimeSpan.FromSeconds(5)));
        Assert.Equal(Timeout.Infinite, HelperPipeServer.ConnectMilliseconds(Timeout.InfiniteTimeSpan));
        Assert.Equal(int.MaxValue, HelperPipeServer.ConnectMilliseconds(TimeSpan.FromDays(30)));
        Assert.Equal(int.MaxValue, HelperPipeServer.ConnectMilliseconds(TimeSpan.MaxValue));
        Assert.Equal(0, HelperPipeServer.ConnectMilliseconds(TimeSpan.FromSeconds(-5)));
    }

    // EditorServer's one-byte reply always fits the pipe's buffer, so the stall is driven here with a large write over
    // a pipe whose helper end never reads.
    [Fact]
    public async Task A_reply_the_helper_never_reads_gives_up_after_the_write_timeout()
    {
        var name = $"dr-reply-{Guid.NewGuid().ToString("N")[..16]}";
        await using var server = new NamedPipeServerStream(
            name,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );
        await using var helper = new NamedPipeClientStream(
            ".",
            name,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );
        var connected = server.WaitForConnectionAsync();
        await helper.ConnectAsync(2000);
        await connected;
        var stopwatch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HelperPipeServer.ReplyAsync(
                server,
                (stream, token) => stream.WriteAsync(new byte[4 * 1024 * 1024], token).AsTask(),
                TimeSpan.FromMilliseconds(300)
            )
        );

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
        Assert.Equal(TimeSpan.FromSeconds(5), HelperPipeServer.ReplyWriteTimeout);
    }

    [Fact]
    public async Task A_new_server_reads_each_request_under_the_default_timeout()
    {
        await using var server = new HelperPipeServer(
            $"dr-timeout-{Guid.NewGuid().ToString("N")[..16]}",
            new object(),
            (_, _, _) => Task.CompletedTask
        );

        Assert.Equal(HelperPipeServer.DefaultRequestTimeout, server.RequestTimeout);
    }

    private sealed class RecordingTraceListener : TraceListener
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public override void Write(string? message)
        {
            if (message is not null)
                Messages.Enqueue(message);
        }

        public override void WriteLine(string? message) => Write(message);
    }

    private static async Task<NamedPipeClientStream> ConnectAsync(string pipeName)
    {
        var helper = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );
        await helper.ConnectAsync(2000);
        return helper;
    }

    // Returns once the server has closed its end of the connection.
    private static async Task WaitForCloseAsync(Stream helper)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (await helper.ReadAsync(new byte[16], timeout.Token) > 0) { }
    }

    [Fact]
    public async Task A_handler_that_throws_is_traced_and_a_helper_that_hangs_up_is_not()
    {
        var throwingName = $"dr-throw-{Guid.NewGuid().ToString("N")[..16]}";
        var quietName = $"dr-quiet-{Guid.NewGuid().ToString("N")[..16]}";
        using var listener = new RecordingTraceListener();
        Trace.Listeners.Add(listener);
        try
        {
            await using var throwing = new HelperPipeServer(
                throwingName,
                new object(),
                (_, _, _) => throw new InvalidOperationException("handler broke")
            );
            await using var quiet = new HelperPipeServer(quietName, new object(), (_, _, _) => Task.CompletedTask);
            throwing.Start();
            quiet.Start();

            await using (var helper = await ConnectAsync(throwingName))
            {
                await AskpassProtocol.WriteStringAsync(helper, "op-1", CancellationToken.None);
                await AskpassProtocol.WriteStringAsync(helper, "request", CancellationToken.None);
                await WaitForCloseAsync(helper);
            }
            await using (var helper = await ConnectAsync(quietName))
                await AskpassProtocol.WriteStringAsync(helper, "op-2", CancellationToken.None);
            await quiet.DisposeAsync();
            await throwing.DisposeAsync();
        }
        finally
        {
            Trace.Listeners.Remove(listener);
        }

        Assert.Contains(
            listener.Messages,
            line =>
                line.Contains(throwingName, StringComparison.Ordinal) && line.Contains("handler broke", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(listener.Messages, line => line.Contains(quietName, StringComparison.Ordinal));
    }
}
