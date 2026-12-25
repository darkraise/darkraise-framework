using System.Collections.Concurrent;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using Darkraise.Tests.Remote.Ssh.Agent;
using Darkraise.Tests.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The public key method with the certificates of an agent and with those of the application for keys that the agent holds, the
// binding of the agent's connection to the session (OpenSSH's PROTOCOL.agent section 1), and an agent that says no.
public sealed class SshAuthenticatorAgentCertificateTests
{
    private const int Limit = 60_000;
    private const string Ed25519Certificate = "ssh-ed25519-cert-v01@openssh.com";

    // Any bytes will do: the login passes them on as they came.
    private static readonly byte[] HostKey = [1, 2, 3];
    private static readonly byte[] HostSignature = [4, 5, 6, 7];

    // The agent lists its certificates and then its keys, the security key first. A security key waits for a hand, so all
    // that has to do with it comes last. A certificate that both have is offered once, and one whose key the agent does not
    // list by itself is of no use, because the agent would not know what to sign with.
    [Fact(Timeout = Limit)]
    public async Task Certificates_come_before_keys_and_security_keys_behind_all_others()
    {
        SshCertificate own = Certify(LoginKeys.P256, "own");
        var agent = new ScriptedAgent(LoginKeys.SkEd25519)
        {
            Certificates =
            [
                Certify(LoginKeys.SkEd25519, "sk own"),
                own,
                new CertificateBuilder(LoginKeys.Ed25519.PublicKey, LoginKeys.Other) { Role = 2 }.Certificate(),
            ],
            OtherKeys = [LoginKeys.Ed25519, LoginKeys.P256],
        };
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new SshAgentAuthentication(agent)
                    {
                        Certificates =
                        [
                            Certify(LoginKeys.SkEd25519, "sk given"),
                            Certify(LoginKeys.Rsa, "of no key there"),
                            own,
                            Certify(LoginKeys.Ed25519, "given"),
                        ],
                    },
                ],
                _ => [Failure("publickey")]
            )
        );

        Assert.Equal(
            [
                "p256 own Refused",
                "ed25519 given Refused",
                "ed25519  Refused",
                "p256  Refused",
                "sk-ed25519 sk own Refused",
                "sk-ed25519 sk given Refused",
                "sk-ed25519  Refused",
            ],
            Describe(error.Attempts)
        );
    }

    // The agent finds its key by what it has listed. A certificate from elsewhere means nothing to it, so it is asked with
    // the key.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_certificate_is_signed_for_with_what_the_agent_listed(bool isAgents)
    {
        SshCertificate certificate = Certify(LoginKeys.Ed25519);
        var agent = new ScriptedAgent(LoginKeys.Ed25519) { Certificates = isAgents ? [certificate] : [] };
        await using var login = new ScriptedLogin();

        await login.RunAsync([new SshAgentAuthentication(agent) { Certificates = isAgents ? [] : [certificate] }], Take);

        Assert.Equal(
            ["none", $"query ed25519-cert {Ed25519Certificate}", $"sign ed25519-cert {Ed25519Certificate}"],
            login.Heard
        );
        LoginMessage request = login.Messages[^1];
        byte[] signed = [.. Field(login.Link.SessionId.Span), .. request.SignedPart];
        Assert.True(LoginKeys.Ed25519.PublicKey.Verify(SshSignatureAlgorithm.Ed25519, signed, request.Signature));
        byte[] listed = (isAgents ? certificate.Blob : LoginKeys.Ed25519.PublicKey.Blob).ToArray();
        byte[] asked = [13, .. Field(listed), .. Field(signed), 0, 0, 0, 0];
        Assert.Equal(asked, agent.Requests[^1]);
    }

    // A server that knows the key and not the authority.
    [Fact(Timeout = Limit)]
    public async Task A_refused_certificate_of_the_agent_leaves_its_key_its_turn()
    {
        var agent = new ScriptedAgent(LoginKeys.Ed25519) { Certificates = [Certify(LoginKeys.Ed25519)] };
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [new SshAgentAuthentication(agent)],
            message => message.Algorithm == Ed25519Certificate ? [Failure("publickey")] : Take(message)
        );

        Assert.Equal(["ed25519 test Refused", "ed25519  Accepted"], Describe(login.Attempts!));
        Assert.Equal(1, agent.Connections);
    }

    // A server that wants two keys takes each once, whichever way it is shown.
    [Fact(Timeout = Limit)]
    public async Task A_key_that_was_accepted_in_a_certificate_is_not_the_second_one()
    {
        var agent = new ScriptedAgent(LoginKeys.Ed25519)
        {
            Certificates = [Certify(LoginKeys.Ed25519, "first"), Certify(LoginKeys.Ed25519, "second")],
            OtherKeys = [LoginKeys.P256],
        };
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [new SshAgentAuthentication(agent)],
            message => message is { Algorithm: Ed25519Certificate, IsFlagged: true } ? [Partial("publickey")] : Take(message)
        );

        Assert.Equal(["ed25519 first PartiallyAccepted", "p256  Accepted"], Describe(login.Attempts!));
    }

    [Fact(Timeout = Limit)]
    public async Task A_key_that_may_be_used_brings_its_certificates_along()
    {
        var agent = new ScriptedAgent(LoginKeys.Ed25519)
        {
            Certificates = [Certify(LoginKeys.P256, "of the other key"), Certify(LoginKeys.Ed25519, "own")],
            OtherKeys = [LoginKeys.P256],
        };
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new SshAgentAuthentication(agent)
                    {
                        OnlyKeys = [LoginKeys.Ed25519.PublicKey],
                        Certificates = [Certify(LoginKeys.P256), Certify(LoginKeys.Ed25519, "given")],
                    },
                ],
                _ => [Failure("publickey")]
            )
        );

        Assert.Equal(["ed25519 own Refused", "ed25519 given Refused", "ed25519  Refused"], Describe(error.Attempts));
    }

    // The list is within every limit, and the question to the server would be longer than a message may be. With 256
    // principals it is as long as an authority of OpenSSH's makes one.
    [Fact(Timeout = Limit)]
    public async Task A_certificate_that_is_too_long_does_not_keep_the_next_key_from_its_turn()
    {
        var builder = new CertificateBuilder(LoginKeys.Ed25519.PublicKey, LoginKeys.Other)
        {
            Principals = [.. Enumerable.Repeat(new string('p', 130), 256)],
        };
        var agent = new ScriptedAgent(LoginKeys.Ed25519) { Certificates = [builder.Certificate()] };
        await using var login = new ScriptedLogin();

        await login.RunAsync([new SshAgentAuthentication(agent)], Take);

        Assert.Equal(["none", "query ed25519 ssh-ed25519", "sign ed25519 ssh-ed25519"], login.Heard);
        Assert.Equal(["ed25519 test NotTried", "ed25519  Accepted"], Describe(login.Attempts!));
        Assert.Contains("32768", login.Attempts![0].WhyNotTried, StringComparison.Ordinal);
    }

    // The agent does not look at what it is given to keep, and the server would refuse it.
    [Fact(Timeout = Limit)]
    public async Task A_damaged_certificate_of_the_agent_is_no_attempt()
    {
        byte[] damaged = Certify(LoginKeys.Ed25519).Blob.ToArray();
        damaged[^1] ^= 1;
        byte[] list = SigningAgent.ListOf([damaged, LoginKeys.Ed25519.PublicKey.Blob.ToArray()]);
        var agent = new ScriptedAgent(LoginKeys.Ed25519) { Answers = request => request.Span[0] == 11 ? list : null };
        await using var login = new ScriptedLogin();

        await login.RunAsync([new SshAgentAuthentication(agent)], Take);

        Assert.Equal(["ed25519  Accepted"], Describe(login.Attempts!));
    }

    // Nobody can say what it is over, so the server is not asked about it, and the next one has its turn.
    [Fact(Timeout = Limit)]
    public async Task A_certificate_of_a_type_that_is_not_known_here_is_not_offered()
    {
        byte[] unknown = [.. Field("ssh-mldsa44-ed25519-cert-v01@openssh.com"), .. Field("whatever stands there")];
        byte[] list = SigningAgent.ListOf([unknown, LoginKeys.Ed25519.PublicKey.Blob.ToArray()]);
        var agent = new ScriptedAgent(LoginKeys.Ed25519) { Answers = request => request.Span[0] == 11 ? list : null };
        await using var login = new ScriptedLogin();

        await login.RunAsync([new SshAgentAuthentication(agent)], Take);

        Assert.Equal(["none", "query ed25519 ssh-ed25519", "sign ed25519 ssh-ed25519"], login.Heard);
        Assert.Equal(
            [SshAuthenticationOutcome.NotTried, SshAuthenticationOutcome.Accepted],
            login.Attempts!.Select(attempt => attempt.Outcome)
        );
    }

    // The words with which agents answer the binding: yes, "I do not know this", "I could not do it", and yes as Windows'
    // agent says it from 8.9 on. Whatever it is, the agent then lists and signs over the same connection. One that hangs up
    // instead, as Windows' agent up to 8.6 does, is connected to once more and not asked again.
    [Theory(Timeout = Limit)]
    [InlineData("06", true, 1)]
    [InlineData("0000000106", true, 1)]
    [InlineData("05", false, 1)]
    [InlineData("1C", false, 1)]
    [InlineData("", false, 2)]
    public async Task The_agent_is_told_the_host_before_anything_else(string answer, bool isBound, int connections)
    {
        var agent = new ScriptedAgent(LoginKeys.Ed25519)
        {
            Answers = request => request.Span[0] == 27 ? Convert.FromHexString(answer) : null,
        };
        var logger = new RecordingLogger();
        await using var login = new ScriptedLogin(logger: logger);
        login.Link.HostKeyBlob = HostKey;
        login.Link.HostKeySignature = HostSignature;

        string method = await login.RunAsync([new SshAgentAuthentication(agent)], Take);

        Assert.Equal("publickey", method);
        Assert.Equal(connections, agent.Connections);
        Assert.Equal((byte[])[27, 11, 13], agent.Requests.Select(request => request[0]));

        // The last byte says that the connection logs in and is not a forwarded one.
        byte[] binding =
        [
            27,
            .. Field("session-bind@openssh.com"),
            .. Field(HostKey),
            .. Field(login.Link.SessionId.Span),
            .. Field(HostSignature),
            0,
        ];
        Assert.Equal(binding, agent.Requests[0]);
        string state = isBound ? "bound" : "not bound";
        Assert.Equal(
            $"Login to peer.test:22: the SSH agent answered, and its connection is {state} to this session.",
            logger.Lines.First()
        );
    }

    // Behind a partial success the agent is connected to anew, and that connection has to be bound too.
    [Fact(Timeout = Limit)]
    public async Task Each_connection_to_the_agent_is_bound()
    {
        var agent = new ScriptedAgent(LoginKeys.Ed25519) { OtherKeys = [LoginKeys.P256] };
        await using var login = new ScriptedLogin();
        login.Link.HostKeyBlob = HostKey;

        await login.RunAsync(
            [new SshAgentAuthentication(agent)],
            message => message is { Algorithm: "ssh-ed25519", IsFlagged: true } ? [Partial("publickey")] : Take(message)
        );

        Assert.Equal((byte[])[27, 11, 13, 27, 11, 13], agent.Requests.Select(request => request[0]));
        Assert.Equal(2, agent.Connections);
    }

    // The connect, the binding, the second connect and the list have the time of one answer together. The agent takes six of
    // the ten seconds to hang up, and has four left.
    [Fact(Timeout = Limit)]
    public async Task All_that_comes_before_the_list_has_one_limit()
    {
        var clock = new ManualClock();
        var first = new AgentStream();
        var second = new AgentStream();
        var streams = new Queue<Stream>([first, second]);
        await using var login = new ScriptedLogin(time: clock) { RoundTripTimeout = TimeSpan.FromSeconds(10) };
        login.Link.HostKeyBlob = HostKey;
        Task<string> running = login.Start([
            new SshAgentAuthentication(new StubConnector(_ => Task.FromResult(streams.Dequeue()))),
            new SshPublicKeyAuthentication(LoginKeys.Ed25519),
        ]);
        await login.GreetAsync("publickey");
        Assert.Equal(27, (int)(await first.ReceiveAsync(login.Token))[0]);
        clock.Advance(TimeSpan.FromSeconds(6));
        first.End();
        Assert.Equal((byte[])[11], await second.ReceiveAsync(login.Token));

        clock.Advance(TimeSpan.FromSeconds(4));

        Assert.Equal("query ed25519 ssh-ed25519", (await login.ReceiveAsync()).ToString());
        login.Send(Success);
        Assert.Equal("publickey", await login.EndAsync(running));
        SshAuthenticationAttempt attempt = login.Attempts![0];
        Assert.Equal(SshAuthenticationOutcome.NotTried, attempt.Outcome);
        Assert.Equal("The SSH agent did not answer in time.", attempt.WhyNotTried);
        await first.Closed.WaitAsync(login.Token);
        await second.Closed.WaitAsync(login.Token);
    }

    // An agent that takes the binding and says nothing has the time of one answer, as one that does not list its keys has. It is
    // not connected to once more, because it did not hang up.
    [Fact(Timeout = Limit)]
    public async Task An_agent_that_never_answers_the_binding_is_passed_over()
    {
        var clock = new ManualClock();
        var stream = new AgentStream();
        int connections = 0;
        var connector = new StubConnector(_ =>
        {
            connections++;
            return Task.FromResult<Stream>(stream);
        });
        await using var login = new ScriptedLogin(time: clock) { RoundTripTimeout = TimeSpan.FromSeconds(10) };
        login.Link.HostKeyBlob = HostKey;
        Task<string> running = login.Start([
            new SshAgentAuthentication(connector),
            new SshPublicKeyAuthentication(LoginKeys.Ed25519),
        ]);
        await login.GreetAsync("publickey");
        Assert.Equal(27, (int)(await stream.ReceiveAsync(login.Token))[0]);

        clock.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal("query ed25519 ssh-ed25519", (await login.ReceiveAsync()).ToString());
        login.Send(Success);
        Assert.Equal("publickey", await login.EndAsync(running));
        Assert.Equal("The SSH agent did not answer in time.", login.Attempts![0].WhyNotTried);
        await stream.Closed.WaitAsync(login.Token);
        Assert.Equal(1, connections);
    }

    // The user said no to the agent and still has the key in a file. The server has judged nothing, so the key has its turn
    // there.
    [Fact(Timeout = Limit)]
    public async Task A_key_that_the_agent_did_not_sign_with_logs_in_from_its_file()
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-login-");
        try
        {
            string path = Path.Combine(folder.FullName, "id");
            await File.WriteAllTextAsync(path, OpenSshKeyFileTests.Ed25519, TestContext.Current.CancellationToken);
            using SshPrivateKey key = LoginKeys.NewEd25519();
            var agent = new ScriptedAgent(key) { Answers = request => request.Span[0] == 13 ? [5] : null };
            var logger = new RecordingLogger();
            await using var login = new ScriptedLogin(logger: logger);

            string method = await login.RunAsync(
                [new SshAgentAuthentication(agent), new SshPublicKeyAuthentication([path])],
                Take
            );

            Assert.Equal("publickey", method);
            Assert.Equal(["none", "query file ssh-ed25519", "query file ssh-ed25519", "sign file ssh-ed25519"], login.Heard);
            Assert.Equal(["file  NotSigned", "file  Accepted"], Describe(login.Attempts!));
            Assert.Equal("The SSH agent refused the request.", login.Attempts![0].WhyNotTried);
            Assert.Null(login.Attempts[1].WhyNotTried);
            string line =
                $"Login to peer.test:22: publickey with the key {key.PublicKey.Fingerprint} was not signed by the agent. "
                + "The SSH agent refused the request.";
            Assert.Contains(line, logger.Lines);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // A no is an answer: the agent is there, and the next key in its list has its turn. The key itself has none behind its
    // certificate, because its user has said no to it. The failure tells it apart from what the server has refused.
    [Fact(Timeout = Limit)]
    public async Task An_agent_that_says_no_is_asked_for_the_next()
    {
        var agent = new ScriptedAgent(LoginKeys.Ed25519)
        {
            Certificates = [Certify(LoginKeys.Ed25519)],
            OtherKeys = [LoginKeys.P256],
            Answers = request => request.Span[0] == 13 ? [5] : null,
        };
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshAgentAuthentication(agent)],
                message => message.Algorithm == "ecdsa-sha2-nistp256" ? [Failure("publickey")] : Take(message)
            )
        );

        Assert.Equal(["ed25519 test NotSigned", "p256  Refused"], Describe(error.Attempts));
        Assert.Contains("refused 1 of 2 attempts", error.Message, StringComparison.Ordinal);
        Assert.Contains("The SSH agent refused the request.", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, agent.Connections);
    }

    // The resolver has two methods over one agent, the first for the named keys, and the agent has the key and a certificate
    // over it. An application may have a second agent with the same key. Whoever has declined it is asked no second time, and
    // the keys that nobody declined keep their turn.
    [Fact(Timeout = Limit)]
    public async Task A_key_that_was_declined_is_asked_for_once_in_a_walk()
    {
        var agent = new ScriptedAgent(LoginKeys.SkEd25519)
        {
            Certificates = [Certify(LoginKeys.SkEd25519)],
            OtherKeys = [LoginKeys.SkP256],
            Answers = request => request.Span[0] == 13 ? [5] : null,
        };
        var second = new ScriptedAgent(LoginKeys.SkEd25519) { Certificates = [Certify(LoginKeys.SkEd25519, "second")] };
        var told = new ConcurrentQueue<string?>();
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new SshAgentAuthentication(agent) { OnlyKeys = [LoginKeys.SkEd25519.PublicKey], SecurityKeyWait = Note },
                    new SshAgentAuthentication(agent) { SecurityKeyWait = Note },
                    new SshAgentAuthentication(second) { SecurityKeyWait = Note },
                ],
                Take
            )
        );

        Assert.Equal(["sk-ed25519 test NotSigned", "sk-p256  NotSigned"], Describe(error.Attempts));
        Assert.Equal(["sk-ed25519", "sk-p256"], told);
        Assert.Equal(2, agent.Requests.Count(request => request[0] == 13));
        Assert.Equal((byte[])[11], second.Requests.Select(request => request[0]));

        void Note(SshSecurityKeyWait wait) => told.Enqueue(LoginKeys.NameOf(wait.Key.Fingerprint));
    }

    // Behind a partial success the login is a new one for its user: the key that they did not touch in time may be the only
    // one that the server wants now.
    [Fact(Timeout = Limit)]
    public async Task A_key_that_was_declined_is_asked_for_again_behind_a_partial_success()
    {
        int asked = 0;
        var agent = new ScriptedAgent(LoginKeys.Ed25519)
        {
            OtherKeys = [LoginKeys.P256],
            Answers = request => request.Span[0] == 13 && Interlocked.Increment(ref asked) == 1 ? [5] : null,
        };
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [new SshAgentAuthentication(agent)],
            message => message is { Algorithm: "ecdsa-sha2-nistp256", IsFlagged: true } ? [Partial("publickey")] : Take(message)
        );

        Assert.Equal(["ed25519  NotSigned", "p256  PartiallyAccepted", "ed25519  Accepted"], Describe(login.Attempts!));
    }

    // The agent has the key only inside its own certificate. It would not know what to sign with for another one.
    [Fact(Timeout = Limit)]
    public async Task A_certificate_over_a_key_that_the_agent_lists_in_another_one_alone_is_passed_over()
    {
        SshCertificate own = Certify(LoginKeys.Ed25519, "own");
        byte[] list = SigningAgent.ListOf([own.Blob.ToArray()]);
        var agent = new ScriptedAgent(LoginKeys.Ed25519)
        {
            Certificates = [own],
            Answers = request => request.Span[0] == 11 ? list : null,
        };
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshAgentAuthentication(agent) { Certificates = [Certify(LoginKeys.Ed25519, "given")] }],
                _ => [Failure("publickey")]
            )
        );

        Assert.Equal(["ed25519 own Refused"], Describe(error.Attempts));
    }

    // The server has the key from the agent and wants another one. The same key in a file is not that one, with a certificate
    // or without.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_key_that_was_accepted_from_the_agent_is_not_offered_from_its_file(bool byCertificate)
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-login-");
        try
        {
            string path = Path.Combine(folder.FullName, "id");
            using SshPrivateKey key = LoginKeys.NewEd25519();
            string beside = new CertificateBuilder(key.PublicKey, LoginKeys.Other) { KeyId = "beside" }.Line();
            await File.WriteAllTextAsync(path, OpenSshKeyFileTests.Ed25519, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(path + "-cert.pub", beside, TestContext.Current.CancellationToken);
            var agent = new ScriptedAgent(key) { Certificates = byCertificate ? [Certify(key, "agent")] : [] };
            await using var login = new ScriptedLogin();

            await login.RunAsync(
                [
                    new SshAgentAuthentication(agent),
                    new SshPublicKeyAuthentication([path]),
                    new SshPublicKeyAuthentication(LoginKeys.P256),
                ],
                message =>
                    message.IsFlagged && message.Algorithm != "ecdsa-sha2-nistp256" ? [Partial("publickey")] : Take(message)
            );

            Assert.Equal(
                [$"file {(byCertificate ? "agent" : "")} PartiallyAccepted", "p256  Accepted"],
                Describe(login.Attempts!)
            );
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static SshCertificate Certify(SshPrivateKey key, string keyId = "test") =>
        new CertificateBuilder(key.PublicKey, LoginKeys.Other) { KeyId = keyId }.Certificate();

    private static byte[][] Take(LoginMessage message) =>
        message.Number != 50 || message.Method == "none" ? [Failure("publickey")]
        : message.IsFlagged ? [Success]
        : [PublicKeyOk(message)];

    private static IEnumerable<string> Describe(IReadOnlyList<SshAuthenticationAttempt> attempts) =>
        attempts.Select(attempt => $"{LoginKeys.NameOf(attempt.KeyFingerprint)} {attempt.CertificateId} {attempt.Outcome}");
}
