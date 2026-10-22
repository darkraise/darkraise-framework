using System.Diagnostics;
using System.IO.Pipes;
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
}
