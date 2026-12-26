using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Tests.Remote.Connections;
using Darkraise.Tests.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The walk of a login through its methods: what is tried, in which order, and what the failure says of it.
public sealed class SshAuthenticatorTests
{
    private const int Limit = 60_000;

    [Fact(Timeout = Limit)]
    public async Task A_login_asks_for_the_service_and_then_for_nothing()
    {
        await using var login = new ScriptedLogin();

        Assert.Equal("none", await login.RunAsync([new LoginApplication().Password("p")], _ => [Success]));

        byte[] service = [5, .. Field("ssh-userauth")];
        byte[] none = [50, .. Field("user"), .. Field("ssh-connection"), .. Field("none")];
        Assert.Equal(2, login.Messages.Count);
        Assert.Equal(service, login.Messages[0].Payload);
        Assert.Equal(none, login.Messages[1].Payload);
        Assert.True(login.Next.WasAttached);
    }

    // A packet right behind the success is the next layer's already.
    [Fact(Timeout = Limit)]
    public async Task No_packet_falls_between_the_login_and_the_layer_behind_it()
    {
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([]);
        await login.ReceiveAsync();
        login.Send(ServiceAccept);
        await login.ReceiveAsync();

        login.Send(Success, [80, .. Field("hostkeys-00@openssh.com"), 0], [53, .. Field("late"), .. Field("")]);

        // The link has closed when all that came before its end was handed over.
        login.Link.End(null);
        await login.Link.Closed.WaitAsync(login.Token);
        Assert.Equal("none", await login.EndAsync(running));
        Assert.Equal((byte[])[80, 53], login.Next.Numbers);
    }

    [Fact(Timeout = Limit)]
    public async Task Methods_are_tried_in_their_order_as_far_as_the_server_names_them()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        string method = await login.RunAsync(
            [
                application.Interactive(["never"]),
                application.Password("wrong", null),
                new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.P256),
            ],
            message =>
                message.ToString() switch
                {
                    "query p256 ecdsa-sha2-nistp256" => [PublicKeyOk(message)],
                    "sign p256 ecdsa-sha2-nistp256" => [Success],
                    _ => [Failure("publickey", "password", "hostbased")],
                }
        );

        Assert.Equal("publickey", method);
        Assert.Equal(["password 1", "password 2"], application.Asked);
        Assert.Equal(
            [
                "none",
                "password wrong",
                "query ed25519 ssh-ed25519",
                "query p256 ecdsa-sha2-nistp256",
                "sign p256 ecdsa-sha2-nistp256",
            ],
            login.Heard
        );
    }

    [Fact(Timeout = Limit)]
    public async Task An_empty_list_means_any_method()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        string method = await login.RunAsync(
            [application.Password("p"), application.Interactive(["a"])],
            message => message.Method == "keyboard-interactive" ? [Success] : [Failure()]
        );

        Assert.Equal("keyboard-interactive", method);
        Assert.Equal(["none", "password p", "password p", "password p", "interactive"], login.Heard);
    }

    // A user who logs in with the third key wants to know why the first two were not good enough, so a success tells its
    // attempts as a failure does.
    [Fact(Timeout = Limit)]
    public async Task A_login_that_succeeds_says_what_was_tried()
    {
        await using var login = new ScriptedLogin();

        string method = await login.RunAsync(
            [new SshPublicKeyAuthentication(LoginKeys.SmallRsa, LoginKeys.Ed25519, LoginKeys.P256)],
            message =>
                message.ToString() switch
                {
                    "query p256 ecdsa-sha2-nistp256" => [PublicKeyOk(message)],
                    "sign p256 ecdsa-sha2-nistp256" => [Success],
                    _ => [Failure("publickey")],
                }
        );

        Assert.Equal("publickey", method);
        Assert.Equal(
            ["publickey rsa1024 NotTried", "publickey ed25519 Refused", "publickey p256 Accepted"],
            Describe(login.Attempts!)
        );
        Assert.Contains("policy", login.Attempts![0].WhyNotTried, StringComparison.Ordinal);
    }

    [Fact(Timeout = Limit)]
    public async Task A_login_that_needs_no_method_has_no_attempts()
    {
        await using var login = new ScriptedLogin();

        await login.RunAsync([new LoginApplication().Password("p")], _ => [Success]);

        Assert.Empty(login.Attempts!);
    }

    // sshd with `AuthenticationMethods publickey,keyboard-interactive` names only the first of the two at first. A walk that
    // went on from the key would never come back to the method in front of it.
    [Fact(Timeout = Limit)]
    public async Task After_a_partial_success_the_walk_starts_again_at_the_first_method()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        string method = await login.RunAsync(
            [application.Interactive(["123456"]), new SshPublicKeyAuthentication(LoginKeys.Ed25519)],
            message =>
                message.ToString() switch
                {
                    "none" => [Failure("publickey")],
                    "query ed25519 ssh-ed25519" => [PublicKeyOk(message)],
                    "sign ed25519 ssh-ed25519" => [Partial("keyboard-interactive")],
                    "interactive" => [Questions("", "", ("Code: ", false))],
                    _ => [Success],
                }
        );

        Assert.Equal("keyboard-interactive", method);
        Assert.Equal(
            ["none", "query ed25519 ssh-ed25519", "sign ed25519 ssh-ed25519", "interactive", "answer 123456"],
            login.Heard
        );
    }

    [Fact(Timeout = Limit)]
    public async Task What_the_server_has_accepted_is_not_offered_again_and_what_it_has_refused_is()
    {
        using RemoteSecret password = RemoteSecret.FromText("p");
        await using var login = new ScriptedLogin();
        int step = 0;

        string method = await login.RunAsync(
            [
                new SshPasswordAuthentication(password),
                new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.P256),
                new SshPublicKeyAuthentication(LoginKeys.Other),
            ],
            message =>
                (++step) switch
                {
                    // none, the password, the first key.
                    1 or 2 or 3 => [Failure("password", "publickey")],
                    4 => [PublicKeyOk(message)],
                    5 => [Partial("password", "publickey")],
                    // The password again, now it is right.
                    6 => [Partial("password", "publickey")],
                    7 => [PublicKeyOk(message)],
                    8 => [Partial("password", "publickey")],
                    9 => [PublicKeyOk(message)],
                    _ => [Success],
                }
        );

        Assert.Equal("publickey", method);
        Assert.Equal(
            [
                "none",
                "password p",
                "query ed25519 ssh-ed25519",
                "query p256 ecdsa-sha2-nistp256",
                "sign p256 ecdsa-sha2-nistp256",
                "password p",
                "query ed25519 ssh-ed25519",
                "sign ed25519 ssh-ed25519",
                "query other ssh-ed25519",
                "sign other ssh-ed25519",
            ],
            login.Heard
        );
    }

    // The server accepts whatever it gets and always wants more. Each thing the client has is used up by that: a key and a
    // given password once, a callback as often as its method allows.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_server_that_is_never_content_ends_the_login(bool answersQueries)
    {
        using RemoteSecret password = RemoteSecret.FromText("given");
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();
        string[] all = ["password", "publickey", "keyboard-interactive"];

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new SshPasswordAuthentication(password),
                    application.Password("asked"),
                    application.Interactive(["never"]),
                    new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.P256),
                    new SshPublicKeyAuthentication(LoginKeys.P256),
                ],
                message =>
                    answersQueries && message.ToString().StartsWith("query", StringComparison.Ordinal)
                        ? [PublicKeyOk(message)]
                        : [Partial(all)]
            )
        );

        List<string> expected = ["none", "password given"];
        expected.AddRange(Enumerable.Repeat("password asked", 3));
        expected.AddRange(Enumerable.Repeat("interactive", 3));
        foreach (string key in (string[])["ed25519 ssh-ed25519", "p256 ecdsa-sha2-nistp256"])
        {
            expected.Add($"query {key}");
            if (answersQueries)
            {
                expected.Add($"sign {key}");
            }
        }

        Assert.Equal(expected, login.Heard);
        Assert.Equal(["password 1", "password 2", "password 3"], application.Asked);
        Assert.Equal(9, error.Attempts.Count);
        Assert.All(error.Attempts, attempt => Assert.Equal(SshAuthenticationOutcome.PartiallyAccepted, attempt.Outcome));
    }

    [Fact(Timeout = Limit)]
    public async Task The_attempts_of_a_callback_count_for_the_whole_login()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new SshPasswordAuthentication((request, _) => application.Password(request, ["a", null, "b", "c", "d"]))
                    {
                        MaxAttempts = 4,
                    },
                    new SshPublicKeyAuthentication(LoginKeys.Ed25519),
                ],
                message =>
                    message.Method switch
                    {
                        "publickey" when message.IsFlagged => [Partial("password", "publickey")],
                        "publickey" => [PublicKeyOk(message)],
                        _ => [Failure("password", "publickey")],
                    }
            )
        );

        // Giving up ends the questions of one walk. The next walk goes on counting.
        Assert.Equal(["password 1", "password 2", "password 3", "password 4"], application.Asked);
        Assert.Equal(
            ["none", "password a", "query ed25519 ssh-ed25519", "sign ed25519 ssh-ed25519", "password b", "password c"],
            login.Heard
        );
    }

    [Fact(Timeout = Limit)]
    public async Task A_method_that_the_latest_list_does_not_name_is_not_tried_on()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    application.Password("a", "b"),
                    new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.P256),
                    application.Interactive(["a"], ["b"]),
                ],
                message =>
                    message.Method switch
                    {
                        "none" => [Failure("password")],
                        "password" => [Failure("publickey")],
                        "publickey" => [Failure("keyboard-interactive")],
                        _ => [Failure("hostbased")],
                    }
            )
        );

        Assert.Equal(["none", "password a", "query ed25519 ssh-ed25519", "interactive"], login.Heard);
        Assert.Equal(["hostbased"], error.AcceptedMethods);
    }

    // A method that has more to offer stops in the middle of it, for a server counts every request, those too for a method that
    // it does not take any more.
    [Theory(Timeout = Limit)]
    [InlineData("two keys", "query ed25519 ssh-ed25519")]
    [InlineData("two keys of an agent", "query ed25519 ssh-ed25519")]
    [InlineData("two key files", "query file ssh-ed25519")]
    [InlineData("one key with two algorithms", "query rsa rsa-sha2-512")]
    [InlineData("a second try", "interactive, answer a")]
    public async Task A_method_stops_where_the_latest_list_does_not_name_it(string has, string sent)
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-login-");
        try
        {
            SshAuthenticationMethod method = has switch
            {
                "two keys" => new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.P256),
                "two keys of an agent" => new SshAgentAuthentication(
                    new SigningAgent(LoginKeys.Ed25519, LoginKeys.P256).Connector
                ),
                "two key files" => new SshPublicKeyAuthentication([
                    Write("first", OpenSshKeyFileTests.Ed25519),
                    Write("second", OpenSshKeyFileTests.P256),
                ]),
                "one key with two algorithms" => new SshPublicKeyAuthentication(LoginKeys.Rsa),
                _ => new LoginApplication().Interactive(["a"]),
            };
            await using var login = new ScriptedLogin();

            SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
                login.RunAsync(
                    [method],
                    message =>
                        message.ToString() switch
                        {
                            "none" => [Failure("publickey", "keyboard-interactive")],
                            "interactive" => [Questions("", "", ("Password: ", false))],
                            _ => [Failure("password")],
                        }
                )
            );

            Assert.Equal($"none, {sent}", string.Join(", ", login.Heard));
            Assert.Equal(SshAuthenticationOutcome.Refused, Assert.Single(error.Attempts).Outcome);
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        string Write(string name, string text)
        {
            string path = Path.Combine(folder.FullName, name);
            File.WriteAllText(path, text);
            return path;
        }
    }

    // The server counts every refusal. A key that one method had refused costs nothing more in the next.
    [Fact(Timeout = Limit)]
    public async Task A_key_that_was_refused_is_not_offered_by_the_next_method()
    {
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.Ed25519),
                    new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.P256),
                ],
                _ => [Failure("publickey")]
            )
        );

        Assert.Equal(["none", "query ed25519 ssh-ed25519", "query p256 ecdsa-sha2-nistp256"], login.Heard);
        Assert.Equal(["publickey ed25519 Refused", "publickey p256 Refused"], Describe(error));
    }

    [Fact(Timeout = Limit)]
    public async Task The_failure_holds_what_was_tried_and_what_the_server_accepts()
    {
        using RemoteSecret password = RemoteSecret.FromText("p");
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new LoginApplication().Interactive(["never"]),
                    new SshPasswordAuthentication(password),
                    new SshPublicKeyAuthentication(LoginKeys.SmallRsa, LoginKeys.Ed25519, LoginKeys.P256),
                    new SshPublicKeyAuthentication(),
                ],
                message =>
                    message.ToString() switch
                    {
                        "query p256 ecdsa-sha2-nistp256" => [Failure("publickey", "hostbased")],
                        _ => [Failure("password", "publickey")],
                    }
            )
        );

        Assert.Equal(
            [
                "password  Refused",
                "publickey rsa1024 NotTried",
                "publickey ed25519 Refused",
                "publickey p256 Refused",
                "publickey  NotTried",
                "keyboard-interactive  NotTried",
            ],
            Describe(error)
        );
        Assert.Equal(["publickey", "hostbased"], error.AcceptedMethods);
        Assert.Equal(login.Link.Endpoint, error.Endpoint);
        Assert.False(error.IsTransient);
        Assert.Null(error.InnerException);
        Assert.Contains("publickey, hostbased", error.Message, StringComparison.Ordinal);
        Assert.False(login.Next.WasAttached);
    }

    // Many programs show no more of a failure than its message. The attempts have the rest.
    [Fact(Timeout = Limit)]
    public async Task The_message_of_the_failure_ends_with_why_the_first_three_were_not_tried()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new SshPublicKeyAuthentication(LoginKeys.SmallRsa, LoginKeys.Ed25519),
                    application.Password((string?)null),
                    new SshPublicKeyAuthentication(),
                    application.Interactive(["never"]),
                ],
                _ => [Failure("password", "publickey")]
            )
        );

        string?[] expected =
        [
            $"The algorithm policy does not allow the key {LoginKeys.SmallRsa.PublicKey.Fingerprint}: it has 1024 bits, "
                + "and an RSA key needs 2048.",
            // This one was refused.
            null,
            "No password was given.",
            "No key was given.",
            "The server does not accept the method keyboard-interactive.",
        ];
        Assert.Equal(expected, error.Attempts.Select(attempt => attempt.WhyNotTried));
        Assert.EndsWith($" {expected[0]} {expected[2]} {expected[3]}", error.Message, StringComparison.Ordinal);
    }

    // The way to find out what a server accepts.
    [Fact(Timeout = Limit)]
    public async Task Without_a_method_the_failure_still_names_what_the_server_accepts()
    {
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([], _ => [Failure("publickey", "password")])
        );

        Assert.Equal(["none"], login.Heard);
        Assert.Empty(error.Attempts);
        Assert.Equal(["publickey", "password"], error.AcceptedMethods);
    }

    // What the server names is text of the server: a name with an escape in it never gets as far as the failure.
    [Fact(Timeout = Limit)]
    public async Task A_name_that_is_none_is_left_out_of_the_list()
    {
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([], _ => [Failure("pass\u001b[2Jword", "", "publickey")])
        );

        Assert.Equal(["publickey"], error.AcceptedMethods);
        Assert.DoesNotContain("\u001b", error.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = Limit)]
    public async Task Each_attempt_is_logged_and_so_is_the_success()
    {
        var logger = new RecordingLogger();
        var application = new LoginApplication();
        await using var login = new ScriptedLogin(logger: logger) { Banner = application.Banner };

        await login.RunAsync(
            [
                application.Password("secret one", "secret two"),
                new SshPublicKeyAuthentication(LoginKeys.SmallRsa, LoginKeys.Ed25519),
                application.Interactive(["secret answer"]),
            ],
            message =>
                message.ToString() switch
                {
                    "none" => [Banner("secret banner"), Failure("password")],
                    "password secret one" => [Failure("password")],
                    "password secret two" => [Partial("publickey")],
                    "query ed25519 ssh-ed25519" => [PublicKeyOk(message)],
                    "sign ed25519 ssh-ed25519" => [Partial("keyboard-interactive")],
                    "interactive" => [Questions("secret name", "secret instruction", ("secret prompt", false))],
                    _ => [Success],
                }
        );

        // The recording logger marks the lines that are not at Debug.
        string[] lines = [.. logger.Lines];
        (string Method, string Outcome)[] expected =
        [
            ("password", "refused"),
            ("password", "accepted"),
            ("publickey", "no verdict"),
            ("publickey", "accepted"),
            ("keyboard-interactive", "accepted"),
        ];
        Assert.Equal(expected.Length + 1, lines.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.DoesNotContain("Information", lines[i], StringComparison.Ordinal);
            Assert.Contains("peer.test:22", lines[i], StringComparison.Ordinal);
            Assert.Contains(expected[i].Method, lines[i], StringComparison.Ordinal);
            Assert.Contains(expected[i].Outcome, lines[i], StringComparison.Ordinal);
        }

        Assert.Contains(LoginKeys.SmallRsa.PublicKey.Fingerprint, lines[2], StringComparison.Ordinal);
        Assert.Contains("The algorithm policy does not allow the key", lines[2], StringComparison.Ordinal);
        Assert.Contains(LoginKeys.Ed25519.PublicKey.Fingerprint, lines[3], StringComparison.Ordinal);
        Assert.StartsWith("Information", lines[^1], StringComparison.Ordinal);
        Assert.Contains("keyboard-interactive", lines[^1], StringComparison.Ordinal);
        Assert.All(lines, line => Assert.DoesNotContain("secret", line, StringComparison.Ordinal));
    }

    private static IEnumerable<string> Describe(SshAuthenticationException error) => Describe(error.Attempts);

    private static IEnumerable<string> Describe(IReadOnlyList<SshAuthenticationAttempt> attempts) =>
        attempts.Select(attempt => $"{attempt.Method} {LoginKeys.NameOf(attempt.KeyFingerprint)} {attempt.Outcome}");
}
