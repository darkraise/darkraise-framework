using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Sample;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sample;

// The scenarios of darkraise-remote-sample against the scripted server on a loopback port. No two of these tests run at once: some
// look at the temporary folders that others make.
public sealed class ScenariosTests
{
    private const int Limit = 30_000;

    private const string ServerDirectory = "/tmp/darkraise-remote-sample-";

    private static readonly string[] Names =
    [
        "known-host",
        "new-host",
        "refused-host-key",
        "password",
        "keyboard-interactive",
        "agent",
        "command",
        "shell",
        "sftp",
        "forward",
        "jump",
        "ssh-config",
        "reconnect",
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string[] Folders => Directory.GetDirectories(Path.GetTempPath(), "darkraise-remote-sample-*");

    // A server that wrote the text could otherwise add a line to the report or drive the terminal.
    [Fact]
    public void ScenarioFailure_ShowsOneLineOfWhatWasRead()
    {
        var forged = new ScenarioFailure("output", "out\n", "\u001B[2Jok known-host\r\nok new-host\u2028\u0085");
        var longer = new ScenarioFailure("output", "", new string('x', 201));

        Assert.Equal(@"output: expected ""out\n"", read ""\u001B[2Jok known-host\r\nok new-host\u2028\u0085""", forged.Message);
        Assert.Equal($"output: expected \"\", read \"{new string('x', 200)}\u2026(+1 chars)\"", longer.Message);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("keyboard-interactive")]
    public async Task Scenario_WithoutAPassword_IsSkippedBeforeItConnects(string name)
    {
        // Nothing listens on port 1, and there is no such file.
        var server = new RemoteEndpoint("127.0.0.1", 1);
        var scenarios = new Scenarios(
            new SampleArguments(server, "u", "no-key", "no-hosts", server, IsLegacy: false),
            password: null
        );
        (_, Func<CancellationToken, Task> runAsync) = Assert.Single(scenarios.All, scenario => scenario.Name == name);

        ScenarioSkipped skipped = await Assert.ThrowsAsync<ScenarioSkipped>(() =>
            runAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal("no password in DARKRAISE_REMOTE_SAMPLE_PASSWORD", skipped.Message);
    }

    [Fact(Timeout = Limit)]
    public async Task Every_scenario_goes_through()
    {
        string[] before = Folders;
        await using var server = new SampleServer();

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync());

        Assert.Equal([.. Names.Select(static name => $"ok {name}"), "13 scenarios passed"], lines);
        Assert.True(code == 0, string.Join("\n", lines));
        Assert.DoesNotContain(server.Files.Paths, IsOfSample);
        Assert.Equal(before, Folders);
    }

    // A changed key is what an attack looks like, and a host with a problem should have shown a certificate.
    [Fact]
    public async Task The_question_about_a_host_is_answered_for_a_new_one_alone()
    {
        var context = new HostKeyContext(new RemoteEndpoint("peer.test", 22), PeerKeys.Ed25519Host.PublicKey);
        var unknown = new HostKeyPrompt(context, HostKeyStatus.Unknown, []);
        var question = new UnknownHostPrompt(HostKeyAnswer.AcceptAndRemember);

        Assert.Equal(HostKeyAnswer.AcceptAndRemember, await question.AskAsync(unknown, Token));
        Assert.Equal(
            HostKeyAnswer.Reject,
            await question.AskAsync(new HostKeyPrompt(context, HostKeyStatus.Changed, [PeerKeys.RsaHost.PublicKey]), Token)
        );
        foreach (HostCertificateProblem problem in Enum.GetValues<HostCertificateProblem>())
        {
            if (problem != HostCertificateProblem.None)
            {
                HostKeyAnswer answer = await question.AskAsync(unknown with { CertificateProblem = problem }, Token);
                Assert.Equal(HostKeyAnswer.Reject, answer);
            }
        }
    }

    // The server writes the prompts, so it could have the password shown, or in place of anything else.
    [Theory(Timeout = Limit)]
    [InlineData("one with an echo", 0)]
    [InlineData("two at once", 0)]
    [InlineData("a code behind the password", 1)]
    public async Task The_password_answers_one_hidden_prompt_and_no_other(string asked, int answers)
    {
        await using var server = new SampleServer
        {
            Methods = ["keyboard-interactive"],
            Code = asked == "a code behind the password" ? "731" : null,
            Outgoing = payload =>
                payload.Span[0] != SshMessage.UserAuthReply60 ? [payload]
                : asked == "one with an echo" ? [Request(("Password: ", true))]
                : asked == "two at once" ? [Request(("Password: ", false), ("Password again: ", false))]
                : [payload],
        };

        ScenarioSkipped skipped = await Assert.ThrowsAsync<ScenarioSkipped>(async () =>
            await RunAsync(await server.ScenariosAsync(), "keyboard-interactive")
        );

        Assert.Equal("the server asks for something else than one hidden answer", skipped.Message);
        Assert.Equal(Enumerable.Repeat("password", answers), await server.AnswersAsync());
    }

    [Theory(Timeout = Limit)]
    [InlineData("keyboard-interactive", "the server asks no question")]
    [InlineData("publickey", "the server has no login by keyboard-interactive")]
    public async Task A_server_that_asks_nothing_gets_no_password(string method, string reason)
    {
        // The first server refuses the user before it asks anything.
        await using var server = new SampleServer
        {
            Methods = [method],
            Outgoing = payload => payload.Span[0] == SshMessage.UserAuthReply60 ? [Refusal(method)] : [payload],
        };

        ScenarioSkipped skipped = await Assert.ThrowsAsync<ScenarioSkipped>(async () =>
            await RunAsync(await server.ScenariosAsync(), "keyboard-interactive")
        );

        Assert.Equal(reason, skipped.Message);
        Assert.Empty(await server.AnswersAsync());
    }

    [Fact(Timeout = Limit)]
    public async Task A_refused_password_is_sent_by_no_other_method()
    {
        await using var server = new SampleServer();

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync(password: "wrong"));

        Assert.Equal(1, code);
        Assert.StartsWith("FAIL password: SshAuthenticationException: ", lines[3]);
        Assert.Equal("skip keyboard-interactive: the server has refused the password", lines[4]);
        Assert.Equal("1 scenarios failed", lines[^1]);
        Assert.Empty(await server.AnswersAsync());
    }

    // A server counts each one, and locks the account. It would take more: neither method is ever closed here.
    [Theory(Timeout = Limit)]
    [InlineData("password")]
    [InlineData("keyboard-interactive")]
    public async Task A_refused_password_goes_out_once(string method)
    {
        await using var server = new SampleServer { Methods = [method] };
        Scenarios scenarios = await server.ScenariosAsync(password: "wrong");

        await Assert.ThrowsAsync<SshAuthenticationException>(() => RunAsync(scenarios, method));

        // The first request only asks for the methods.
        Assert.Equal(2, await server.LoginsAsync());
        Assert.Equal(method == "password" ? [] : ["wrong"], await server.AnswersAsync());
    }

    // Some servers hang up on a wrong password without a word.
    [Fact(Timeout = Limit)]
    public async Task A_password_that_a_server_hangs_up_on_is_sent_by_no_other_method()
    {
        int refusals = 0;
        await using var server = new SampleServer
        {
            Methods = ["password", "keyboard-interactive"],
            Outgoing = payload =>
                payload.Span[0] == SshMessage.UserAuthFailure && Interlocked.Increment(ref refusals) == 2
                    ? [ConnectTests.HangUp("")]
                    : [payload],
        };
        Scenarios scenarios = await server.ScenariosAsync(password: "wrong");
        await Assert.ThrowsAsync<SshAuthenticationException>(() => RunAsync(scenarios, "password"));

        ScenarioSkipped skipped = await Assert.ThrowsAsync<ScenarioSkipped>(() => RunAsync(scenarios, "keyboard-interactive"));

        Assert.Equal("the server has refused the password", skipped.Message);
        Assert.Empty(await server.AnswersAsync());
    }

    [Fact(Timeout = Limit)]
    public async Task A_cancel_within_sftp_leaves_nothing_on_the_server()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using var server = new SampleServer { Script = request => CancelAtWrite(request, cancel) };

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync(), cancel.Token);

        Assert.Equal(1, code);
        Assert.Equal(["ok shell", "FAIL sftp: it was cancelled", "cancelled"], lines[^3..]);
        Assert.Contains(server.Seen, static path => IsOfSample(path));
        Assert.DoesNotContain(server.Files.Paths, IsOfSample);
    }

    [Fact(Timeout = Limit)]
    public async Task What_the_server_does_not_remove_after_a_cancel_is_named()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using var server = new SampleServer
        {
            Script = request =>
                request.Type == SftpMessageType.RmDir
                    ? new SftpPeerAnswer(SftpPeerMessages.Status(request.Id, SftpError.PermissionDenied))
                    : CancelAtWrite(request, cancel),
        };

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync(), cancel.Token);

        Assert.Equal(1, code);
        string left = Assert.Single(server.Files.Paths, IsOfSample);
        Assert.Equal(["FAIL sftp: it was cancelled", $"left behind: {left} on the server", "cancelled"], lines[^3..]);
    }

    [Fact(Timeout = Limit)]
    public async Task A_cancel_within_a_scenario_with_a_folder_leaves_none_here()
    {
        string[] before = Folders;
        string[] during = [];
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using var server = new SampleServer
        {
            // The second connection is the first one of new-host, which has made its folder by then.
            Accepted = count =>
            {
                if (count == 2)
                {
                    during = Folders;
                    cancel.Cancel();
                }
            },
        };

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync(), cancel.Token);

        Assert.Equal(1, code);
        Assert.Equal(["ok known-host", "FAIL new-host: it was cancelled", "cancelled"], lines);
        Assert.Single(during.Except(before));
        Assert.Equal(before, Folders);
    }

    [Fact(Timeout = Limit)]
    public async Task A_folder_that_cannot_be_removed_is_named()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a file that is open.");
        string[] before = Folders;
        FileStream? open = null;
        await using var server = new SampleServer
        {
            Accepted = count =>
            {
                if (count == 2)
                {
                    open = File.Create(Path.Combine(Assert.Single(Folders.Except(before)), "open"));
                }
            },
        };
        try
        {
            (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync());

            Assert.True(code == 0, string.Join("\n", lines));
            string folder = Assert.Single(Folders.Except(before));
            Assert.Equal(["ok new-host", $"left behind: {folder} on this machine", "ok refused-host-key"], lines[1..4]);
        }
        finally
        {
            open?.Dispose();
            foreach (string folder in Folders.Except(before))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact(Timeout = Limit)]
    public async Task An_upload_that_fails_half_way_leaves_nothing_on_the_server()
    {
        await using var server = new SampleServer
        {
            Script = request =>
                request is { Type: SftpMessageType.Write, Offset: > 0 }
                    ? new SftpPeerAnswer(SftpPeerMessages.Status(request.Id, SftpError.Failure, "disk full"))
                    : null,
        };

        SftpException failure = await Assert.ThrowsAsync<SftpException>(async () =>
            await RunAsync(await server.ScenariosAsync(), "sftp")
        );

        Assert.Equal(SftpError.Failure, failure.Reason);
        Assert.Contains(server.Seen, static path => IsOfSample(path));
        Assert.DoesNotContain(server.Files.Paths, IsOfSample);
    }

    // Servers count each refusal against the address.
    [Fact(Timeout = Limit)]
    public async Task A_refused_key_is_sent_once_and_skips_all_others()
    {
        await using var server = new SampleServer { KnowsUser = false };

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync());

        AssertOnlyKnownHostFailed(code, lines, "SshAuthenticationException: ");
        Assert.Equal(1, server.RefusedKeys);
        Assert.Equal(1, server.Servers);
    }

    [Theory(Timeout = Limit)]
    [InlineData("missing", "SshAuthenticationException: ")]
    [InlineData("damaged", "SshAuthenticationException: ")]
    [InlineData("with a passphrase", "SshAuthenticationException: ")]
    public async Task A_key_file_that_cannot_be_used_skips_all_others(string file, string reason)
    {
        await using var server = new SampleServer
        {
            KeyFile =
                file == "missing" ? ""
                : file == "damaged" ? PeerKeys.Ed25519UserFile.Replace("b3Bl", "AAAA")
                : FileWithPassphrase(),
        };

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync());

        AssertOnlyKnownHostFailed(code, lines, reason);
        Assert.Contains("key", lines[0]);
        Assert.Equal(0, server.RefusedKeys);
    }

    [Theory(Timeout = Limit)]
    [InlineData("lacks the host", "Unknown")]
    [InlineData("has another key", "Changed")]
    public async Task A_host_that_the_file_does_not_have_gets_no_login(string file, string status)
    {
        await using var server = new SampleServer
        {
            KnownHosts = file == "lacks the host" ? "" : $"HOST {PeerKeys.OtherEd25519Host.PublicKey}\n",
        };
        Scenarios scenarios = await server.ScenariosAsync();

        SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() => RunAsync(scenarios, "known-host"));
        (int code, string[] lines) = await CheckAsync(scenarios);

        Assert.Equal(status, refused.Status.ToString());
        AssertOnlyKnownHostFailed(code, lines, "SshHostKeyException: ");
        Assert.Equal(0, await server.LoginsAsync());
    }

    [Fact(Timeout = Limit)]
    public async Task Without_a_password_two_scenarios_are_skipped_and_the_rest_runs()
    {
        await using var server = new SampleServer();

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync(password: null));

        Assert.True(code == 0, string.Join("\n", lines));
        Assert.Equal(
            [
                "skip password: no password in DARKRAISE_REMOTE_SAMPLE_PASSWORD",
                "skip keyboard-interactive: no password in DARKRAISE_REMOTE_SAMPLE_PASSWORD",
            ],
            lines[3..5]
        );
        Assert.Equal("11 scenarios passed, 2 skipped", lines[^1]);
    }

    [Fact(Timeout = Limit)]
    public async Task A_method_that_the_server_lacks_is_a_skip()
    {
        await using var server = new SampleServer { Methods = ["publickey"] };

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync());

        Assert.True(code == 0, string.Join("\n", lines));
        Assert.Equal(
            [
                "skip password: the server has no login by password",
                "skip keyboard-interactive: the server has no login by keyboard-interactive",
            ],
            lines[3..5]
        );
        Assert.Equal("11 scenarios passed, 2 skipped", lines[^1]);
    }

    [Theory(Timeout = Limit)]
    [InlineData("is not there", "no agent answers")]
    [InlineData("has another key", "the agent does not have the key")]
    [InlineData("has no key", "the agent does not have the key")]
    public async Task An_agent_that_cannot_help_is_a_skip(string agent, string reason)
    {
        await using var server = new SampleServer();
        SshAgentConnector connector =
            agent == "is not there" ? SshAgentConnector.UnixSocket(Path.Combine(Path.GetTempPath(), "no-such-agent.sock"))
            : agent == "has another key" ? new ScriptedAgent(PeerKeys.RsaUser)
            : new ScriptedAgent(PeerKeys.Ed25519User) { Answers = static _ => [12, 0, 0, 0, 0] };

        Scenarios scenarios = await server.ScenariosAsync(agent: connector);
        ScenarioSkipped skipped = await Assert.ThrowsAsync<ScenarioSkipped>(() => RunAsync(scenarios, "agent"));

        Assert.Equal(reason, skipped.Message);
        Assert.Equal(0, server.Servers);
    }

    [Theory(Timeout = Limit)]
    [InlineData("refuses", SshAgentError.Refused)]
    [InlineData("answers nonsense", SshAgentError.Malformed)]
    [InlineData("does not sign", null)]
    public async Task An_agent_that_refuses_or_answers_nonsense_is_a_failure(string agent, SshAgentError? reason)
    {
        await using var server = new SampleServer();
        var connector = new ScriptedAgent(PeerKeys.Ed25519User)
        {
            Answers = request =>
                agent == "refuses" ? [5]
                : agent == "answers nonsense" ? [12, 0xFF, 0xFF, 0xFF, 0xFF]
                : request.Span[0] == 13 ? [5]
                : null,
        };

        Scenarios scenarios = await server.ScenariosAsync(agent: connector);
        RemoteException failure = await Assert.ThrowsAnyAsync<RemoteException>(() => RunAsync(scenarios, "agent"));

        Assert.Equal(reason, (failure as SshAgentException)?.Reason);
        Assert.Equal(reason is null, failure is SshAuthenticationException);
    }

    [Fact(Timeout = Limit)]
    public async Task A_scenario_that_takes_too_long_is_said_and_the_next_one_runs()
    {
        var clock = new ManualClock();
        var over = new TaskCompletionSource();
        await using var server = new SampleServer
        {
            Program = async session =>
            {
                if (session.Argument != "cat")
                {
                    return false;
                }

                // The client sends its bytes and waits for an echo that does not come.
                clock.Advance(TimeSpan.FromSeconds(10));
                await over.Task;
                return true;
            },
        };

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync(), time: clock);
        over.SetResult();

        Assert.Equal(1, code);
        Assert.Equal(["FAIL command: it took longer than 10 s", "ok shell"], lines[6..8]);
        Assert.Equal("1 scenarios failed", lines[^1]);
    }

    [Fact(Timeout = Limit)]
    public async Task A_directory_of_somebody_else_is_left_alone()
    {
        SampleServer? made = null;
        await using var server = new SampleServer
        {
            // Somebody was faster: it is there when the request comes.
            Script = request =>
            {
                if (request is { Type: SftpMessageType.MkDir, Path: { } path })
                {
                    made!.Files.AddDirectory(path, (UnixFileMode)0x1FF);
                    made.Files.AddFile($"{path}/theirs", "theirs"u8.ToArray());
                }

                return null;
            },
        };
        made = server;
        Scenarios scenarios = await server.ScenariosAsync();

        ScenarioFailure failure = await Assert.ThrowsAsync<ScenarioFailure>(() => RunAsync(scenarios, "sftp"));

        Assert.Equal("directory created: expected \"True\", read \"False\"", failure.Message);
        Assert.Contains(
            server.Files.Paths,
            static path => IsOfSample(path) && path.EndsWith("/theirs", StringComparison.Ordinal)
        );
        Assert.Empty(scenarios.LeftBehind);
    }

    [Theory(Timeout = Limit)]
    [InlineData("a wrong status", "end of the command: ")]
    [InlineData("a wrong byte", "echo of cat: ")]
    [InlineData("a cat that ends early", "end of cat: ")]
    [InlineData("more than a mebibyte", "output: expected \"at most 1048576 bytes\", read \"more\"")]
    public async Task A_command_that_goes_wrong_is_a_failure(string answer, string reason)
    {
        await using var server = new SampleServer
        {
            Program = async session =>
            {
                switch (answer, session.Argument)
                {
                    case ("a wrong status", not "cat"):
                        await session.Output.WriteAsync("out\n"u8.ToArray());
                        await session.Error.WriteAsync("err\n"u8.ToArray());
                        await session.ExitAsync(1);
                        return true;
                    case ("a wrong byte", "cat"):
                        using (var input = new MemoryStream())
                        {
                            await session.Input.CopyToAsync(input);
                            byte[] bytes = input.ToArray();
                            bytes[^1] ^= 1;
                            await session.Output.WriteAsync(bytes);
                        }

                        await session.ExitAsync(0);
                        return true;
                    case ("a cat that ends early", "cat"):
                        await session.Input.ReadExactlyAsync(new byte[10]);
                        await session.ExitAsync(1);
                        return true;
                    case ("more than a mebibyte", "cat"):
                        try
                        {
                            await session.Output.WriteAsync(new byte[2 * 1024 * 1024]);
                        }
                        catch (IOException)
                        {
                            // The client has heard enough.
                        }

                        return true;
                    default:
                        return false;
                }
            },
        };
        Scenarios scenarios = await server.ScenariosAsync();

        ScenarioFailure failure = await Assert.ThrowsAsync<ScenarioFailure>(() => RunAsync(scenarios, "command"));

        Assert.StartsWith(reason, failure.Message);
    }

    [Fact(Timeout = Limit)]
    public async Task A_server_that_refuses_a_tunnel_is_named_by_forward_and_jump()
    {
        await using var server = new SampleServer { Refuses = static type => type == "direct-tcpip" };
        Scenarios scenarios = await server.ScenariosAsync();

        ScenarioFailure forward = await Assert.ThrowsAsync<ScenarioFailure>(() => RunAsync(scenarios, "forward"));
        RemoteException jump = await Assert.ThrowsAnyAsync<RemoteException>(() => RunAsync(scenarios, "jump"));

        Assert.StartsWith("connection through the port: expected \"an SSH server\", read \"", forward.Message);
        Assert.Contains("127.0.0.1", forward.Message);
        Assert.Contains("127.0.0.1", jump.Message);
    }

    [Fact(Timeout = Limit)]
    public async Task Something_else_than_an_SSH_server_behind_inner_is_a_failure()
    {
        await using var server = new SampleServer
        {
            Program = static async session =>
            {
                if (session.Target is null)
                {
                    return false;
                }

                await session.Output.WriteAsync("HTTP/1.1 400 Bad Request\r\n\r\n"u8.ToArray());
                return true;
            },
        };
        Scenarios scenarios = await server.ScenariosAsync();

        ScenarioFailure forward = await Assert.ThrowsAsync<ScenarioFailure>(() => RunAsync(scenarios, "forward"));
        await Assert.ThrowsAnyAsync<RemoteException>(() => RunAsync(scenarios, "jump"));

        Assert.Equal("first bytes through the port: expected \"SSH-2.0-\", read \"HTTP/1.1\"", forward.Message);
    }

    // The scenario stores the user's own key as the host's, so a host that shows this one is let in.
    [Fact(Timeout = Limit)]
    public async Task A_connection_where_the_host_key_has_to_be_refused_is_a_failure()
    {
        await using var server = new SampleServer { HostKey = PeerKeys.Ed25519User };
        Scenarios scenarios = await server.ScenariosAsync();

        ScenarioFailure failure = await Assert.ThrowsAsync<ScenarioFailure>(() => RunAsync(scenarios, "refused-host-key"));

        Assert.Equal("connect: expected \"a refusal\", read \"a connection\"", failure.Message);
    }

    // The module does none of this, which is what the scenario is there to notice.
    [Theory]
    [InlineData("as it should be", null)]
    [InlineData("a question", "questions about the host")]
    [InlineData("another status", "what was known of the key")]
    [InlineData("no known key", "the key that was known")]
    [InlineData("no look at the key", "host key looked at")]
    [InlineData("a login", "login begun")]
    public void A_refusal_that_is_not_the_expected_one_is_a_failure(string what, string? named)
    {
        var context = new HostKeyContext(new RemoteEndpoint("peer.test", 22), PeerKeys.Ed25519Host.PublicKey);
        SshPublicKey stored = PeerKeys.Ed25519User.PublicKey;
        HostKeyStatus status = what == "another status" ? HostKeyStatus.Revoked : HostKeyStatus.Changed;
        var refused = new SshHostKeyException("refused", context, status) { KnownKeys = what == "no known key" ? [] : [stored] };
        List<RemotePhase> phases = [RemotePhase.Connecting];
        if (what != "no look at the key")
        {
            phases.Add(RemotePhase.HostKeyVerification);
        }

        if (what == "a login")
        {
            phases.Add(RemotePhase.Authentication);
        }

        ScenarioFailure? failure = null;
        try
        {
            Scenarios.ExpectRefusal(refused, stored, what == "a question" ? "Changed" : "", phases);
        }
        catch (ScenarioFailure e)
        {
            failure = e;
        }

        Assert.Equal(named, failure?.Message.Split(": ")[0]);
    }

    [Fact(Timeout = Limit)]
    public async Task The_host_of_an_ssh_config_is_reached_and_its_known_hosts_file_counts()
    {
        await using var server = new SampleServer();
        await RunAsync(await server.ScenariosAsync(), "ssh-config");
        Assert.Equal(1, server.Servers);

        await using var changed = new SampleServer { KnownHosts = $"HOST {PeerKeys.OtherEd25519Host.PublicKey}\n" };
        Scenarios scenarios = await changed.ScenariosAsync();
        await Assert.ThrowsAsync<SshHostKeyException>(() => RunAsync(scenarios, "ssh-config"));
    }

    [Theory]
    [InlineData("plain", "\"plain\"")]
    [InlineData(@"C:\Users\a b\100%.key", @"""C:\\Users\\a b\\100%%.key""")]
    [InlineData("a\"b", "\"a\\\"b\"")]
    public void A_value_of_the_ssh_config_is_quoted(string value, string expected) =>
        Assert.Equal(expected, Scenarios.Quoted(value));

    [Fact(Timeout = Limit)]
    public async Task A_connection_that_was_cut_comes_back()
    {
        await using var server = new SampleServer();

        await RunAsync(await server.ScenariosAsync(), "reconnect");

        Assert.Equal(2, server.Servers);
    }

    [Fact(Timeout = Limit)]
    public async Task A_connection_that_does_not_come_back_is_a_failure()
    {
        int connects = 0;
        await using var server = new SampleServer { Accepted = count => connects = count, Serves = static count => count == 1 };
        Scenarios scenarios = await server.ScenariosAsync();

        await Assert.ThrowsAsync<RemoteConnectionException>(() => RunAsync(scenarios, "reconnect"));

        Assert.Equal(1 + 3, connects);
    }

    [Fact(Timeout = Limit)]
    public async Task An_old_server_goes_through_with_legacy()
    {
        await using var server = new SampleServer { IsOld = true };
        var agent = new ScriptedAgent(PeerKeys.RsaUser) { Answers = SignWithSha1 };

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync(agent: agent, isLegacy: true));

        Assert.Equal([.. Names.Select(static name => $"ok {name}"), "13 scenarios passed"], lines);
        Assert.True(code == 0, string.Join("\n", lines));
    }

    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_old_server_without_legacy_is_one_failure_that_names_the_option(bool isKeyExchange)
    {
        // The second one is up to date but for the login, where the key is refused.
        await using var server = isKeyExchange
            ? new SampleServer { IsOld = true }
            : new SampleServer { KeyFile = PeerKeys.RsaUserFile, KnowsUser = false };

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync());

        AssertOnlyKnownHostFailed(code, lines, isKeyExchange ? "SshAlgorithmException: " : "SshAuthenticationException: ");
        Assert.EndsWith(isKeyExchange ? " (--legacy would allow it)" : " (--legacy might help)", lines[0]);
    }

    // Whoever gives the option for nothing would go on with weaker algorithms than need be.
    [Fact(Timeout = Limit)]
    public async Task Legacy_at_a_server_that_does_not_need_it_is_a_failure()
    {
        await using var server = new SampleServer();
        Scenarios scenarios = await server.ScenariosAsync(isLegacy: true);

        ScenarioFailure failure = await Assert.ThrowsAsync<ScenarioFailure>(() => RunAsync(scenarios, "known-host"));

        Assert.Equal("something legacy in use: expected \"True\", read \"False\"", failure.Message);
        Assert.True(scenarios.HasLoggedIn);
    }

    private static void AssertOnlyKnownHostFailed(int code, string[] lines, string reason)
    {
        Assert.Equal(1, code);
        Assert.StartsWith($"FAIL known-host: {reason}", lines[0]);
        Assert.Equal([.. Names[1..].Select(static name => $"skip {name}: known-host failed"), "1 scenarios failed"], lines[1..]);
    }

    private static string FileWithPassphrase()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var encryption = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, iterationCount: 1_000);
        return key.ExportEncryptedPkcs8PrivateKeyPem("a passphrase", encryption);
    }

    // What an agent makes of a request to sign with an RSA key that has no flag. The scripted one does not.
    private static byte[]? SignWithSha1(ReadOnlyMemory<byte> request)
    {
        var reader = new WireReader(request.Span, "the request");
        if (reader.ReadByte() != 13)
        {
            return null;
        }

        _ = reader.ReadString();
        ReadOnlySpan<byte> data = reader.ReadString();
        if (reader.ReadUInt32() != 0)
        {
            return null;
        }

        using var answer = new WireBuffer();
        answer.WriteByte(14);
        answer.WriteString(PeerKeys.RsaUser.Sign(SshSignatureAlgorithm.RsaSha1, data));
        return answer.Span.ToArray();
    }

    private static bool IsOfSample(string path) => path.StartsWith(ServerDirectory, StringComparison.Ordinal);

    private static SftpPeerAnswer? CancelAtWrite(SftpPeerRequest request, CancellationTokenSource cancel)
    {
        if (request.Type == SftpMessageType.Write)
        {
            cancel.Cancel();
        }

        return null;
    }

    private static Task RunAsync(Scenarios scenarios, string name) =>
        Assert.Single(scenarios.All, scenario => scenario.Name == name).RunAsync(Token);

    // The ten seconds of a scenario pass where a test says so alone. By the system's clock a machine that stalls would turn a
    // scenario into a failure, and each test has a limit of its own.
    private static async Task<(int Code, string[] Lines)> CheckAsync(
        Scenarios scenarios,
        CancellationToken? cancel = null,
        TimeProvider? time = null
    )
    {
        using var output = new StringWriter { NewLine = "\n" };
        int code = await Check.RunAsync(scenarios, output, time ?? new ManualClock(), cancel ?? Token);
        return (code, output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    // USERAUTH_INFO_REQUEST (RFC 4256 section 3.2).
    private static byte[] Request(params (string Text, bool Echo)[] prompts)
    {
        using var request = new WireBuffer();
        request.WriteByte(SshMessage.UserAuthReply60);
        request.WriteText("");
        request.WriteText("");
        request.WriteText("");
        request.WriteUInt32((uint)prompts.Length);
        foreach ((string text, bool echo) in prompts)
        {
            request.WriteText(text);
            request.WriteBoolean(echo);
        }

        return request.Span.ToArray();
    }

    private static byte[] Refusal(string method)
    {
        using var refusal = new WireBuffer();
        refusal.WriteByte(SshMessage.UserAuthFailure);
        refusal.WriteText(method);
        refusal.WriteBoolean(false);
        return refusal.Span.ToArray();
    }
}
