using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Sample;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sample;

// darkraise-remote-sample connect against the scripted server on a loopback port, with a person in memory at its terminal. Each
// test has an ssh_config and a known_hosts file of its own. What would look into the ~/.ssh of this machine throws.
public sealed class ConnectTests
{
    private const int Limit = 30_000;
    private const string Passphrase = "a passphrase";
    private const string TrustCue = "Trust this key";
    private const string PasswordCue = "Password of user@127.0.0.1";
    private const string WeakCue = "Allow that for this one connect?";

    private static readonly UserFiles NoFiles = new(
        static () => throw new InvalidOperationException("the known_hosts file of the user"),
        static () => throw new InvalidOperationException("the ssh_config files of the user")
    );

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string Fingerprint => PeerKeys.Ed25519Host.PublicKey.Fingerprint;

    [Fact(Timeout = Limit)]
    public async Task A_host_is_reached_by_its_name_through_its_jump_host_and_the_status_is_that_of_the_shell()
    {
        await using var server = new SampleServer { Program = Shell(static session => SayAsync(session, "hello", 7)) };
        var terminal = new ScriptedTerminal();

        int code = await RunAsync(
            server,
            terminal,
            $"Host inner\n  HostName 127.0.0.1\n  Port 22\n  ProxyJump web\n",
            host: "inner"
        );

        Assert.True(code == 7, terminal.Shown);
        Assert.Equal("hello 100x40", terminal.Output);
        Assert.Equal(2, server.Servers);
        Assert.Contains("Connected to SSH-2.0-Peer_1.0", terminal.Shown);
        Assert.Contains($"host key  ssh-ed25519 {Fingerprint}, by ssh-ed25519", terminal.Shown);
        Assert.Contains("login by  publickey", terminal.Shown);
        Assert.DoesNotContain("WEAK", terminal.Shown);
        Assert.False(terminal.IsRaw);
    }

    [Theory(Timeout = Limit)]
    [InlineData("yes\r", true)]
    [InlineData("no\r", false)]
    [InlineData("y\r", false)]
    [InlineData("YES\r", false)]
    [InlineData("\r", false)]
    [InlineData("\u0004", false)]
    public async Task An_unknown_host_is_shown_and_yes_alone_lets_it_in(string typed, bool isTrusted)
    {
        await using var server = new SampleServer { KnownHosts = "", Program = Shell(static session => session.ExitAsync(0)) };
        var terminal = new ScriptedTerminal().When(TrustCue, typed);

        int code = await RunAsync(server, terminal);

        Assert.Equal(isTrusted ? 0 : 255, code);
        Assert.Contains("The ssh-ed25519 key of 127.0.0.1", terminal.Shown);
        Assert.Contains(Fingerprint, terminal.Shown);
        Assert.Contains("the host has signed with ssh-ed25519.", terminal.Shown);
        IReadOnlyList<SshPublicKey> stored = await new KnownHostsFile(server.PathOf("known_hosts")).GetKeysAsync(
            server.Endpoint,
            Token
        );
        Assert.Equal(isTrusted ? [server.ShownKey.PublicKey] : [], stored);
        if (!isTrusted)
        {
            Assert.Equal(0, await server.LoginsAsync());
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_changed_key_is_refused_with_both_fingerprints_and_the_file_and_no_question()
    {
        SshPublicKey stored = PeerKeys.OtherEd25519Host.PublicKey;
        await using var server = new SampleServer { KnownHosts = $"HOST {stored}\n" };
        var terminal = new ScriptedTerminal().When("key", "yes\r");

        Assert.Equal(255, await RunAsync(server, terminal));

        Assert.Equal(0, terminal.Reads);
        Assert.Equal(0, await server.LoginsAsync());
        Assert.Contains($"has shown ssh-ed25519 {Fingerprint}, which was not accepted", terminal.Shown);
        Assert.Contains($"known by ssh-ed25519 {stored.Fingerprint} ({server.PathOf("known_hosts")}:1)", terminal.Shown);
        Assert.Contains("Somebody may be in between.", terminal.Shown);
    }

    // The file has an authority for the host, which has shown a bare key, or says that its key was stolen.
    [Theory(Timeout = Limit)]
    [InlineData("@cert-authority", "certificate problem: Missing")]
    [InlineData("@revoked", "revoked")]
    public async Task A_host_whose_certificate_is_missing_or_whose_key_is_revoked_is_refused_without_a_question(
        string mark,
        string words
    )
    {
        SshPublicKey named = mark == "@revoked" ? PeerKeys.Ed25519Host.PublicKey : PeerKeys.OtherEd25519Host.PublicKey;
        await using var server = new SampleServer { KnownHosts = $"{mark} HOST {named}\n" };
        var terminal = new ScriptedTerminal().When("key", "yes\r");

        Assert.Equal(255, await RunAsync(server, terminal));

        Assert.Equal(0, terminal.Reads);
        Assert.Equal(0, await server.LoginsAsync());
        Assert.Contains(words, terminal.Shown);
    }

    [Theory(Timeout = Limit)]
    [InlineData("a passphrase\r", null, 0)]
    [InlineData("wrong\r", "a passphrase\r", 0)]
    [InlineData("\r", null, 255)]
    [InlineData("\u0004", null, 255)]
    public async Task A_passphrase_is_asked_for_and_not_shown(string first, string? second, int expected)
    {
        (SshPrivateKey user, string file) = MakeKeyWithPassphrase();
        await using var server = new SampleServer
        {
            User = user,
            KeyFile = file,
            Methods = ["publickey"],
            Program = Shell(static session => session.ExitAsync(0)),
        };
        var terminal = new ScriptedTerminal().When("Passphrase of ", first);
        if (second is not null)
        {
            terminal.When("That does not open it. Passphrase of ", second);
        }

        int code = await RunAsync(server, terminal);

        Assert.True(code == expected, terminal.Shown);
        Assert.DoesNotContain("wrong", terminal.Shown);
        Assert.DoesNotContain(Passphrase, terminal.Shown);
        Assert.Equal(second is null ? 1 : 2, terminal.Asked);
    }

    [Theory(Timeout = Limit)]
    [InlineData("password", PasswordCue, "password\r", null, 0)]
    [InlineData("password", PasswordCue, "wrong\r", "password\r", 0)]
    [InlineData("password", PasswordCue, "\r", null, 255)]
    [InlineData("password", PasswordCue, "\u0004", null, 255)]
    [InlineData("keyboard-interactive", "Password: ", "password\r", null, 0)]
    [InlineData("keyboard-interactive", "Password: ", "wrong\r", "password\r", 0)]
    [InlineData("keyboard-interactive", "Password: ", "\u0004", null, 255)]
    public async Task A_password_is_asked_for_and_not_shown(string method, string cue, string first, string? second, int expected)
    {
        await using var server = new SampleServer { Methods = [method], Program = Shell(static session => session.ExitAsync(0)) };
        var terminal = new ScriptedTerminal().When(cue, first);
        if (second is not null)
        {
            terminal.When(cue, second);
        }

        int code = await RunAsync(server, terminal);

        Assert.True(code == expected, terminal.Shown);
        Assert.DoesNotContain("wrong", terminal.Shown);
        Assert.Contains($"user@{server.Endpoint}", terminal.Shown);
        if (expected == 0)
        {
            Assert.Contains($"login by  {method}", terminal.Shown);
        }
    }

    // A second question gets an answer of its own, and not the password again.
    [Fact(Timeout = Limit)]
    public async Task Each_prompt_of_a_server_gets_its_own_answer()
    {
        await using var server = new SampleServer
        {
            Methods = ["keyboard-interactive"],
            Code = "123",
            Program = Shell(static session => session.ExitAsync(0)),
        };
        var terminal = new ScriptedTerminal().When("Password: ", "password\r").When("Code: ", "123\r");

        Assert.Equal(0, await RunAsync(server, terminal));

        Assert.Equal(["password", "123"], await server.AnswersAsync());
    }

    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_old_server_is_reached_after_a_yes_that_was_told_what_is_weak(bool isYes)
    {
        await using var server = new SampleServer { IsOld = true, Program = Shell(static session => session.ExitAsync(0)) };
        var terminal = new ScriptedTerminal().When(WeakCue, isYes ? "yes\r" : "no\r");

        int code = await RunAsync(server, terminal);

        Assert.True(code == (isYes ? 0 : 255), terminal.Shown);
        Assert.Contains("diffie-hellman-group14-sha1", terminal.Shown);
        Assert.Contains("RSA keys from 1,024 bits", terminal.Shown);
        Assert.Equal(isYes, terminal.Shown.Contains("WEAK      diffie-hellman-group14-sha1, ssh-rsa", StringComparison.Ordinal));
        Assert.Equal(isYes, await server.LoginsAsync() > 0);
    }

    // The login alone may be old, and a yes is no help where the server has nothing that Legacy has either.
    [Theory(Timeout = Limit)]
    [InlineData("ssh-rsa", null, 0, 1)]
    [InlineData(null, "aes128-cbc", 255, 0)]
    public async Task The_question_comes_where_it_may_help_alone(string? login, string? cipher, int expected, int questions)
    {
        await using var server = new SampleServer
        {
            User = PeerKeys.RsaUser,
            KeyFile = PeerKeys.RsaUserFile,
            LoginAlgorithms = login is null ? null : [login],
            Ciphers = cipher is null ? null : [cipher],
            Methods = ["publickey"],
            Program = Shell(static session => session.ExitAsync(0)),
        };
        var terminal = new ScriptedTerminal().When(WeakCue, "yes\r");

        int code = await RunAsync(server, terminal);

        Assert.True(code == expected, terminal.Shown);
        Assert.Equal(questions, terminal.Asked);
    }

    [Fact(Timeout = Limit)]
    public async Task A_yes_to_what_is_weak_is_for_one_connect_and_for_no_jump_host()
    {
        await using var server = new SampleServer { IsOld = true, Program = Shell(static session => session.ExitAsync(0)) };
        for (int start = 0; start < 2; start++)
        {
            var again = new ScriptedTerminal().When(WeakCue, "yes\r");
            Assert.Equal(0, await RunAsync(server, again));
            Assert.Equal(1, again.Asked);
        }

        const string Behind = "Host inner\n  HostName 127.0.0.1\n  Port 22\n  ProxyJump web\n";
        foreach (bool isLegacy in new[] { false, true })
        {
            var terminal = new ScriptedTerminal().When(WeakCue, "yes\r");

            Assert.Equal(
                255,
                await RunAsync(server, terminal, Behind, host: "inner", change: given => given with { IsLegacy = isLegacy })
            );

            Assert.Equal(0, terminal.Reads);
            Assert.Contains("Nobody is asked about a jump host", terminal.Shown);
        }
    }

    [Fact(Timeout = Limit)]
    public async Task Legacy_on_the_command_line_asks_nobody()
    {
        await using var server = new SampleServer { IsOld = true, Program = Shell(static session => session.ExitAsync(0)) };
        var terminal = new ScriptedTerminal();

        Assert.Equal(0, await RunAsync(server, terminal, change: static given => given with { IsLegacy = true }));

        Assert.Equal(0, terminal.Asked);
        Assert.Contains("WEAK", terminal.Shown);
    }

    [Fact(Timeout = Limit)]
    public async Task A_security_key_of_an_agent_says_that_it_waits()
    {
        SshPrivateKey key = SoftwareSecurityKey.Create(SshSignatureAlgorithm.SecurityKeyEd25519);
        var agent = new ScriptedAgent(key);
        await using var server = new SampleServer { User = key, Program = Shell(static session => session.ExitAsync(0)) };
        var terminal = new ScriptedTerminal();

        int code = await RunAsync(server, terminal, change: given => given with { Agent = agent });

        Assert.True(code == 0, terminal.Shown);
        Assert.Contains($"Touch the security key {key.PublicKey.Fingerprint} (the scripted agent's key)", terminal.Shown);
    }

    // The key of the files is another one, which the server would refuse.
    [Fact(Timeout = Limit)]
    public async Task A_key_of_the_command_line_takes_the_place_of_that_of_the_files()
    {
        (SshPrivateKey user, string file) = MakeKeyWithPassphrase();
        await using var server = new SampleServer { User = user, Program = Shell(static session => session.ExitAsync(0)) };
        string[] line = ["connect", "web", "--key", SampleServer.KeyFileOf(file)];
        string? key = ConnectArguments.Parse(line, out _)?.KeyFile;
        Assert.NotNull(key);
        var terminal = new ScriptedTerminal().When("Passphrase of ", $"{Passphrase}\r");

        int code = await RunAsync(server, terminal, change: given => given with { KeyFile = key });

        Assert.True(code == 0, terminal.Shown);
        Assert.Equal(1, terminal.Asked);
        Assert.Contains("login by  publickey", terminal.Shown);
        Assert.Equal(0, server.RefusedKeys);
    }

    // The agent of the test at a real pipe or socket, which `--agent` names by its path alone.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_agent_is_reached_by_the_path_of_its_pipe_or_socket(bool isPipe)
    {
        Assert.SkipWhen(isPipe && !OperatingSystem.IsWindows(), "Windows alone has pipes with a path.");
        Assert.SkipUnless(isPipe || Socket.OSSupportsUnixDomainSockets, "This system has no such sockets.");
        SshPrivateKey user = PeerKeys.RsaUser;
        await using var server = new SampleServer { User = user, Program = Shell(static session => session.ExitAsync(0)) };
        var agent = new ScriptedAgent(user);
        string name = $"darkraise-{Guid.NewGuid():N}";
        string path = isPipe ? $@"\\.\pipe\{name}" : Path.Combine(Path.GetTempPath(), name[..18]);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        if (!isPipe)
        {
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen();
        }

        Task serving = ServeAsync();
        try
        {
            SshAgentConnector? named = ConnectArguments.Parse(["connect", "web", "--agent", path], out _)?.Agent;
            Assert.NotNull(named);
            var terminal = new ScriptedTerminal();

            int code = await RunAsync(server, terminal, change: given => given with { Agent = named });

            Assert.True(code == 0, terminal.Shown);
            Assert.Contains("login by  publickey", terminal.Shown);
            Assert.True(agent.Connections > 0);
        }
        finally
        {
            await over.CancelAsync();
            await serving;
            if (!isPipe)
            {
                File.Delete(path);
            }
        }

        // One client after another, until the test is over.
        async Task ServeAsync()
        {
            try
            {
                while (true)
                {
                    await using Stream client = await AcceptAsync();
                    await using Stream answers = await agent.ConnectAsync(over.Token);
                    Task back = answers.CopyToAsync(client, over.Token);
                    await client.CopyToAsync(answers, over.Token);
                    await answers.DisposeAsync();
                    await back.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                }
            }
            catch (OperationCanceledException) { }
        }

        async Task<Stream> AcceptAsync()
        {
            if (!isPipe)
            {
                return new NetworkStream(await listener.AcceptAsync(over.Token), ownsSocket: true);
            }

            var pipe = new NamedPipeServerStream(
                name,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous
            );
            await pipe.WaitForConnectionAsync(over.Token);
            return pipe;
        }
    }

    // The program is no terminal of its own: what the shell draws is for the one it runs in.
    [Theory(Timeout = Limit)]
    [InlineData("screen", "", "screen")]
    [InlineData(null, "", "xterm-256color")]
    [InlineData("screen", "SetEnv TERM=xterm-256color\n", "xterm-256color")]
    [InlineData("screen", "SetEnv OTHER=1\n", "screen")]
    public async Task The_shell_is_told_which_terminal_it_has(string? type, string configuration, string expected)
    {
        string? told = null;
        await using var server = new SampleServer
        {
            Program = Shell(session =>
            {
                told = session.TerminalType;
                return session.ExitAsync(0);
            }),
        };
        var terminal = new ScriptedTerminal { TerminalType = type };

        int code = await RunAsync(server, terminal, configuration);

        Assert.True(code == 0, terminal.Shown);
        Assert.Equal(expected, told);
    }

    // The server has refused the key and hangs up while the person types the password. The rest of it is hidden and answers nothing,
    // though the next question shows its answer.
    [Fact(Timeout = Limit)]
    public async Task A_question_waits_for_the_end_of_the_one_that_was_given_up()
    {
        await using var server = new SampleServer
        {
            User = PeerKeys.RsaUser,
            KeyFile = PeerKeys.RsaUserFile,
            LoginAlgorithms = ["ssh-rsa"],
            Methods = ["publickey", "password"],
        };
        var terminal = new ScriptedTerminal { Leaving = TimeSpan.FromMilliseconds(50) };
        terminal.When(PasswordCue, server.Cut).When("Press Enter", "hunter2\r").When(WeakCue, "no\r");

        int code = await RunAsync(server, terminal);

        Assert.Equal(255, code);
        Assert.Equal(3, terminal.Asked);
        Assert.DoesNotContain("hunter2", terminal.Shown);
        Assert.Contains("no\r\n", terminal.Shown);
        Assert.False(terminal.HasOverlapped);
    }

    // The way that is left is the password, and the key of the files is not tried in the place of the agent's.
    [Fact(Timeout = Limit)]
    public async Task Without_the_agent_that_was_named_the_login_goes_on()
    {
        await using var server = new SampleServer { Program = Shell(static session => session.ExitAsync(0)) };
        string[] line = ["connect", "web", "--agent", server.PathOf("no-agent")];
        SshAgentConnector? agent = ConnectArguments.Parse(line, out _)?.Agent;
        Assert.NotNull(agent);
        var terminal = new ScriptedTerminal().When("Password: ", "password\r");

        int code = await RunAsync(server, terminal, change: given => given with { Agent = agent });

        Assert.True(code == 0, terminal.Shown);
        Assert.Contains("login by  keyboard-interactive", terminal.Shown);
    }

    // An own file of the host, beside those lines that every test has.
    [Theory(Timeout = Limit)]
    [InlineData("ProxyCommand nc %h %p", false)]
    [InlineData("Port none", false)]
    [InlineData("GSSAPIAuthentication yes", true)]
    public async Task A_line_that_is_not_applied_is_named_with_its_place(string line, bool isHarmless)
    {
        await using var server = new SampleServer { Program = Shell(static session => session.ExitAsync(0)) };
        var terminal = new ScriptedTerminal();

        int code = await RunAsync(server, terminal, $"# the first line\n{line}\n");

        Assert.True(code == (isHarmless ? 0 : 255), terminal.Shown);
        Assert.Contains("config line 2: ", terminal.Shown);
        Assert.Equal(isHarmless ? 1 : 0, server.Servers);
    }

    [Fact(Timeout = Limit)]
    public async Task Keys_and_sizes_reach_the_shell()
    {
        TerminalSize? resized = null;
        string received = "";
        await using var server = new SampleServer
        {
            Program = Shell(async session =>
            {
                await session.Output.WriteAsync("ready"u8.ToArray(), Token);
                byte[] keys = new byte[5];
                await session.Input.ReadExactlyAsync(keys, Token);
                received = Encoding.UTF8.GetString(keys);
                await session.Output.WriteAsync("size"u8.ToArray(), Token);
                while (session.Size is not { Columns: 132, Rows: 50 })
                {
                    await Task.Delay(5, Token);
                }

                resized = session.Size;
                await session.ExitAsync(0);
            }),
        };
        var terminal = new ScriptedTerminal();
        terminal.When("ready", "a\u0003\u001B[A").When("size", () => terminal.Resize(new TerminalSize(132, 50)));

        int code = await RunAsync(server, terminal);

        Assert.True(code == 0, terminal.Shown);
        Assert.Equal("a\u0003\u001B[A", received);
        Assert.NotNull(resized);
    }

    [Theory(Timeout = Limit)]
    [InlineData("nothing listens", "Could not connect")]
    [InlineData("the login is refused", "publickey")]
    [InlineData("Ctrl+C at a question", "cancelled")]
    [InlineData("a cancel at a question", "cancelled")]
    [InlineData("the server hangs up at a question", "127.0.0.1")]
    [InlineData("Ctrl+C while it connects", "cancelled")]
    [InlineData("no such file", "ssh_config")]
    public async Task What_ends_before_the_shell_has_its_words_and_255(string end, string words)
    {
        // The port has nobody who listens, or somebody who says nothing.
        using var port = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        port.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        int number = ((IPEndPoint)port.LocalEndPoint!).Port;
        bool isAsked = end.EndsWith("at a question", StringComparison.Ordinal);
        bool isServed = isAsked || end == "the login is refused";
        await using var server = new SampleServer
        {
            KnowsUser = false,
            Methods = end == "the login is refused" ? ["publickey"] : ["password"],
        };
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        // The question ends on a flow of its own, and the program does not go on while the terminal is still in its mode.
        var terminal = new ScriptedTerminal { Leaving = TimeSpan.FromMilliseconds(50) };
        terminal.When(
            PasswordCue,
            end switch
            {
                "a cancel at a question" => cancel.Cancel,
                "the server hangs up at a question" => server.Cut,
                _ => () => terminal.Type("pass\u0003"),
            }
        );
        Task accepting = Task.CompletedTask;
        if (end == "Ctrl+C while it connects")
        {
            port.Listen();
            accepting = CancelOnceConnectedAsync();
        }

        int code = await RunAsync(
            server,
            terminal,
            change: given =>
                given with
                {
                    Host = isServed ? given.Host : given.Host with { Port = number },
                    Configuration = end == "no such file" ? server.PathOf("ssh_config") : given.Configuration,
                },
            cancel: cancel.Token
        );
        await accepting;

        Assert.Equal(255, code);
        Assert.Contains(words, terminal.Shown);
        Assert.DoesNotContain("   at ", terminal.Shown);
        Assert.False(terminal.IsRaw);

        async Task CancelOnceConnectedAsync()
        {
            using Socket socket = await port.AcceptAsync(Token);
            await cancel.CancelAsync();
        }
    }

    [Theory(Timeout = Limit)]
    [InlineData("a signal", "The shell was ended by the signal TERM.")]
    [InlineData("no status", "The shell has ended without a status.")]
    [InlineData("the connection is cut", "127.0.0.1")]
    [InlineData("the program is ended", "cancelled")]
    [InlineData("no shell", "shell")]
    public async Task What_ends_the_shell_has_its_words_and_255(string end, string words)
    {
        var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new SampleServer
        {
            Refuses = type => end == "no shell" && type == "shell",
            Program = Shell(async session =>
            {
                await session.Output.WriteAsync("ready"u8.ToArray(), Token);
                if (end == "a signal")
                {
                    await session.ExitBySignalAsync("TERM");
                }
                else if (end != "no status")
                {
                    await over.Task.WaitAsync(Token);
                }
            }),
        };
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var terminal = new ScriptedTerminal();
        bool wasRaw = false;
        terminal.When(
            "ready",
            () =>
            {
                wasRaw = terminal.IsRaw;
                if (end == "the connection is cut")
                {
                    server.Cut();
                }
                else if (end == "the program is ended")
                {
                    cancel.Cancel();
                }
            }
        );

        int code = await RunAsync(server, terminal, cancel: cancel.Token);
        over.SetResult();

        Assert.Equal(255, code);
        Assert.Contains(words, terminal.Shown);
        Assert.Equal(end != "no shell", wasRaw);
        Assert.False(terminal.IsRaw);
    }

    // The input is a script for the shell, and may hold a yes that nobody has said.
    [Theory(Timeout = Limit)]
    [InlineData("a new host", TrustCue)]
    [InlineData("a password", "Password")]
    [InlineData("a passphrase", "Passphrase of ")]
    [InlineData("an old server", WeakCue)]
    public async Task Redirected_input_answers_no_question(string question, string cue)
    {
        await using var server = new SampleServer
        {
            KnownHosts = question == "a new host" ? "" : null,
            KnowsUser = question != "a password",
            IsOld = question == "an old server",
            KeyFile = question == "a passphrase" ? MakeKeyWithPassphrase().File : null,
            Methods = question == "a passphrase" ? ["publickey"] : ["publickey", "password", "keyboard-interactive"],
            Program = Shell(static session => session.ExitAsync(0)),
        };
        var terminal = new ScriptedTerminal(isInteractive: false);
        terminal.Type(
            question is "a password" ? "password\n"
            : question is "a passphrase" ? $"{Passphrase}\n"
            : "yes\n"
        );
        terminal.End();

        Assert.Equal(255, await RunAsync(server, terminal));

        Assert.Equal(0, terminal.Reads);
        Assert.Contains(cue, terminal.Shown);
        Assert.Contains(Questions.Unasked, terminal.Shown);
    }

    // The end of the input is a Ctrl+D for the shell, at the start of a line.
    [Theory(Timeout = Limit)]
    [InlineData("yes\nexit 3\n", "yes\nexit 3\n\u0004")]
    [InlineData("exit 3", "exit 3\n\u0004")]
    [InlineData("", "\u0004")]
    public async Task Redirected_input_goes_to_the_shell(string input, string expected)
    {
        string received = "";
        await using var server = new SampleServer
        {
            Program = Shell(async session =>
            {
                byte[] all = new byte[expected.Length];
                await session.Input.ReadExactlyAsync(all, Token);
                received = Encoding.UTF8.GetString(all);
                await session.ExitAsync(3);
            }),
        };
        var terminal = new ScriptedTerminal(isInteractive: false);
        if (input.Length > 0)
        {
            terminal.Type(input);
        }

        terminal.End();

        int code = await RunAsync(server, terminal);

        Assert.True(code == 3, terminal.Shown);
        Assert.Equal(expected, received);
        Assert.DoesNotContain(Questions.Unasked, terminal.Shown);
    }

    // The place of the default paths throws all through these tests. Here a whole connect stores a key as well.
    [Fact(Timeout = Limit)]
    public async Task The_users_own_files_are_asked_for_in_one_place_and_are_left_alone()
    {
        await using var server = new SampleServer { KnownHosts = "", Program = Shell(static session => session.ExitAsync(0)) };
        string own = KnownHostsFile.DefaultPath;
        bool hadFolder = Directory.Exists(Path.GetDirectoryName(own));
        var terminal = new ScriptedTerminal().When(TrustCue, "yes\r");

        Assert.Equal(0, await RunAsync(server, terminal));

        Assert.Equal(hadFolder, Directory.Exists(Path.GetDirectoryName(own)));
        string known = File.Exists(own) ? await File.ReadAllTextAsync(own, Token) : "";
        Assert.DoesNotContain($"[127.0.0.1]:{server.Endpoint.Port} ", known);

        var without = new ScriptedTerminal();
        Assert.Equal(255, await RunAsync(server, without, change: static given => given with { Configuration = null }));
        Assert.Contains("InvalidOperationException: the ssh_config files of the user", without.Shown);
    }

    // Each could drive the terminal or put a line of its own on it: a banner, the server's question, a name in the
    // file, and why the server has hung up, which is in the exception.
    [Fact(Timeout = Limit)]
    public async Task What_a_server_or_a_file_has_written_is_shown_escaped()
    {
        bool hasAsked = false;
        await using var server = new SampleServer
        {
            KnownHosts = "",
            Methods = ["keyboard-interactive"],
            Banner = "Wel\u001B[2Jcome\nall",
            Outgoing = payload =>
            {
                switch (payload.Span[0])
                {
                    case SshMessage.UserAuthReply60:
                        hasAsked = true;
                        return [Prompt("Pass\u001B[8mword\r: ")];
                    case SshMessage.UserAuthFailure when hasAsked:
                        return [HangUp("go\u001B[31maway")];
                    default:
                        return [payload];
                }
            },
        };
        var terminal = new ScriptedTerminal().When(TrustCue, "yes\r").When("word", "wrong\r");

        int code = await RunAsync(server, terminal, "User we\u202Eb\n", change: static given => given with { KnownHosts = null });

        Assert.Equal(255, code);
        Assert.DoesNotContain("\u001B", terminal.Shown, StringComparison.Ordinal);
        Assert.DoesNotContain("\u202E", terminal.Shown, StringComparison.Ordinal);
        Assert.Contains(@"Wel\u001B[2Jcome", terminal.Shown);
        Assert.Contains(@"Pass\u001B[8mword\r: ", terminal.Shown);
        Assert.Contains(@"we\u202Eb", terminal.Shown);
        Assert.Contains(@"go\u001B[31maway", terminal.Shown);

        // The name of a host that holds such a character is refused before it is shown to anybody.
        var other = new ScriptedTerminal();
        Assert.Equal(255, await RunAsync(server, other, "HostName we\u202Eb\n"));
        Assert.Contains("config line 1: ", other.Shown);
        Assert.DoesNotContain("\u202E", other.Shown, StringComparison.Ordinal);
    }

    private static async Task<int> RunAsync(
        SampleServer server,
        ScriptedTerminal terminal,
        string configuration = "",
        string host = "web",
        Func<ConnectArguments, ConnectArguments>? change = null,
        CancellationToken? cancel = null
    )
    {
        ConnectArguments? arguments = ConnectArguments.Parse(await server.CommandLineAsync(configuration, host), out _);
        Assert.NotNull(arguments);
        return await new Connect(change?.Invoke(arguments) ?? arguments, terminal, NoFiles).RunAsync(cancel ?? Token);
    }

    // Runs in the place of the server's shell alone, so that the tunnel of a jump host stays.
    private static Func<PeerSession, Task<bool>> Shell(Func<PeerSession, Task> run) =>
        async session =>
        {
            if (session.Start != "shell")
            {
                return false;
            }

            await run(session);
            return true;
        };

    private static async Task SayAsync(PeerSession session, string text, uint status)
    {
        TerminalSize size = Assert.NotNull(session.Size);
        await session.Output.WriteAsync(Encoding.UTF8.GetBytes($"{text} {size.Columns}x{size.Rows}"), Token);
        await session.ExitAsync(status);
    }

    private static (SshPrivateKey Key, string File) MakeKeyWithPassphrase()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var encryption = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, iterationCount: 1_000);
        string file = key.ExportEncryptedPkcs8PrivateKeyPem(Passphrase, encryption);
        using RemoteSecret passphrase = RemoteSecret.FromText(Passphrase);
        return (SshPrivateKey.Parse(Encoding.ASCII.GetBytes(file), passphrase), file);
    }

    // USERAUTH_INFO_REQUEST (RFC 4256 section 3.2) with one hidden prompt.
    private static byte[] Prompt(string text)
    {
        using var request = new WireBuffer();
        request.WriteByte(SshMessage.UserAuthReply60);
        request.WriteText("");
        request.WriteText("");
        request.WriteText("");
        request.WriteUInt32(1);
        request.WriteText(text);
        request.WriteBoolean(false);
        return request.Span.ToArray();
    }

    internal static byte[] HangUp(string why)
    {
        using var message = new WireBuffer();
        message.WriteByte(SshMessage.Disconnect);
        message.WriteUInt32(11);
        message.WriteText(why);
        message.WriteText("");
        return message.Span.ToArray();
    }
}
