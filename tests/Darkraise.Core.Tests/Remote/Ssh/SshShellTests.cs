using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh;

// Shells: how one is asked for, and what an ITerminalChannel over SSH does.
public sealed class SshShellTests
{
    private const int Limit = 60_000;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The whole story of a terminal: it opens, shows something, is resized, takes input, and ends with a status.
    [Fact(Timeout = Limit)]
    public async Task A_shell_runs_in_the_terminal_that_was_asked_for()
    {
        PeerSession? seen = null;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    seen = session;
                    await session.Output.WriteAsync("$ "u8.ToArray());
                    byte[] line = new byte[7];
                    await session.Input.ReadExactlyAsync(line);
                    await session.Output.WriteAsync(line);
                    await session.ExitAsync(3);
                },
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        var options = new SshShellOptions
        {
            Terminal = new SshTerminalOptions { TerminalType = "vt100", Size = new TerminalSize(132, 43, 1056, 688) },
            Environment = new Dictionary<string, string> { ["LANG"] = "C.UTF-8", ["LC_TIME"] = "" },
        };
        await using SshShell shell = await connection.OpenShellAsync(options, Token);

        Assert.Equal("$ ", await ReadTextAsync(shell, 2));
        await shell.ResizeAsync(new TerminalSize(120, 40), Token);
        await shell.WriteAsync("exit 3\n"u8.ToArray(), Token);
        Assert.Equal("exit 3\n", await ReadTextAsync(shell, 7));
        Assert.Equal(new TerminalExit(3), await shell.Completion.WaitAsync(Token));
        Assert.Equal(0, await shell.ReadAsync(new byte[1], Token));

        Assert.Equal("session", seen!.ChannelType);
        Assert.Equal("shell", seen.Start);
        Assert.Equal("vt100", seen.TerminalType);
        Assert.Equal(new TerminalSize(120, 40), seen.Size);
        Assert.Equal("C.UTF-8", seen.Environment["LANG"]);
        Assert.Equal("", seen.Environment["LC_TIME"]);
    }

    // RFC 4254 sections 6.2 and 8, byte by byte.
    [Fact(Timeout = Limit)]
    public async Task The_terminal_goes_out_as_the_protocol_has_it()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        var options = new SshShellOptions
        {
            Terminal = new SshTerminalOptions
            {
                TerminalType = "vt100",
                Size = new TerminalSize(132, 43, 1056, 688),
                Modes = new Dictionary<SshTerminalMode, uint>
                {
                    [SshTerminalMode.VIntr] = 3,
                    [SshTerminalMode.OutputSpeed] = 115_200,
                },
            },
        };
        await using SshShell shell = await connection.OpenShellAsync(options, Token);
        byte[] terminal =
        [
            .. new byte[] { 0, 0, 0, 5 },
            .. "vt100"u8,
            .. new byte[] { 0, 0, 0, 132, 0, 0, 0, 43, 0, 0, 4, 32, 0, 0, 2, 176 },
            .. new byte[] { 0, 0, 0, 11, 1, 0, 0, 0, 3, 129, 0, 1, 194, 0, 0 },
        ];
        await ExpectRequestAsync(peer, "pty-req", wantsReply: true, terminal);
        await ExpectRequestAsync(peer, "shell", wantsReply: true, []);

        await using SshShell plain = await connection.OpenShellAsync(cancellationToken: Token);
        byte[] byDefault =
        [
            .. new byte[] { 0, 0, 0, 14 },
            .. "xterm-256color"u8,
            .. new byte[] { 0, 0, 0, 80, 0, 0, 0, 24, 0, 0, 0, 0, 0, 0, 0, 0 },
            .. new byte[] { 0, 0, 0, 6, 42, 0, 0, 0, 1, 0 },
        ];
        await ExpectRequestAsync(peer, "pty-req", wantsReply: true, byDefault);
        await ExpectRequestAsync(peer, "shell", wantsReply: true, []);
    }

    // The table of RFC 4254 section 8 as it stands there, with IUTF8 from RFC 8160.
    [Fact]
    public void The_modes_have_the_numbers_of_the_protocol()
    {
        const string Table =
            "1 VINTR 2 VQUIT 3 VERASE 4 VKILL 5 VEOF 6 VEOL 7 VEOL2 8 VSTART 9 VSTOP 10 VSUSP 11 VDSUSP 12 VREPRINT 13 VWERASE "
            + "14 VLNEXT 15 VFLUSH 16 VSWTCH 17 VSTATUS 18 VDISCARD 30 IGNPAR 31 PARMRK 32 INPCK 33 ISTRIP 34 INLCR 35 IGNCR "
            + "36 ICRNL 37 IUCLC 38 IXON 39 IXANY 40 IXOFF 41 IMAXBEL 42 IUTF8 50 ISIG 51 ICANON 52 XCASE 53 ECHO 54 ECHOE "
            + "55 ECHOK 56 ECHONL 57 NOFLSH 58 TOSTOP 59 IEXTEN 60 ECHOCTL 61 ECHOKE 62 PENDIN 70 OPOST 71 OLCUC 72 ONLCR "
            + "73 OCRNL 74 ONOCR 75 ONLRET 90 CS7 91 CS8 92 PARENB 93 PARODD 128 INPUTSPEED 129 OUTPUTSPEED";
        IEnumerable<string> modes = Enum.GetValues<SshTerminalMode>()
            .Select(static mode => $"{(byte)mode} {mode.ToString().ToUpperInvariant()}");
        Assert.Equal(Table, string.Join(' ', modes));
    }

    // A session opens in two round trips whatever is asked for: the server has every request before it has answered the first.
    [Fact(Timeout = Limit)]
    public async Task The_requests_of_a_shell_do_not_wait_for_one_another()
    {
        var answers = new HeldAnswers();
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Outgoing = answers.Pass });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        var options = new SshShellOptions
        {
            Environment = new Dictionary<string, string>
            {
                ["A"] = "1",
                ["B"] = "2",
                ["C"] = "3",
            },
        };
        answers.HoldRequests = true;
        Task<SshShell> opening = connection.OpenShellAsync(options, Token);
        uint id = (await peer.NextOpenAsync()).Id;
        string[] expected = ["pty-req", "env", "env", "env", "shell"];
        foreach (string type in expected)
        {
            Assert.Equal(type, (await peer.NextRequestAsync()).Type);
        }

        Assert.False(opening.IsCompleted);
        foreach (string _ in expected)
        {
            await peer.SayAsync(SshMessage.ChannelSuccess, id);
        }

        await using SshShell shell = await opening;
    }

    // A command alone waits for one answer: it must not run without the terminal it was to have.
    [Fact(Timeout = Limit)]
    public async Task A_command_waits_until_its_terminal_is_there()
    {
        var answers = new HeldAnswers();
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Outgoing = answers.Pass });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        var options = new SshShellOptions
        {
            Command = "top -d 1",
            Environment = new Dictionary<string, string> { ["LANG"] = "C" },
        };
        answers.HoldRequests = true;
        Task<SshShell> opening = connection.OpenShellAsync(options, Token);
        uint id = (await peer.NextOpenAsync()).Id;
        Assert.Equal("pty-req", (await peer.NextRequestAsync()).Type);
        Assert.Equal("env", (await peer.NextRequestAsync()).Type);

        Task<(string Type, bool WantsReply, byte[] Body)> next = peer.NextRequestAsync();
        await peer.CatchUpAsync();
        Assert.False(next.IsCompleted);
        await peer.SayAsync(SshMessage.ChannelSuccess, id);
        (string type, bool wantsReply, byte[] body) = await next;
        Assert.Equal("exec", type);
        Assert.True(wantsReply);
        Assert.Equal([0, 0, 0, 8, .. "top -d 1"u8], body);

        await peer.SayAsync(SshMessage.ChannelSuccess, id);
        await peer.SayAsync(SshMessage.ChannelSuccess, id);
        await using SshShell shell = await opening;
    }

    // A server that refuses a part of it. The channel is given back, or it would hold one of the server's sessions, and the
    // connection goes on.
    [Theory(Timeout = Limit)]
    [InlineData("pty-req", null)]
    [InlineData("shell", null)]
    [InlineData("pty-req", "top")]
    [InlineData("exec", "top")]
    public async Task A_shell_that_is_refused_closes_its_channel(string refused, string? command)
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Refuses = type => type == refused });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);

        SshChannelException error = await Assert.ThrowsAsync<SshChannelException>(() =>
            connection.OpenShellAsync(new SshShellOptions { Command = command }, Token)
        );
        Assert.Equal(SshChannelError.RequestRefused, error.Reason);
        Assert.False(error.IsTransient);
        Assert.Equal(new RemoteEndpoint(SshFace.Host, 22), error.Endpoint);
        await peer.ReceivedAsync(SshMessage.ChannelClose, Token);

        var types = new List<string> { (await peer.NextRequestAsync()).Type };
        await using SshSubsystem subsystem = await connection.OpenSubsystemAsync("echo", Token);
        while (types[^1] != "subsystem")
        {
            types.Add((await peer.NextRequestAsync()).Type);
        }

        string start = command is null ? "shell" : "exec";
        string[] expected =
            refused == "pty-req" && command is not null ? ["pty-req", "subsystem"] : ["pty-req", start, "subsystem"];
        Assert.Equal(expected, types);
    }

    // The caller gives up when the server has the channel and does not answer the rest.
    [Fact(Timeout = Limit)]
    public async Task A_shell_that_is_cancelled_closes_its_channel()
    {
        var answers = new HeldAnswers();
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Outgoing = answers.Pass });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        answers.HoldRequests = true;
        Task<SshShell> opening = connection.OpenShellAsync(cancellationToken: source.Token);
        await peer.NextRequestAsync();
        await peer.NextRequestAsync();
        await source.CancelAsync();
        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        Assert.Equal(source.Token, cancelled.CancellationToken);
        await peer.ReceivedAsync(SshMessage.ChannelClose, Token);

        answers.HoldRequests = false;
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
    }

    // The connection breaks while none of the requests has an answer. The call throws the cause once. The other requests fail
    // with it as well, and nobody but the open itself can look at that.
    [Fact(Timeout = Limit)]
    public Task A_connection_that_breaks_while_a_shell_opens_leaves_no_failure_unobserved() =>
        LateFailure.IsObservedAsync(async late =>
        {
            var answers = new HeldAnswers();
            await using var peer = new SshServerPeer(new SshServerPeerOptions { Outgoing = answers.Pass });
            await using SshConnection connection = await SshFace.ConnectAsync(peer);
            var options = new SshShellOptions
            {
                Environment = new Dictionary<string, string> { ["A"] = "1", ["B"] = "2" },
            };
            answers.HoldRequests = true;
            Task<SshShell> opening = connection.OpenShellAsync(options, Token);
            string[] expected = ["pty-req", "env", "env", "shell"];
            foreach (string type in expected)
            {
                Assert.Equal(type, (await peer.NextRequestAsync()).Type);
            }

            peer.Cut(late);
            RemoteConnectionException cause = await Assert.ThrowsAsync<RemoteConnectionException>(() => opening);
            Assert.Same(late, cause.InnerException);
        });

    // Each bad value is an ArgumentException that starts with the property and is thrown before anything is sent. What may be a
    // secret, a command or a variable's value, is not in it.
    [Fact(Timeout = Limit)]
    public async Task A_bad_value_of_the_options_is_named_before_anything_is_sent()
    {
        const string Secret = "hunter2";
        List<(string Start, Action<SshShellOptions> Spoil)> rows =
        [
            ("Command holds the character U+0000", options => options.Command = $"login {Secret}\0"),
            ("Terminal is null;", options => options.Terminal = null!),
            ("Terminal.TerminalType is null;", options => options.Terminal.TerminalType = null!),
            ("Terminal.TerminalType holds the character U+0000", options => options.Terminal.TerminalType = "vt100\0"),
            ("Terminal.Size is -1 x 24, 0 x 0 pixels;", options => options.Terminal.Size = new TerminalSize(-1, 24)),
            ("Terminal.Size is 80 x -24, 0 x 0 pixels;", options => options.Terminal.Size = new TerminalSize(80, -24)),
            ("Terminal.Size is 80 x 24, -5 x 0 pixels;", options => options.Terminal.Size = new TerminalSize(80, 24, -5)),
            ("Terminal.Size is 80 x 24, 0 x -5 pixels;", options => options.Terminal.Size = new TerminalSize(80, 24, 0, -5)),
            ("Terminal.Modes is null;", options => options.Terminal.Modes = null!),
            ("Terminal.Modes holds 0,", options => options.Terminal.Modes = Mode(0)),
            ("Terminal.Modes holds 43,", options => options.Terminal.Modes = Mode(43)),
            ("Terminal.Modes holds 160,", options => options.Terminal.Modes = Mode(160)),
            ("Environment is null;", options => options.Environment = null!),
            ("Environment holds a name", options => options.Environment = Variable("", Secret)),
            ("Environment holds a name", options => options.Environment = Variable("A=B", Secret)),
            ("Environment[LANG] is null;", options => options.Environment = Variable("LANG", null!)),
            ("Environment[LANG] holds the character U+0000", options => options.Environment = Variable("LANG", $"{Secret}\0")),
            ("Environment[LA\\u0000NG] holds the character U+0000", options => options.Environment = Variable("LA\0NG", Secret)),
        ];
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        Task<(string Type, uint Id, byte[] Extra)> opened = peer.NextOpenAsync();
        var wrong = new List<string>();
        foreach ((string start, Action<SshShellOptions> spoil) in rows)
        {
            var options = new SshShellOptions();
            spoil(options);
            Exception? error = await Record.ExceptionAsync(() => connection.OpenShellAsync(options, Token));
            if (
                error is not ArgumentException refused
                || refused.GetType() != typeof(ArgumentException)
                || !refused.Message.StartsWith(start, StringComparison.Ordinal)
                || refused.Message.Contains(Secret, StringComparison.Ordinal)
            )
            {
                wrong.Add($"{start} gave {error}");
            }
        }

        Assert.Empty(wrong);
        await peer.CatchUpAsync();
        Assert.False(opened.IsCompleted);
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        Assert.Equal("session", (await opened).Type);

        static Dictionary<SshTerminalMode, uint> Mode(byte number) => new() { [(SshTerminalMode)number] = 1 };
        static Dictionary<string, string> Variable(string name, string value) => new() { [name] = value };
    }

    // The options are read before the call returns: what an application does with them afterwards is not seen.
    [Fact(Timeout = Limit)]
    public async Task Changing_the_options_changes_nothing_about_a_shell_that_opens()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        var variables = new Dictionary<string, string> { ["LANG"] = "C" };
        var options = new SshShellOptions { Environment = variables, Command = "top" };
        Task<SshShell> opening = connection.OpenShellAsync(options, Token);
        variables["LANG"] = "changed";
        options.Command = "changed";
        options.Terminal.TerminalType = "changed";
        await using SshShell shell = await opening;

        byte[] terminal = (await peer.NextRequestAsync()).Body;
        Assert.StartsWith("\0\0\0\u000exterm-256color", Encoding.ASCII.GetString(terminal), StringComparison.Ordinal);
        await ExpectRequestAsync(peer, "env", wantsReply: true, [0, 0, 0, 4, .. "LANG"u8, 0, 0, 0, 1, .. "C"u8]);
        await ExpectRequestAsync(peer, "exec", wantsReply: true, [0, 0, 0, 3, .. "top"u8]);
    }

    // RFC 4254 section 6.7. Nothing answers it, so the call is over when the request is in a packet.
    [Fact(Timeout = Limit)]
    public async Task A_resize_is_sent_without_waiting_for_anybody()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        await SkipStartAsync(peer);

        await shell.ResizeAsync(new TerminalSize(300, 0, 1, 65_536), Token);
        await ExpectRequestAsync(peer, "window-change", wantsReply: false, [0, 0, 1, 44, 0, 0, 0, 0, 0, 0, 0, 1, 0, 1, 0, 0]);
        TerminalSize[] negative = [new(-1, 24), new(80, -1), new(80, 24, -1), new(80, 24, 0, -1)];
        foreach (TerminalSize size in negative)
        {
            ArgumentOutOfRangeException refused = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                shell.ResizeAsync(size, Token).AsTask()
            );
            Assert.Equal("size", refused.ParamName);
        }
    }

    // RFC 4254 section 6.9: a name without SIG, or one of a server's own with an at sign.
    [Fact(Timeout = Limit)]
    public async Task A_signal_goes_out_by_its_name()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        await SkipStartAsync(peer);

        string[] allowed = ["TERM", "USR1", "INFO@openssh.com", "a", new string('X', 64)];
        foreach (string name in allowed)
        {
            await shell.SendSignalAsync(name, Token);
            byte[] body = [0, 0, 0, (byte)name.Length, .. Encoding.ASCII.GetBytes(name)];
            await ExpectRequestAsync(peer, "signal", wantsReply: false, body);
        }

        string[] refused = ["", "SIGTERM", new string('X', 65), "TE RM", "TERM\n", "TERM\0", "KILL,TERM", "TÉRM", "\u007f"];
        foreach (string name in refused)
        {
            ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() =>
                shell.SendSignalAsync(name, Token).AsTask()
            );
            Assert.Equal("signal", error.ParamName);
        }

        await Assert.ThrowsAsync<ArgumentNullException>(() => shell.SendSignalAsync(null!, Token).AsTask());
    }

    // RFC 4335: a uint32 of milliseconds, where 0 leaves the length to the server.
    [Fact(Timeout = Limit)]
    public async Task A_break_goes_out_in_milliseconds_and_tells_whether_it_was_made()
    {
        bool isRefused = false;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions { Refuses = type => type == "break" && Volatile.Read(ref isRefused) }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        await SkipStartAsync(peer);

        (TimeSpan Duration, uint Sent)[] rows =
        [
            (TimeSpan.Zero, 0),
            (TimeSpan.FromMilliseconds(500), 500),
            (TimeSpan.FromTicks(1), 1),
            (TimeSpan.FromTicks(5_000_001), 501),
            (TimeSpan.FromMilliseconds(uint.MaxValue), uint.MaxValue),
        ];
        foreach ((TimeSpan duration, uint sent) in rows)
        {
            Assert.True(await shell.SendBreakAsync(duration, Token));
            byte[] body = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(body, sent);
            await ExpectRequestAsync(peer, "break", wantsReply: true, body);
        }

        Volatile.Write(ref isRefused, true);
        Assert.False(await shell.SendBreakAsync(TimeSpan.FromSeconds(1), Token));
        TimeSpan[] outOfRange = [TimeSpan.FromTicks(-1), TimeSpan.FromMilliseconds(uint.MaxValue) + TimeSpan.FromTicks(1)];
        foreach (TimeSpan duration in outOfRange)
        {
            ArgumentOutOfRangeException error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                shell.SendBreakAsync(duration, Token).AsTask()
            );
            Assert.Equal("duration", error.ParamName);
        }
    }

    // As ITerminalChannel has it: writes that run at once go out in their order, and a disposal ends a shell that was open with an
    // empty exit.
    [Fact(Timeout = Limit)]
    public async Task What_the_interface_promises_holds()
    {
        var typed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var leaving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    byte[] input = new byte[6];
                    await session.Input.ReadExactlyAsync(input);
                    typed.SetResult(Encoding.ASCII.GetString(input));

                    // A program that returns closes the shell from its side.
                    await leaving.Task;
                },
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        await Task.WhenAll(
            shell.WriteAsync("one"u8.ToArray(), Token).AsTask(),
            shell.WriteAsync("two"u8.ToArray(), Token).AsTask()
        );
        Assert.Equal("onetwo", await typed.Task.WaitAsync(Token));

        Assert.False(shell.Completion.IsCompleted);
        await shell.DisposeAsync();
        Assert.Equal(new TerminalExit(), await shell.Completion.WaitAsync(Token));
        leaving.SetResult();
    }

    // A terminal has one screen: what the program writes to its two outputs arrives in the order in which it came.
    [Fact(Timeout = Limit)]
    public async Task Both_outputs_of_a_shell_arrive_as_one()
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    await session.Output.WriteAsync("one "u8.ToArray());
                    await session.Error.WriteAsync("two "u8.ToArray());
                    await session.Output.WriteAsync("three"u8.ToArray());
                    await session.ExitAsync(0);
                },
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        Assert.Equal("one two three", await ReadTextAsync(shell, 13));
        Assert.Equal(0, await shell.ReadAsync(new byte[8], Token));
    }

    // 0 means the end of the output, which an empty buffer would seem to have met.
    [Fact(Timeout = Limit)]
    public async Task An_empty_buffer_is_refused()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        ArgumentException refused = await Assert.ThrowsAsync<ArgumentException>(() =>
            shell.ReadAsync(Memory<byte>.Empty, Token).AsTask()
        );
        Assert.Equal("buffer", refused.ParamName);
    }

    // The contract of ITerminalChannel: output that came before the end stays readable after Completion has completed, and the
    // loop of a terminal emulator ends with 0 and the exit.
    [Fact(Timeout = Limit)]
    public async Task What_came_before_the_end_can_be_read_after_it()
    {
        byte[] sent = new byte[100_000];
        new Random(4).NextBytes(sent);
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = async session =>
                {
                    await session.Output.WriteAsync(sent);
                    await session.ExitBySignalAsync("HUP");
                },
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        Assert.Equal(new TerminalExit(Signal: "HUP"), await shell.Completion.WaitAsync(Token));

        using var received = new MemoryStream();
        byte[] buffer = new byte[4096];
        int read;
        while ((read = await shell.ReadAsync(buffer, Token)) > 0)
        {
            received.Write(buffer, 0, read);
        }

        Assert.Equal(sent, received.ToArray());
    }

    // The server's CLOSE ends what still waits to be sent. Disposing the shell is something else, and shows as such.
    [Fact(Timeout = Limit)]
    public async Task A_shell_tells_the_end_of_its_program_from_its_own()
    {
        var ends = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Program = session => Interlocked.Increment(ref started) == 1 ? ends.Task : session.Input.CopyToAsync(Stream.Null),
            }
        );
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using (SshShell shell = await connection.OpenShellAsync(cancellationToken: Token))
        {
            ends.SetResult();
            Assert.Equal(new TerminalExit(), await shell.Completion.WaitAsync(Token));
            Assert.Equal(0, await shell.ReadAsync(new byte[8], Token));
            await Assert.ThrowsAsync<SshChannelException>(() => shell.WriteAsync(new byte[1], Token).AsTask());
            await Assert.ThrowsAsync<SshChannelException>(() => shell.ResizeAsync(new TerminalSize(80, 24), Token).AsTask());
            await Assert.ThrowsAsync<SshChannelException>(() => shell.SendSignalAsync("TERM", Token).AsTask());
            await Assert.ThrowsAsync<SshChannelException>(() => shell.SendBreakAsync(TimeSpan.Zero, Token).AsTask());
        }

        SshShell own = await connection.OpenShellAsync(cancellationToken: Token);
        await own.DisposeAsync();
        Assert.Equal(new TerminalExit(), await own.Completion.WaitAsync(Token));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => own.ReadAsync(new byte[8], Token).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => own.WriteAsync(new byte[1], Token).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => own.ResizeAsync(new TerminalSize(80, 24), Token).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => own.SendSignalAsync("TERM", Token).AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => own.SendBreakAsync(TimeSpan.Zero, Token).AsTask());
        await own.DisposeAsync();
    }

    private static async Task<string> ReadTextAsync(SshShell shell, int length)
    {
        byte[] bytes = new byte[length];
        int filled = 0;
        while (filled < length)
        {
            int read = await shell.ReadAsync(bytes.AsMemory(filled), Token);
            Assert.NotEqual(0, read);
            filled += read;
        }

        return Encoding.ASCII.GetString(bytes);
    }

    // The two requests that every shell starts with.
    private static async Task SkipStartAsync(SshServerPeer peer)
    {
        Assert.Equal("pty-req", (await peer.NextRequestAsync()).Type);
        Assert.Equal("shell", (await peer.NextRequestAsync()).Type);
    }

    private static async Task ExpectRequestAsync(SshServerPeer peer, string type, bool wantsReply, byte[] body)
    {
        (string Type, bool WantsReply, byte[] Body) request = await peer.NextRequestAsync();
        Assert.Equal(type, request.Type);
        Assert.Equal(wantsReply, request.WantsReply);
        Assert.Equal(body, request.Body);
    }
}

// A keystroke costs no memory.
[Collection(RemoteAllocationsDefinition.Name)]
public sealed class SshShellAllocationTests(ITestOutputHelper output)
{
    private const int Keystrokes = 10_000;
    private const int Runs = 5;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The shell and its channel alone, over the packet seam.
    [Fact(Timeout = 120_000)]
    public async Task A_keystroke_and_its_echo_allocate_nothing_over_the_packet_seam()
    {
        await using var link = new MemoryPacketLink { Echoes = true };
        var channels = new SshChannelMultiplexer(link);
        link.Attach(channels);
        SshSessionStart start = SshSessionStart.Shell(new SshShellOptions());
        await using var shell = new SshShell(await SshSession.OpenAsync(link, channels, start, Token));
        await TypeAsync(shell);
    }

    // All of it, with the transport and its ciphers below.
    [Fact(Timeout = 120_000)]
    public async Task A_keystroke_and_its_echo_allocate_nothing_over_the_transport()
    {
        await using var peer = new SshServerPeer();
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        await TypeAsync(shell);
    }

    // Types and waits for each echo, in one method with its buffers, because one that is awaited in each run would allocate by
    // itself. The first run warms up. The JIT allocates for its own purposes, so there the number is only written down.
    private async Task TypeAsync(SshShell shell)
    {
        CancellationToken token = Token;
        bool isNative = !RuntimeFeature.IsDynamicCodeSupported;
        byte[] key = [(byte)'k'];
        byte[] echo = new byte[16];
        long best = long.MaxValue;
        for (int run = 0; run <= (isNative ? Runs : 1) && best > 0; run++)
        {
            long before = GC.GetTotalAllocatedBytes(precise: true);
            for (int i = 0; i < Keystrokes; i++)
            {
                await shell.WriteAsync(key, token);
                if (await shell.ReadAsync(echo, token) != 1 || echo[0] != key[0])
                {
                    Assert.Fail("The echo is not the keystroke.");
                }
            }

            long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            best = run == 0 ? best : Math.Min(best, allocated);
        }

        output.WriteLine($"The best run allocated {best} bytes for {Keystrokes} keystrokes.");
        if (isNative)
        {
            Assert.Equal(0, best);
        }
    }
}
