using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// Security keys in an agent, which may wait for a hand: when the application is told, what it is told, and that it always
// hears of the end.
public sealed class SshAuthenticatorSecurityKeyTests
{
    private const int Limit = 60_000;

    private readonly LoginApplication _application = new();

    // The server is asked first, so nobody touches a key that it does not want. What came before that is shown before it, and the
    // agent is asked when the application has returned.
    [Theory(Timeout = Limit)]
    [InlineData("sk-ed25519", "sk-ssh-ed25519", "@openssh.com", SshSignatureAlgorithm.SecurityKeyEd25519)]
    [InlineData("sk-p256", "sk-ecdsa-sha2-nistp256", "@openssh.com", SshSignatureAlgorithm.SecurityKeyEcdsaNistP256)]
    [InlineData("sk-ed25519-cert", "sk-ssh-ed25519", "-cert-v01@openssh.com", SshSignatureAlgorithm.SecurityKeyEd25519)]
    [InlineData(
        "sk-p256-cert",
        "sk-ecdsa-sha2-nistp256",
        "-cert-v01@openssh.com",
        SshSignatureAlgorithm.SecurityKeyEcdsaNistP256
    )]
    public async Task The_application_is_told_when_the_server_would_take_the_key(
        string name,
        string type,
        string suffix,
        SshSignatureAlgorithm kind
    )
    {
        SshPrivateKey key = kind == SshSignatureAlgorithm.SecurityKeyEd25519 ? LoginKeys.SkEd25519 : LoginKeys.SkP256;
        bool isCertificate = name.EndsWith("-cert", StringComparison.Ordinal);
        var agent = new ScriptedAgent(key)
        {
            Certificates = isCertificate ? [new CertificateBuilder(key.PublicKey, LoginKeys.Other).Certificate()] : [],
            Answers = request =>
            {
                if (request.Span[0] == 13)
                {
                    _application.Note("the agent");
                }

                return null;
            },
        };
        SshSecurityKeyWait? told = null;
        bool wasOver = true;
        await using var login = new ScriptedLogin { Banner = _application.Banner };

        await login.RunAsync(
            [
                new SshAgentAuthentication(agent)
                {
                    SecurityKeyWait = wait =>
                    {
                        _application.Note("touch");
                        told = wait;
                        wasOver = wait.Completion.IsCompleted;
                    },
                },
            ],
            message => message.Method == "publickey" && !message.IsFlagged ? [Banner("hurry"), .. Take(message)] : Take(message)
        );

        string algorithm = type + suffix;
        Assert.Equal(["none", $"query {name} {algorithm}", $"sign {name} {algorithm}"], login.Heard);
        Assert.Equal([$"{algorithm}?", "banner hurry", "touch", "the agent", $"{algorithm}!"], _application.Asked);
        Assert.NotNull(told);
        Assert.Equal("peer.test:22", told.Endpoint.ToString());
        Assert.Equal("user", told.UserName);
        Assert.Equal(key.PublicKey, told.Key);
        Assert.Equal("the scripted agent's key", told.Comment);
        Assert.False(wasOver);
        Assert.True(told.Completion.IsCompletedSuccessfully);

        // The flags and the counter stand behind the signature, and the device has signed them too.
        LoginMessage request = login.Messages[^1];
        byte[] signed = [.. Field(login.Link.SessionId.Span), .. request.SignedPart];
        Assert.True(key.PublicKey.Verify(kind, signed, request.Signature));
    }

    // A key of another kind signs without anybody, and one that the server refuses does not sign at all.
    [Fact(Timeout = Limit)]
    public async Task Nobody_is_told_of_a_key_that_does_not_wait()
    {
        var agent = new ScriptedAgent(LoginKeys.SkEd25519) { OtherKeys = [LoginKeys.Ed25519] };
        await using var login = new ScriptedLogin();

        await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshAgentAuthentication(agent) { SecurityKeyWait = _ => _application.Note("touch") }],
                message =>
                    message.Method == "publickey" && !message.IsFlagged && message.Algorithm == "ssh-ed25519"
                        ? Take(message)
                        : [Failure("publickey")]
            )
        );

        Assert.Equal(
            ["none", "query ed25519 ssh-ed25519", "sign ed25519 ssh-ed25519", "query sk-ed25519 sk-ssh-ed25519@openssh.com"],
            login.Heard
        );
        Assert.Equal(["ssh-ed25519?"], _application.Asked);
        Assert.Single(agent.Requests, request => request[0] == 13);
    }

    [Fact(Timeout = Limit)]
    public async Task A_security_key_logs_in_when_nobody_wants_to_be_told()
    {
        var logger = new RecordingLogger();
        await using var login = new ScriptedLogin(logger: logger);

        await login.RunAsync([new SshAgentAuthentication(new ScriptedAgent(LoginKeys.SkP256))], Take);

        // The log tells of it all the same.
        string fingerprint = LoginKeys.SkP256.PublicKey.Fingerprint;
        Assert.Equal(
            [
                "Login to peer.test:22: the SSH agent answered, and its connection is not bound to this session.",
                $"Login to peer.test:22: waiting for the security key {fingerprint} to sign.",
                $"Login to peer.test:22: the wait for the security key {fingerprint} is over.",
                $"Login to peer.test:22: publickey with the key {fingerprint} was accepted.",
                "Information: Logged in to peer.test:22 with the method publickey.",
            ],
            logger.Lines
        );
    }

    // Whoever shows a message takes it away when the wait is over, so it has to end in every way that the login can go on or end.
    [Theory(Timeout = Limit)]
    [InlineData("the key signs")]
    [InlineData("its owner says no")]
    [InlineData("the agent hangs up")]
    [InlineData("the server is gone")]
    [InlineData("the connect is cancelled")]
    public async Task The_wait_is_over_in_whatever_way_it_ends(string end)
    {
        using var cancel = new CancellationTokenSource();
        var touched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var told = new TaskCompletionSource<SshSecurityKeyWait>(TaskCreationOptions.RunContinuationsAsynchronously);
        var agent = new ScriptedAgent(LoginKeys.SkEd25519)
        {
            SignsAfter = touched.Task,
            Answers = request =>
                (request.Span[0], end) switch
                {
                    (13, "its owner says no") => [5],
                    (13, "the agent hangs up") => [],
                    _ => null,
                },
        };
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start(
            [new SshAgentAuthentication(agent) { SecurityKeyWait = told.SetResult }],
            cancel.Token
        );
        try
        {
            await login.GreetAsync("publickey");
            login.Send(PublicKeyOk(await login.ReceiveAsync()));
            SshSecurityKeyWait wait = await told.Task.WaitAsync(login.Token);
            Assert.False(wait.Completion.IsCompleted);

            switch (end)
            {
                case "the key signs":
                    touched.SetResult();
                    Assert.True((await login.ReceiveAsync()).IsFlagged);
                    login.Send(Success);
                    await login.EndAsync(running);
                    break;
                case "the server is gone":
                    login.Link.End(new RemoteConnectionException("The server is gone.", isTransient: true));
                    await Assert.ThrowsAsync<RemoteConnectionException>(() => login.EndAsync(running));
                    break;
                case "the connect is cancelled":
                    await cancel.CancelAsync();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => login.EndAsync(running));
                    break;
                default:
                    touched.SetResult();
                    SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
                        login.EndAsync(running)
                    );
                    Assert.Equal(
                        end == "its owner says no" ? SshAuthenticationOutcome.NotSigned : SshAuthenticationOutcome.NotTried,
                        Assert.Single(error.Attempts).Outcome
                    );
                    break;
            }

            await wait.Completion.WaitAsync(login.Token);
        }
        finally
        {
            touched.TrySetResult();
        }
    }

    // As with every callback, what it throws is the application's, and the connect ends with it. Nobody touches a key for a login
    // that is over.
    [Fact(Timeout = Limit)]
    public async Task What_the_callback_throws_ends_the_login_before_the_agent_is_asked()
    {
        var thrown = new InvalidOperationException("no window to show it in");
        SshSecurityKeyWait? told = null;
        var agent = new ScriptedAgent(LoginKeys.SkEd25519);
        await using var login = new ScriptedLogin();

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            login.RunAsync(
                [
                    new SshAgentAuthentication(agent)
                    {
                        SecurityKeyWait = wait =>
                        {
                            told = wait;
                            throw thrown;
                        },
                    },
                    new SshPublicKeyAuthentication(LoginKeys.Ed25519),
                ],
                Take
            )
        );

        Assert.Same(thrown, error);
        Assert.Equal(["none", "query sk-ed25519 sk-ssh-ed25519@openssh.com"], login.Heard);
        Assert.Equal((byte[])[11], agent.Requests.Select(request => request[0]));
        Assert.NotNull(told);
        await told.Completion.WaitAsync(login.Token);
    }

    // What waits for the end runs on a thread of its own, even when it asks to run at once: a window that is slow to close
    // must not keep the signature from the server.
    [Fact(Timeout = Limit)]
    public async Task What_waits_for_the_end_holds_nothing_up()
    {
        using var isLoggedIn = new ManualResetEventSlim();
        CancellationToken token = TestContext.Current.CancellationToken;
        Task? closing = null;
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [
                new SshAgentAuthentication(new ScriptedAgent(LoginKeys.SkEd25519))
                {
                    SecurityKeyWait = wait =>
                        closing = wait.Completion.ContinueWith(
                            _ => isLoggedIn.Wait(token),
                            token,
                            TaskContinuationOptions.ExecuteSynchronously,
                            TaskScheduler.Default
                        ),
                },
            ],
            Take
        );

        isLoggedIn.Set();
        Assert.NotNull(closing);
        await closing.WaitAsync(login.Token);
    }

    // It notes what the server is asked beside what the application is told.
    private byte[][] Take(LoginMessage message)
    {
        if (message.Method != "publickey")
        {
            return [Failure("publickey")];
        }

        _application.Note(message.Algorithm + (message.IsFlagged ? "!" : "?"));
        return message.IsFlagged ? [Success] : [PublicKeyOk(message)];
    }
}
