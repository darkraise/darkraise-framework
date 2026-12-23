using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Channels;

// The channels log what the README's diagnostics section names for them, at Debug, and nothing else.
public sealed class SshChannelLogTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_channel_logs_its_open_its_close_and_a_window_that_was_used_up()
    {
        var logger = new KeepingLogger();
        await using var server = new ChannelServer(new RemoteLimits { InitialChannelWindow = 40_000 }, logger: logger);
        logger.Meanwhile = server.PassThroughLocks;
        SshChannel channel = await server.OpenAsync(window: 6);
        Assert.Equal(new[] { "Debug: Channel 0 to peer.test:22 is open. Its type is session." }, logger.Take());

        await channel.WriteAsync("secret"u8.ToArray(), Token);
        await server.ReceiveAsync();
        Assert.Equal(
            new[] { "Debug: Channel 0 to peer.test:22 waits for the server: this side has used up the window." },
            logger.Take()
        );
        server.Send(SshMessage.ChannelData, channel.Id, new byte[40_000]);
        server.Send(SshMessage.ChannelRequest, channel.Id, "exit-status", false, 0);
        server.Send(SshMessage.ChannelClose, channel.Id);
        await channel.Completion;
        await server.ReceiveAsync();
        server.Send(SshMessage.ChannelOpen, "x11\u001b[2J", 1, 10, 10);
        await server.ReceiveAsync();
        await server.SettleAsync(await server.OpenAsync());

        string[] lines = logger.Take();
        Assert.Equal("Debug: Channel 0 to peer.test:22 waits for its reader: the server has used up the window.", lines[0]);
        Assert.Equal("Debug: Channel 0 to peer.test:22 is closed. Its type was session.", lines[1]);
        Assert.Equal(@"Debug: peer.test:22 asked for a channel of the type x11\u001B[2J and was refused.", lines[2]);
        Assert.Equal(4, lines.Length);
    }

    // It has taken the last byte of the window like all others, so the channel waits for nobody, whether it goes on or not.
    [Theory(Timeout = ChannelServer.Limit)]
    [InlineData(false, "ADJUST 1000 ")]
    [InlineData(true, "CLOSE 1000")]
    public async Task A_sink_is_no_reader_that_lags(bool closes, string answer)
    {
        var logger = new KeepingLogger();
        await using var server = new ChannelServer(new RemoteLimits { InitialChannelWindow = 40_000 }, logger: logger);
        var sink = new TakingSink();
        SshChannel channel = await server.OpenAsync(SshErrorOutput.Discard, sink);
        SshChannel probe = await server.OpenAsync();
        sink.Closes = closes ? channel : null;
        logger.Take();

        server.Send(SshMessage.ChannelData, channel.Id, new byte[40_000]);

        Assert.StartsWith(answer, Assert.Single(await server.FlushAsync(probe)), StringComparison.Ordinal);
        Assert.Empty(logger.Take());
    }

    // What an application's logger throws is its own trouble.
    [Fact(Timeout = ChannelServer.Limit)]
    public async Task A_logger_that_throws_ends_nothing()
    {
        await using var server = new ChannelServer(logger: new KeepingLogger { Throws = true });

        SshChannel channel = await server.OpenAsync();
        server.Send(SshMessage.ChannelOpen, "x11", 1, 10, 10);
        await server.ExpectAsync("REFUSE 1 3 '' ''");
        await server.SettleAsync(channel);

        Assert.False(server.Link.Closed.IsCompleted);
    }

    private sealed class TakingSink : IRemoteByteSink
    {
        // The channel that it closes as soon as there is data.
        public SshChannel? Closes { get; set; }

        public void OnData(ReadOnlySpan<byte> data) => Closes?.Close();

        public void OnEnd(RemoteException? cause) { }
    }

    private sealed class KeepingLogger : ISimpleLogger
    {
        private readonly List<string> _lines = [];

        public bool Throws { get; init; }

        // Done while a line is written.
        public Action? Meanwhile { get; set; }

        public string CategoryName => "Remote.Test";

        // The lines since the last call.
        public string[] Take()
        {
            lock (_lines)
            {
                string[] lines = [.. _lines];
                _lines.Clear();
                return lines;
            }
        }

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (Throws)
            {
                throw new InvalidOperationException("The disk is full.");
            }

            Meanwhile?.Invoke();
            lock (_lines)
            {
                _lines.Add($"{level}: {message}");
            }
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage);
    }
}
