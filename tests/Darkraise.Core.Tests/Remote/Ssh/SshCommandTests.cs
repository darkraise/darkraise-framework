using System.Text;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh;

// Commands, those that are run for their result and those that a program works with, and the other two kinds of stream that open
// on a connection: subsystems and tunnels.
public sealed class SshCommandTests
{
    private const int Limit = 60_000;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The input ends as soon as the command is accepted, or one that reads it would never end. A status other than 0 is a result.
    [Fact(Timeout = Limit)]
    public async Task Running_a_command_gives_its_status_and_both_outputs()
    {
        PeerSession? seen = null;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    seen = session;
                    await session.Input.CopyToAsync(Stream.Null);
                    await session.Output.WriteAsync("the output\n"u8.ToArray());
                    await session.Error.WriteAsync("the error\n"u8.ToArray());
                    await session.ExitAsync(7);
                },
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        var options = new SshCommandOptions { Environment = new Dictionary<string, string> { ["LANG"] = "C" } };
        SshCommandResult result = await connection.RunCommandAsync("make -j 4 'all of it'", options, Token);

        Assert.Equal(new TerminalExit(7), result.Exit);
        Assert.Equal("the output\n", TextOf(result.StandardOutput));
        Assert.Equal("the error\n", TextOf(result.StandardError));
        Assert.False(result.IsTruncated);
        Assert.Equal("exec", seen!.Start);
        Assert.Equal("make -j 4 'all of it'", seen.Argument);
        Assert.Equal("C", seen.Environment["LANG"]);
        Assert.Null(seen.TerminalType);
    }

    // The status is 32 bits without a sign: a Windows server sends what its NTSTATUS was. The other two end without a status.
    [Fact(Timeout = Limit)]
    public async Task However_a_command_ends_is_a_result()
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = static session =>
                    session.Argument switch
                    {
                        "status" => session.ExitAsync(0xC000013A),
                        "signal" => session.ExitBySignalAsync("KILL"),
                        _ => Task.CompletedTask,
                    },
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        Assert.Equal(new TerminalExit(-1073741510), (await connection.RunCommandAsync("status", null, Token)).Exit);
        Assert.Equal(new TerminalExit(Signal: "KILL"), (await connection.RunCommandAsync("signal", null, Token)).Exit);
        Assert.Equal(new TerminalExit(), (await connection.RunCommandAsync("nothing", null, Token)).Exit);
    }

    // The first bytes are kept and the rest is read and dropped, so the command ends in any case and its status is known.
    [Theory(Timeout = Limit)]
    [InlineData(1_000, 1_000, false)]
    [InlineData(1_001, 1_000, true)]
    [InlineData(300_000, 1_000, true)]
    [InlineData(300_000, 300_000, false)]
    [InlineData(300_000, int.MaxValue, false)]
    [InlineData(1, 0, true)]
    [InlineData(0, 0, false)]
    public async Task An_output_is_kept_up_to_its_limit(int length, int limit, bool isTruncated)
    {
        byte[] written = new byte[length];
        new Random(length).NextBytes(written);
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    await (session.Argument == "output" ? session.Output : session.Error).WriteAsync(written);
                    await session.ExitAsync(5);
                },
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        var options = new SshCommandOptions { MaxOutputLength = limit };
        byte[] kept = written[..Math.Min(length, limit)];

        SshCommandResult output = await connection.RunCommandAsync("output", options, Token);
        Assert.Equal(kept, output.StandardOutput.ToArray());
        Assert.Equal(0, output.StandardError.Length);
        Assert.Equal(isTruncated, output.IsTruncated);
        Assert.Equal(5, output.Exit.ExitCode);

        SshCommandResult error = await connection.RunCommandAsync("error", options, Token);
        Assert.Equal(kept, error.StandardError.ToArray());
        Assert.Equal(0, error.StandardOutput.Length);
        Assert.Equal(isTruncated, error.IsTruncated);
        Assert.Equal(5, error.Exit.ExitCode);
    }

    // The two outputs share the channel's one window. Read one after the other, the first command here would wait for ever.
    [Fact(Timeout = Limit)]
    public async Task Both_outputs_are_read_at_the_same_time()
    {
        byte[] block = new byte[256 * 1024];
        new Random(1).NextBytes(block);
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    bool errorFirst = session.Argument == "error first";
                    await (errorFirst ? session.Error : session.Output).WriteAsync(block);
                    await (errorFirst ? session.Output : session.Error).WriteAsync(block);
                    await session.ExitAsync(0);
                },
            }
        );
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Limits = new RemoteLimits { InitialChannelWindow = 64 * 1024, MaxChannelWindow = 64 * 1024 };
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        string[] commands = ["error first", "output first"];
        foreach (string command in commands)
        {
            SshCommandResult result = await connection.RunCommandAsync(command, cancellationToken: Token);
            Assert.Equal(block, result.StandardOutput.ToArray());
            Assert.Equal(block, result.StandardError.ToArray());
            Assert.False(result.IsTruncated);
        }
    }

    // Giving up closes the channel, which leaves the connection as it was. A server may also say that the command has ended, and
    // then forget to close the channel.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_command_that_is_given_up_closes_its_channel(bool hasEnded)
    {
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var forgotten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = session => session.Argument == "never ends" && !hasEnded ? never.Task : session.ExitAsync(0),
                Outgoing = payload =>
                    hasEnded && payload.Span[0] == SshMessage.ChannelClose && forgotten.TrySetResult() ? [] : [payload],
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<SshCommandResult> running = connection.RunCommandAsync("never ends", cancellationToken: source.Token);
        await peer.ReceivedAsync(SshMessage.ChannelEof, Token);
        if (hasEnded)
        {
            await forgotten.Task.WaitAsync(Token);
        }

        await peer.CatchUpAsync();
        Assert.False(running.IsCompleted);
        await source.CancelAsync();
        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Equal(source.Token, cancelled.CancellationToken);
        await peer.ReceivedAsync(SshMessage.ChannelClose, Token);
        Assert.Equal(0, (await connection.RunCommandAsync("ends", cancellationToken: Token)).Exit.ExitCode);
        never.SetResult();
    }

    // Whatever is being opened, its caller can give up on a server that does not answer, and the connection goes on.
    [Theory(Timeout = Limit)]
    [InlineData("a command")]
    [InlineData("a command that is run for its result")]
    [InlineData("a subsystem")]
    [InlineData("a subsystem that pushes its output")]
    [InlineData("a tunnel")]
    public async Task An_open_can_be_cancelled(string what)
    {
        var answers = new HeldAnswers();
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Outgoing = answers.Pass });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        bool isTunnel = what == "a tunnel";
        answers.HoldOpens = isTunnel;
        answers.HoldRequests = !isTunnel;
        Task opening = what switch
        {
            "a command" => connection.StartCommandAsync("cat", cancellationToken: source.Token),
            "a command that is run for its result" => connection.RunCommandAsync("cat", cancellationToken: source.Token),
            "a subsystem" => connection.OpenSubsystemAsync("echo", source.Token),
            "a subsystem that pushes its output" => connection.OpenSubsystemAsync("echo", new CollectingSink(1), source.Token),
            _ => connection.OpenTcpAsync(new RemoteEndpoint("db.internal", 5432), source.Token),
        };
        await peer.NextOpenAsync();
        if (!isTunnel)
        {
            await peer.NextRequestAsync();
        }

        await source.CancelAsync();
        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        Assert.Equal(source.Token, cancelled.CancellationToken);

        answers.HoldOpens = false;
        answers.HoldRequests = false;
        Assert.Equal(0, (await connection.RunCommandAsync("true", cancellationToken: Token)).Exit.ExitCode);
    }

    // The server may close the channel before the end of the input has left this side. That is no failure of the command.
    [Fact(Timeout = Limit)]
    public async Task A_command_that_ends_before_its_input_does_is_a_result()
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Program = static session => session.ExitAsync(1) });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        for (int i = 0; i < 25; i++)
        {
            SshCommandResult result = await connection.RunCommandAsync("false", cancellationToken: Token);
            Assert.Equal(1, result.Exit.ExitCode);
        }
    }

    // The whole story of a command that a program works with: input and output by turns, the end of the input, the exit.
    [Fact(Timeout = Limit)]
    public async Task A_started_command_takes_input_while_it_runs()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshCommand command = await connection.StartCommandAsync("cat", cancellationToken: Token);
        Assert.True(command.StandardInput.CanWrite);
        Assert.False(command.StandardInput.CanRead);
        Assert.True(command.StandardOutput.CanRead);
        Assert.False(command.StandardOutput.CanWrite);
        Assert.True(command.StandardError.CanRead);

        string[] lines = ["one\n", "two\n"];
        foreach (string line in lines)
        {
            await command.StandardInput.WriteAsync(Encoding.ASCII.GetBytes(line), Token);
            byte[] echo = new byte[line.Length];
            await command.StandardOutput.ReadExactlyAsync(echo, Token);
            Assert.Equal(line, Encoding.ASCII.GetString(echo));
        }

        Assert.False(command.Completion.IsCompleted);
        await command.StandardInput.DisposeAsync();
        Assert.Equal(0, await command.StandardOutput.ReadAsync(new byte[8], Token));
        Assert.Equal(0, await command.StandardError.ReadAsync(new byte[8], Token));
        Assert.Equal(new TerminalExit(0), await command.Completion.WaitAsync(Token));
    }

    // A program that wants one output disposes the other, which then takes nothing from the window.
    [Fact(Timeout = Limit)]
    public async Task An_output_that_is_disposed_does_not_hold_up_the_other()
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = static async session =>
                {
                    await session.Error.WriteAsync(new byte[1024 * 1024]);
                    await session.Output.WriteAsync("done"u8.ToArray());
                    await session.ExitAsync(0);
                },
            }
        );
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Limits = new RemoteLimits { InitialChannelWindow = 64 * 1024, MaxChannelWindow = 64 * 1024 };
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        await using SshCommand command = await connection.StartCommandAsync("noisy", cancellationToken: Token);
        await command.StandardError.DisposeAsync();
        byte[] output = new byte[4];
        await command.StandardOutput.ReadExactlyAsync(output, Token);
        Assert.Equal("done"u8, output);
        Assert.Equal(new TerminalExit(0), await command.Completion.WaitAsync(Token));
    }

    [Fact(Timeout = Limit)]
    public async Task A_signal_reaches_a_command()
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions { Program = static session => session.Input.CopyToAsync(Stream.Null) }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshCommand command = await connection.StartCommandAsync("sleep 60", cancellationToken: Token);
        Assert.Equal("exec", (await peer.NextRequestAsync()).Type);
        await command.SendSignalAsync("TERM", Token);
        (string type, bool wantsReply, byte[] body) = await peer.NextRequestAsync();
        Assert.Equal("signal", type);
        Assert.False(wantsReply);
        Assert.Equal([0, 0, 0, 4, .. "TERM"u8], body);
        await Assert.ThrowsAsync<ArgumentException>(() => command.SendSignalAsync("SIGTERM", Token).AsTask());
    }

    // sudo, say, insists on a terminal. The command is not sent before the server has made one, and not at all when it refuses.
    [Fact(Timeout = Limit)]
    public async Task A_command_can_have_a_terminal()
    {
        bool isRefused = false;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions { Refuses = type => type == "pty-req" && Volatile.Read(ref isRefused) }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        var options = new SshCommandOptions { Terminal = new SshTerminalOptions { TerminalType = "dumb" } };
        await using (SshCommand command = await connection.StartCommandAsync("sudo id", options, Token))
        {
            Assert.Equal("pty-req", (await peer.NextRequestAsync()).Type);
            Assert.Equal("exec", (await peer.NextRequestAsync()).Type);
        }

        Volatile.Write(ref isRefused, true);
        await Assert.ThrowsAsync<SshChannelException>(() => connection.StartCommandAsync("sudo id", options, Token));
        await Assert.ThrowsAsync<SshChannelException>(() => connection.RunCommandAsync("sudo id", options, Token));
        await connection.RunCommandAsync("id", cancellationToken: Token);
        string[] sent = ["pty-req", "pty-req", "exec"];
        foreach (string type in sent)
        {
            Assert.Equal(type, (await peer.NextRequestAsync()).Type);
        }
    }

    // A server takes few variables or none. The command runs all the same, and the log says which was refused, not its value.
    [Fact(Timeout = Limit)]
    public async Task A_variable_that_is_refused_is_logged_and_no_error()
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Refuses = static type => type == "env" });
        var log = new SessionLog();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Logger = log;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        var command = new SshCommandOptions
        {
            Environment = new Dictionary<string, string> { ["LC_FIRST"] = "hunter2", ["LC_SECOND"] = "hunter3" },
        };
        SshCommandResult result = await connection.RunCommandAsync("env", command, Token);

        Assert.Equal(0, result.Exit.ExitCode);
        string[] names = ["LC_FIRST", "LC_SECOND"];
        foreach (string name in names)
        {
            (LogLevel level, string message) = Assert.Single(
                log.Lines,
                line => line.Message.Contains(name, StringComparison.Ordinal)
            );
            Assert.Equal(LogLevel.Debug, level);
            Assert.DoesNotContain("hunter", message, StringComparison.Ordinal);
        }
    }

    // OpenSSH allows ten sessions. The refusal says why, and that it may go better later.
    [Fact(Timeout = Limit)]
    public async Task One_session_too_many_is_refused_and_transient()
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { MaxSessions = 1 });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        SshCommand first = await connection.StartCommandAsync("cat", cancellationToken: Token);
        SshChannelException refused = await Assert.ThrowsAsync<SshChannelException>(() =>
            connection.StartCommandAsync("cat", cancellationToken: Token)
        );
        Assert.Equal(SshChannelError.ResourceShortage, refused.Reason);
        Assert.True(refused.IsTransient);
        Assert.Contains("limit the sessions of one connection", refused.Message, StringComparison.Ordinal);

        await first.DisposeAsync();
        await peer.ReceivedAsync(SshMessage.ChannelClose, Token);
        await using SshCommand second = await connection.StartCommandAsync("cat", cancellationToken: Token);
    }

    // The peer refuses the start itself. Its channel goes back to it, whoever asked.
    [Fact(Timeout = Limit)]
    public async Task A_command_or_a_subsystem_that_is_refused_closes_its_channel()
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions { Refuses = static type => type is "exec" or "subsystem" }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        Func<Task>[] calls =
        [
            () => connection.StartCommandAsync("id", cancellationToken: Token),
            () => connection.RunCommandAsync("id", cancellationToken: Token),
            () => connection.OpenSubsystemAsync("sftp", Token),
        ];
        foreach (Func<Task> call in calls)
        {
            SshChannelException refused = await Assert.ThrowsAsync<SshChannelException>(call);
            Assert.Equal(SshChannelError.RequestRefused, refused.Reason);
            Assert.False(refused.IsTransient);
            await peer.ReceivedAsync(SshMessage.ChannelClose, Token);
        }
    }

    // An application goes by the reason alone: another way where the server will not have it, the status where the command has ended.
    [Fact(Timeout = Limit)]
    public async Task The_reason_tells_a_refusal_from_an_end()
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Refuses = static type => type == "subsystem",
                Program = static session => session.ExitAsync(3),
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);

        SshChannelException refused = await Assert.ThrowsAsync<SshChannelException>(() =>
            connection.OpenSubsystemAsync("sftp", Token)
        );
        Assert.Equal(SshChannelError.RequestRefused, refused.Reason);

        await using SshCommand command = await connection.StartCommandAsync("false", cancellationToken: Token);
        Assert.Equal(new TerminalExit(3), await command.Completion.WaitAsync(Token));
        SshChannelException ended = await Assert.ThrowsAsync<SshChannelException>(() =>
            command.StandardInput.WriteAsync(new byte[1], Token).AsTask()
        );
        Assert.Equal(SshChannelError.Closed, ended.Reason);
        Assert.False(ended.IsTransient);
    }

    // Before anything is sent, with neither the command nor a value in the message, since either may hold a secret.
    [Fact(Timeout = Limit)]
    public async Task What_no_host_can_take_is_refused_before_anything_is_sent()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        Task<(string Type, uint Id, byte[] Extra)> opened = peer.NextOpenAsync();
        var negative = new SshCommandOptions { MaxOutputLength = -1 };
        var nameless = new SshCommandOptions { Environment = new Dictionary<string, string> { [""] = "hunter2" } };
        var shapeless = new SshCommandOptions { Terminal = new SshTerminalOptions { Size = new TerminalSize(-1, 24) } };
        (string Start, Func<Task> Call)[] rows =
        [
            ("The command holds the character U+0000", () => connection.StartCommandAsync("hunter2\0", null, Token)),
            ("The command holds the character U+0000", () => connection.RunCommandAsync("hunter2\0", null, Token)),
            ("MaxOutputLength is -1;", () => connection.StartCommandAsync("id", negative, Token)),
            ("MaxOutputLength is -1;", () => connection.RunCommandAsync("id", negative, Token)),
            ("Environment holds a name", () => connection.RunCommandAsync("id", nameless, Token)),
            ("Terminal.Size is -1 x 24,", () => connection.RunCommandAsync("id", shapeless, Token)),
            ("The name of the subsystem holds the character U+0000", () => connection.OpenSubsystemAsync("sftp\0", Token)),
        ];
        foreach ((string start, Func<Task> call) in rows)
        {
            ArgumentException refused = await Assert.ThrowsAsync<ArgumentException>(call);
            Assert.StartsWith(start, refused.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("hunter2", refused.Message, StringComparison.Ordinal);
        }

        await Assert.ThrowsAsync<ArgumentException>(() => connection.OpenSubsystemAsync("", Token));
        (string Name, Func<Task> Call)[] missing =
        [
            ("command", () => connection.StartCommandAsync(null!, null, Token)),
            ("command", () => connection.RunCommandAsync(null!, null, Token)),
            ("name", () => connection.OpenSubsystemAsync(null!, Token)),
            ("output", () => connection.OpenSubsystemAsync("sftp", null!, Token)),
            ("target", () => connection.OpenTcpAsync(null!, Token)),
        ];
        foreach ((string name, Func<Task> call) in missing)
        {
            Assert.Equal(name, (await Assert.ThrowsAsync<ArgumentNullException>(call)).ParamName);
        }

        await peer.CatchUpAsync();
        Assert.False(opened.IsCompleted);

        // A command that no message can carry is found only once the channel is there, which is closed again.
        await Assert.ThrowsAsync<ArgumentException>(() => connection.RunCommandAsync(new string('x', 40_000), null, Token));
        Assert.Equal("session", (await opened).Type);
        await peer.ReceivedAsync(SshMessage.ChannelClose, Token);
        Assert.Equal(0, (await connection.RunCommandAsync("id", cancellationToken: Token)).Exit.ExitCode);
    }

    // A subsystem is one stream both ways. What the server says beside it is dropped, however much it is.
    [Fact(Timeout = Limit)]
    public async Task A_subsystem_is_one_stream_both_ways()
    {
        PeerSession? seen = null;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    seen = session;
                    await session.Error.WriteAsync(new byte[1024 * 1024]);
                    await session.Input.CopyToAsync(session.Output);
                },
            }
        );
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Limits = new RemoteLimits { InitialChannelWindow = 64 * 1024, MaxChannelWindow = 64 * 1024 };
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        SshSubsystem subsystem = await connection.OpenSubsystemAsync("netconf", Token);
        await subsystem.Stream.WriteAsync("hello"u8.ToArray(), Token);
        byte[] echo = new byte[5];
        await subsystem.Stream.ReadExactlyAsync(echo, Token);
        Assert.Equal("hello"u8, echo);
        Assert.Equal("subsystem", seen!.Start);
        Assert.Equal("netconf", seen.Argument);

        await subsystem.Stream.DisposeAsync();
        await peer.ReceivedAsync(SshMessage.ChannelClose, Token);
        Assert.Equal(new TerminalExit(), await subsystem.Completion.WaitAsync(Token));
        await subsystem.DisposeAsync();
    }

    // For the SFTP client: the output goes to a sink on the receiving loop, and the stream only writes.
    [Fact(Timeout = Limit)]
    public async Task A_subsystem_can_push_its_output()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        byte[] sent = new byte[200_000];
        new Random(2).NextBytes(sent);
        var sink = new CollectingSink(sent.Length);
        await using SshSubsystem subsystem = await connection.OpenSubsystemAsync("sftp", sink, Token);
        Assert.False(subsystem.Stream.CanRead);
        Assert.True(subsystem.Stream.CanWrite);
        await subsystem.Stream.WriteAsync(sent, Token);
        Assert.Equal(sent, await sink.Filled.WaitAsync(Token));
        await peer.DisconnectAsync(11, "Good night.").WaitAsync(Token);
        RemoteConnectionException cause = Assert.IsType<RemoteConnectionException>(await sink.Ended.WaitAsync(Token));
        Assert.Equal(11, cause.DisconnectCode);
    }

    // RFC 4254 section 7.2: the target, and where the connection came from, which here is nowhere. An IPv6 literal goes out as
    // the server's system reads it.
    [Theory(Timeout = Limit)]
    [InlineData("db.internal", "db.internal")]
    [InlineData("10.0.0.7", "10.0.0.7")]
    [InlineData("[2001:db8::7]", "2001:db8::7")]
    [InlineData("fe80::1%eth0", "fe80::1%eth0")]
    public async Task A_tunnel_leads_from_the_server_to_its_target(string host, string sent)
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        Stream tunnel = await connection.OpenTcpAsync(new RemoteEndpoint(host, 5432), Token);
        (string type, _, byte[] extra) = await peer.NextOpenAsync();
        Assert.Equal("direct-tcpip", type);
        byte[] expected =
        [
            .. new byte[] { 0, 0, 0, (byte)sent.Length },
            .. Encoding.ASCII.GetBytes(sent),
            .. new byte[] { 0, 0, 21, 56, 0, 0, 0, 9 },
            .. "127.0.0.1"u8,
            .. new byte[] { 0, 0, 255, 255 },
        ];
        Assert.Equal(expected, extra);

        await tunnel.WriteAsync("select 1;"u8.ToArray(), Token);
        byte[] echo = new byte[9];
        await tunnel.ReadExactlyAsync(echo, Token);
        Assert.Equal("select 1;"u8, echo);
        await tunnel.DisposeAsync();
        await peer.ReceivedAsync(SshMessage.ChannelClose, Token);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => tunnel.ReadAsync(echo, Token).AsTask());
    }

    [Fact(Timeout = Limit)]
    public async Task A_tunnel_that_is_refused_says_why()
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Refuses = static type => type == "direct-tcpip" });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        SshChannelException refused = await Assert.ThrowsAsync<SshChannelException>(() =>
            connection.OpenTcpAsync(new RemoteEndpoint("db.internal", 5432), Token)
        );
        Assert.Equal(SshChannelError.AdministrativelyProhibited, refused.Reason);
        Assert.StartsWith(
            "The server did not open a tunnel to db.internal:5432, because it does not allow it.",
            refused.Message,
            StringComparison.Ordinal
        );
        Assert.False(refused.IsTransient);
        Assert.Equal(new RemoteEndpoint(SshFace.Host, 22), refused.Endpoint);
        Assert.Equal(0, (await connection.RunCommandAsync("id", cancellationToken: Token)).Exit.ExitCode);
    }

    private static string TextOf(ReadOnlyMemory<byte> bytes) => Encoding.ASCII.GetString(bytes.Span);

    // Keeps what it is given until that is as much as was asked for, and tells the end. The receiving loop alone calls it.
    private sealed class CollectingSink(int expected) : IRemoteByteSink
    {
        private readonly List<byte> _bytes = [];
        private readonly TaskCompletionSource<byte[]> _filled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<RemoteException?> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<byte[]> Filled => _filled.Task;

        public Task<RemoteException?> Ended => _ended.Task;

        public void OnData(ReadOnlySpan<byte> data)
        {
            _bytes.AddRange(data);
            if (_bytes.Count >= expected)
            {
                _filled.TrySetResult([.. _bytes]);
            }
        }

        public void OnEnd(RemoteException? cause) => _ended.SetResult(cause);
    }
}
