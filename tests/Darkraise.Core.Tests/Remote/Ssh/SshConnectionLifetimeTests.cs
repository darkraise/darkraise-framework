using System.Globalization;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Ssh;

// How a connection ends, by either side or by nobody's wish, and what everybody who works on it then sees.
public sealed class SshConnectionLifetimeTests
{
    private const int Limit = 60_000;

    // What an application can be waiting for on an open connection, by the names that BeginAsync knows.
    public static TheoryData<string> Waits =>
        [
            "opening a shell",
            "starting a command",
            "running a command",
            "opening a subsystem",
            "opening a tunnel",
            "reading a shell",
            "writing to a shell",
            "a break",
            "the completion of a shell",
            "reading an output",
            "reading an error output",
            "reading a tunnel",
        ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The network goes away. Whatever waits ends with the one cause, which Closed has too, and connecting again may help.
    [Theory(Timeout = Limit)]
    [MemberData(nameof(Waits))]
    public async Task A_link_that_is_lost_ends_whatever_waits(string wait)
    {
        var answers = new HeldAnswers();
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Program = _ => never.Task, Outgoing = answers.Pass });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        Task waiting = await BeginAsync(wait, connection, answers);
        await peer.CatchUpAsync();
        Assert.False(waiting.IsCompleted);

        peer.Cut();
        RemoteConnectionException cause = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            connection.Closed.WaitAsync(Token)
        );
        Assert.True(cause.IsTransient);
        Assert.Null(cause.Phase);
        Assert.Equal(new RemoteEndpoint(SshFace.Host, 22), cause.Endpoint);
        Assert.Same(cause, await Record.ExceptionAsync(() => waiting.WaitAsync(Token)));
        never.SetResult();
    }

    // The application ends the connection itself. What waits on it must not look like the orderly end of a program.
    [Theory(Timeout = Limit)]
    [MemberData(nameof(Waits))]
    public async Task Disposing_the_connection_ends_whatever_waits(string wait)
    {
        var answers = new HeldAnswers();
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Program = _ => never.Task, Outgoing = answers.Pass });
        SshConnection connection = await SshFace.ConnectAsync(peer);
        Task waiting = await BeginAsync(wait, connection, answers);
        await peer.CatchUpAsync();
        Assert.False(waiting.IsCompleted);

        await connection.DisposeAsync();
        await connection.Closed.WaitAsync(Token);
        RemoteConnectionException ended = await Assert.ThrowsAsync<RemoteConnectionException>(() => waiting.WaitAsync(Token));
        Assert.False(ended.IsTransient);
        never.SetResult();
    }

    // A resize and a signal have no answer: the call ends when its message is in a packet. While the network takes no more it
    // waits, and ends with the connection as everything else does.
    [Theory(Timeout = Limit)]
    [InlineData("a resize", false)]
    [InlineData("a resize", true)]
    [InlineData("a signal to a shell", false)]
    [InlineData("a signal to a shell", true)]
    [InlineData("a signal to a command", false)]
    [InlineData("a signal to a command", true)]
    public async Task What_the_network_does_not_take_ends_with_the_connection(string what, bool isDisposed)
    {
        await using var peer = new SshServerPeer();
        Transport.WatchedStream? wire = null;
        var clock = new ManualClock();
        SshConnectionOptions options = SshFace.OptionsFor(
            new RecordingRoute(
                async (request, token) => wire = new Transport.WatchedStream(await peer.Route.OpenAsync(request, token))
            )
        );
        options.Time = clock;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        SshCommand command = await connection.StartCommandAsync("cat", cancellationToken: Token);
        wire!.HoldWrites();
        await shell.WriteAsync(new byte[1], Token);
        await Transport.TransportRun.UntilAsync(() => wire.IsHolding);

        Task waiting = what switch
        {
            "a resize" => shell.ResizeAsync(new TerminalSize(100, 30), Token).AsTask(),
            "a signal to a shell" => shell.SendSignalAsync("TERM", Token).AsTask(),
            _ => command.SendSignalAsync("TERM", Token).AsTask(),
        };
        Assert.False(waiting.IsCompleted);
        ValueTask ending = default;
        if (isDisposed)
        {
            ending = connection.DisposeAsync();
        }
        else
        {
            peer.Cut();
        }

        // The close waits a while for the write that is under way.
        await clock.AdvanceUntilAsync(connection.Closed, TimeSpan.FromSeconds(1));
        await ending;
        RemoteConnectionException ended = await Assert.ThrowsAsync<RemoteConnectionException>(() => waiting.WaitAsync(Token));
        Assert.Equal(!isDisposed, ended.IsTransient);
        Assert.Same(isDisposed ? null : ended, await Record.ExceptionAsync(() => connection.Closed));
    }

    // Nobody waits for an event that has passed: a call that comes after the loss gets the same cause at once.
    [Fact(Timeout = Limit)]
    public async Task After_the_loss_every_call_gets_its_cause()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        await using SshCommand command = await connection.StartCommandAsync("cat", cancellationToken: Token);
        await using SshSubsystem subsystem = await connection.OpenSubsystemAsync("sftp", Token);
        await using Stream tunnel = await connection.OpenTcpAsync(new RemoteEndpoint("db.internal", 5432), Token);
        peer.Cut();
        RemoteConnectionException cause = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            connection.Closed.WaitAsync(Token)
        );

        byte[] buffer = new byte[8];
        Func<Task>[] calls =
        [
            () => connection.OpenShellAsync(cancellationToken: Token),
            () => connection.StartCommandAsync("id", cancellationToken: Token),
            () => connection.RunCommandAsync("id", cancellationToken: Token),
            () => connection.OpenSubsystemAsync("sftp", Token),
            () => connection.OpenTcpAsync(new RemoteEndpoint("db.internal", 5432), Token),
            () => shell.ReadAsync(buffer, Token).AsTask(),
            () => shell.WriteAsync(buffer, Token).AsTask(),
            () => shell.ResizeAsync(new TerminalSize(80, 24), Token).AsTask(),
            () => shell.SendSignalAsync("TERM", Token).AsTask(),
            () => shell.SendBreakAsync(TimeSpan.Zero, Token).AsTask(),
            () => shell.Completion,
            () => command.StandardInput.WriteAsync(buffer, Token).AsTask(),
            () => command.StandardOutput.ReadAsync(buffer, Token).AsTask(),
            () => command.StandardError.ReadAsync(buffer, Token).AsTask(),
            () => command.SendSignalAsync("TERM", Token).AsTask(),
            () => command.Completion,
            () => subsystem.Stream.WriteAsync(buffer, Token).AsTask(),
            () => subsystem.Stream.ReadAsync(buffer, Token).AsTask(),
            () => subsystem.Completion,
            () => tunnel.WriteAsync(buffer, Token).AsTask(),
            () => tunnel.ReadAsync(buffer, Token).AsTask(),
        ];
        for (int i = 0; i < calls.Length; i++)
        {
            Exception? error = await Record.ExceptionAsync(calls[i]);
            Assert.True(ReferenceEquals(cause, error), $"Call {i} gave {error}");
        }
    }

    // A call on a connection that its owner has disposed is the owner's mistake. What was opened on it and still has output keeps
    // that for its reader, and then says that the connection was closed, each time it is asked.
    [Fact(Timeout = Limit)]
    public async Task After_the_disposal_the_connection_takes_no_call_and_its_channels_say_why()
    {
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    await session.Output.WriteAsync("left over"u8.ToArray());
                    await never.Task;
                },
            }
        );
        SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        byte[] buffer = new byte[16];
        Assert.Equal(1, await shell.ReadAsync(buffer.AsMemory(0, 1), Token));
        await connection.DisposeAsync();
        never.SetResult();

        Func<Task>[] calls =
        [
            () => connection.OpenShellAsync(cancellationToken: Token),
            () => connection.StartCommandAsync("id", cancellationToken: Token),
            () => connection.RunCommandAsync("id", cancellationToken: Token),
            () => connection.OpenSubsystemAsync("sftp", Token),
            () => connection.OpenTcpAsync(new RemoteEndpoint("db.internal", 5432), Token),
        ];
        foreach (Func<Task> call in calls)
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(call);
        }

        Assert.Equal(8, await shell.ReadAsync(buffer, Token));
        Assert.Equal("eft over"u8, buffer[..8]);
        for (int i = 0; i < 2; i++)
        {
            RemoteConnectionException ended = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                shell.ReadAsync(buffer, Token).AsTask()
            );
            Assert.False(ended.IsTransient);
        }

        Assert.Equal("password", connection.Info.AuthenticationMethod);
        Assert.True(connection.Closed.IsCompletedSuccessfully);
    }

    // RFC 4253 section 11.1: the code says whether to come back. The text is the server's, and escaped.
    [Theory(Timeout = Limit)]
    [InlineData(2, false)]
    [InlineData(11, true)]
    [InlineData(12, true)]
    [InlineData(14, false)]
    public async Task A_server_that_says_goodbye_is_quoted(int code, bool isTransient)
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await peer.DisconnectAsync((uint)code, "going\r\ndown\u001b[2J").WaitAsync(Token);
        RemoteConnectionException cause = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            connection.Closed.WaitAsync(Token)
        );
        Assert.Equal(code, cause.DisconnectCode);
        Assert.Equal("going\\r\\ndown\\u001B[2J", cause.DisconnectMessage);
        Assert.Equal(isTransient, cause.IsTransient);
        Assert.Null(cause.Phase);
    }

    [Fact(Timeout = Limit)]
    public async Task A_connection_can_be_disposed_by_many_and_again()
    {
        await using var peer = new SshServerPeer();
        SshConnection connection = await SshFace.ConnectAsync(peer);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () => await connection.DisposeAsync(), Token)));
        Assert.True(connection.Closed.IsCompletedSuccessfully);
        await connection.DisposeAsync();
        await peer.Completion.WaitAsync(Token);
    }

    // What an application does behind an await runs on the thread pool and never on a loop of the connection. Here it blocks its
    // thread until the connection has done something more, which one whose loop is blocked would never do.
    [Theory(Timeout = Limit)]
    [InlineData("a connect")]
    [InlineData("an open")]
    [InlineData("a read")]
    [InlineData("a write")]
    [InlineData("an answer")]
    [InlineData("a completion")]
    [InlineData("the end of the connection")]
    public async Task An_application_may_block_behind_any_await(string awaited)
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        switch (awaited)
        {
            case "an open":
                await connection.OpenTcpAsync(new RemoteEndpoint("db.internal", 5432), Token);
                break;
            case "a read":
                SshShell reader = await connection.OpenShellAsync(cancellationToken: Token);
                Task<int> read = reader.ReadAsync(new byte[8], Token).AsTask();
                await reader.WriteAsync(new byte[1], Token);
                Assert.Equal(1, await read);
                break;
            case "a write":
                SshShell writer = await connection.OpenShellAsync(cancellationToken: Token);
                await writer.WriteAsync(new byte[1], Token);
                break;
            case "an answer":
                SshShell asker = await connection.OpenShellAsync(cancellationToken: Token);
                Assert.True(await asker.SendBreakAsync(TimeSpan.Zero, Token));
                break;
            case "a completion":
                SshCommand command = await connection.StartCommandAsync("cat", cancellationToken: Token);
                Task<TerminalExit> completion = command.Completion;
                command.StandardInput.Dispose();
                Assert.Equal(new TerminalExit(0), await completion.WaitAsync(Token));
                break;
            case "the end of the connection":
                Task closed = connection.Closed;
                peer.Cut();
                await closed.WaitAsync(Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                break;
        }

        // From here on without an await: this is the thread that the last one went on.
        TimeSpan limit = TimeSpan.FromSeconds(30);
        if (awaited != "the end of the connection")
        {
            Assert.True(connection.RunCommandAsync("true", cancellationToken: Token).Wait(limit));
        }

        Assert.True(connection.DisposeAsync().AsTask().Wait(limit));
    }

    // Nothing links the two connections but the stream. When the one that carries it is lost or disposed, the other ends with the
    // very exception that the stream throws. A proxy in between changes nothing, because a proxy route hands the stream on as it
    // is.
    [Theory(Timeout = Limit)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_connection_through_another_one_ends_with_its_cause(bool throughProxy, bool isDisposed)
    {
        await using var target = new SshServerPeer(new SshServerPeerOptions { Identification = "SSH-2.0-Target" });
        await using var host = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    if (throughProxy)
                    {
                        await PlaySocks5Async(session);
                    }

                    await target.ServeAsync(new JoinedStream(session.Input, session.Output), Token);
                },
            }
        );
        SshConnection jump = await SshFace.ConnectAsync(host);
        var tunnel = new RecordingRoute((request, token) => jump.OpenTcpAsync(request.Target, token));
        ConnectionRoute route = throughProxy ? new Socks5Route(new RemoteEndpoint("proxy.test", 1080)) { Via = tunnel } : tunnel;
        await using SshConnection routed = await SshConnection.ConnectAsync(SshFace.OptionsFor(route), Token);
        Assert.Equal("SSH-2.0-Target", routed.Info.ServerIdentification);
        Assert.Equal(0, (await routed.RunCommandAsync("true", cancellationToken: Token)).Exit.ExitCode);
        await using SshShell shell = await routed.OpenShellAsync(cancellationToken: Token);
        Task<int> read = shell.ReadAsync(new byte[8], Token).AsTask();

        RemoteConnectionException? cause = null;
        if (isDisposed)
        {
            await jump.DisposeAsync();
        }
        else
        {
            host.Cut();
            cause = await Assert.ThrowsAsync<RemoteConnectionException>(() => jump.Closed.WaitAsync(Token));
        }

        RemoteConnectionException ended = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            routed.Closed.WaitAsync(Token)
        );
        Assert.Equal(!isDisposed, ended.IsTransient);
        Assert.True(cause is null || ReferenceEquals(cause, ended));
        Assert.Same(ended, await Record.ExceptionAsync(() => read));
        await jump.DisposeAsync();
    }

    // The other way round: ending the routed connection gives the tunnel back, and the jump host goes on.
    [Fact(Timeout = Limit)]
    public async Task A_connection_through_another_one_leaves_it_as_it_was()
    {
        await using var target = new SshServerPeer();
        await using var host = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = session =>
                    session.Target is null
                        ? session.ExitAsync(0)
                        : target.ServeAsync(new JoinedStream(session.Input, session.Output), Token),
            }
        );
        await using SshConnection jump = await SshFace.ConnectAsync(host);
        var route = new RecordingRoute((request, token) => jump.OpenTcpAsync(request.Target, token));
        await using (SshConnection routed = await SshConnection.ConnectAsync(SshFace.OptionsFor(route), Token))
        {
            Assert.Equal(0, (await routed.RunCommandAsync("true", cancellationToken: Token)).Exit.ExitCode);
        }

        await host.ReceivedAsync(SshMessage.ChannelClose, Token);
        await target.Completion.WaitAsync(Token);
        Assert.Equal(0, (await jump.RunCommandAsync("true", cancellationToken: Token)).Exit.ExitCode);
    }

    // Fifty commands side by side, each with its own bytes on both outputs and its own status.
    [Fact(Timeout = Limit)]
    public async Task Fifty_commands_at_once_keep_their_results_apart()
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = static async session =>
                {
                    int number = int.Parse(session.Argument, CultureInfo.InvariantCulture);
                    await session.Output.WriteAsync(BytesOf(number, number * 1_500));
                    await session.Error.WriteAsync(BytesOf(number + 100, number * 700));
                    await session.ExitAsync((uint)number);
                },
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        SshCommandResult[] results = await Task.WhenAll(
            Enumerable
                .Range(0, 50)
                .Select(number =>
                    connection.RunCommandAsync(number.ToString(CultureInfo.InvariantCulture), cancellationToken: Token)
                )
        );
        for (int number = 0; number < results.Length; number++)
        {
            Assert.Equal(number, results[number].Exit.ExitCode);
            Assert.Equal(BytesOf(number, number * 1_500), results[number].StandardOutput.ToArray());
            Assert.Equal(BytesOf(number + 100, number * 700), results[number].StandardError.ToArray());
        }

        await peer.CatchUpAsync();
        Assert.Equal(0, peer.OpenSessions);
    }

    // The keys are replaced in the middle of the work. Nothing of it shows above: the verifier is not asked again, and the
    // progress of the connect is told nothing any more.
    [Fact(Timeout = Limit)]
    public async Task New_keys_in_the_middle_of_the_work_are_not_seen()
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { RekeyAfterPackets = 20 });
        var verifier = new StubVerifier();
        var progress = new RecordingProgress();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.HostKeyVerifier = verifier;
        options.Progress = progress;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        await using SshCommand command = await connection.StartCommandAsync("cat", cancellationToken: Token);
        byte[] sent = BytesOf(7, 3_000_000);
        byte[] received = new byte[sent.Length];
        Task reading = command.StandardOutput.ReadExactlyAsync(received, Token).AsTask();
        await command.StandardInput.WriteAsync(sent, Token);
        await reading;
        Assert.Equal(sent, received);
        Assert.Single(verifier.Asked);
        Assert.Equal(RemotePhase.Authentication, progress.Steps.Last().Phase);
        await command.StandardInput.DisposeAsync();
        Assert.Equal(new TerminalExit(0), await command.Completion.WaitAsync(Token));
    }

    // Eight users of one connection, which is disposed, cut or closed by the server at a moment that the seed decides. Each of
    // them is through soon after, in order or with an exception that the contract allows, and what came back was right.
    [Theory(Timeout = Limit)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_connection_that_ends_at_any_moment_leaves_nobody_waiting(int seed)
    {
        var random = new Random(seed);
        for (int round = 0; round < 12; round++)
        {
            await using var peer = new SshServerPeer();
            SshConnection connection = await SshFace.ConnectAsync(peer);
            Task[] users = [.. Enumerable.Range(0, 8).Select(_ => UseAsync(connection, random.Next(6)))];
            for (int pause = random.Next(3_000); pause > 0; pause--)
            {
                await Task.Yield();
            }

            switch (random.Next(4))
            {
                case 0:
                    await connection.DisposeAsync();
                    break;
                case 1:
                    peer.Cut();
                    break;
                case 2:
                    peer.Cut(new IOException("Connection reset by peer."));
                    break;
                default:
                    await peer.DisconnectAsync(11, "Good night.").WaitAsync(Token);
                    break;
            }

            await Task.WhenAll(users).WaitAsync(Token);
            await connection.DisposeAsync();
            Assert.True(connection.Closed.IsCompleted);
        }
    }

    // Begins what the name says on a server whose programs do nothing, and returns it as it waits.
    private static async Task<Task> BeginAsync(string wait, SshConnection connection, HeldAnswers answers)
    {
        byte[] buffer = new byte[8];
        switch (wait)
        {
            case "opening a shell":
                answers.HoldOpens = true;
                return connection.OpenShellAsync(cancellationToken: Token);
            case "starting a command":
                answers.HoldRequests = true;
                return connection.StartCommandAsync("id", cancellationToken: Token);
            case "running a command":
                return connection.RunCommandAsync("id", cancellationToken: Token);
            case "opening a subsystem":
                answers.HoldRequests = true;
                return connection.OpenSubsystemAsync("sftp", Token);
            case "opening a tunnel":
                answers.HoldOpens = true;
                return connection.OpenTcpAsync(new RemoteEndpoint("db.internal", 5432), Token);
            case "reading a tunnel":
                Stream tunnel = await connection.OpenTcpAsync(new RemoteEndpoint("db.internal", 5432), Token);
                return tunnel.ReadAsync(buffer, Token).AsTask();
            case "reading an output":
                SshCommand first = await connection.StartCommandAsync("id", cancellationToken: Token);
                return first.StandardOutput.ReadAsync(buffer, Token).AsTask();
            case "reading an error output":
                SshCommand second = await connection.StartCommandAsync("id", cancellationToken: Token);
                return second.StandardError.ReadAsync(buffer, Token).AsTask();
        }

        SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        switch (wait)
        {
            case "reading a shell":
                return shell.ReadAsync(buffer, Token).AsTask();
            case "writing to a shell":
                // The server grants 2 MiB, and its program reads none of it.
                return shell.WriteAsync(new byte[3 * 1024 * 1024], Token).AsTask();
            case "a break":
                answers.HoldRequests = true;
                return shell.SendBreakAsync(TimeSpan.Zero, Token).AsTask();
            case "the completion of a shell":
                return shell.Completion;
            default:
                throw new ArgumentException($"Nothing here waits for {wait}.", nameof(wait));
        }
    }

    // One user of a connection that may end at any moment, over a server that echoes.
    private static async Task UseAsync(SshConnection connection, int kind)
    {
        byte[] sent = BytesOf(kind, 40_000);
        try
        {
            switch (kind)
            {
                case 0:
                    SshCommandResult result = await connection.RunCommandAsync("true", cancellationToken: Token);
                    Assert.Equal(new TerminalExit(0), result.Exit);
                    break;
                case 1:
                    await using (SshShell shell = await connection.OpenShellAsync(cancellationToken: Token))
                    {
                        await shell.ResizeAsync(new TerminalSize(100, 30), Token);
                        await shell.SendSignalAsync("WINCH", Token);
                        Assert.True(await shell.SendBreakAsync(TimeSpan.Zero, Token));
                    }

                    break;
                case 2:
                    await using (SshCommand command = await connection.StartCommandAsync("cat", cancellationToken: Token))
                    {
                        await ExpectEchoAsync(command.StandardInput, command.StandardOutput, sent);
                        await command.StandardInput.DisposeAsync();
                        Assert.Equal(new TerminalExit(0), await command.Completion.WaitAsync(Token));
                    }

                    break;
                case 3:
                    await using (SshSubsystem subsystem = await connection.OpenSubsystemAsync("echo", Token))
                    {
                        await ExpectEchoAsync(subsystem.Stream, subsystem.Stream, sent);
                    }

                    break;
                case 4:
                    await using (Stream tunnel = await connection.OpenTcpAsync(new RemoteEndpoint("echo.internal", 7), Token))
                    {
                        await ExpectEchoAsync(tunnel, tunnel, sent);
                    }

                    break;
                default:
                    using (var source = CancellationTokenSource.CreateLinkedTokenSource(Token))
                    {
                        source.CancelAfter(TimeSpan.FromMilliseconds(1));
                        await connection.RunCommandAsync("cat", cancellationToken: source.Token);
                    }

                    break;
            }
        }
        catch (Exception e) when (e is RemoteConnectionException or ObjectDisposedException or OperationCanceledException)
        {
            // The connection ended first, or this user gave up.
        }
    }

    private static async Task ExpectEchoAsync(Stream input, Stream output, byte[] sent)
    {
        byte[] received = new byte[sent.Length];
        Task reading = output.ReadExactlyAsync(received, Token).AsTask();
        try
        {
            await input.WriteAsync(sent, Token);
        }
        finally
        {
            // It ends with the connection too, and has nobody else to look at how.
            await reading.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        await reading;
        Assert.Equal(sent, received);
    }

    // The server's side of RFC 1928 without a login, up to the first byte of the tunnel. The target is a name.
    private static async Task PlaySocks5Async(PeerSession session)
    {
        Assert.Equal(new RemoteEndpoint("proxy.test", 1080), session.Target);
        await session.Input.ReadExactlyAsync(new byte[3]);
        await session.Output.WriteAsync(new byte[] { 5, 0 });
        byte[] head = new byte[5];
        await session.Input.ReadExactlyAsync(head);
        await session.Input.ReadExactlyAsync(new byte[head[4] + 2]);
        await session.Output.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 });
    }

    private static byte[] BytesOf(int seed, int length)
    {
        byte[] bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    // The two directions of a channel as the one stream that a server serves its client on.
    private sealed class JoinedStream(Stream input, Stream output) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            input.ReadAsync(buffer, cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            output.WriteAsync(buffer, cancellationToken);

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                input.Dispose();
                output.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
