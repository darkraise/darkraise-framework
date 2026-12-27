using System.Buffers.Binary;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using Darkraise.Tests.Remote.Ssh.Agent;
using Darkraise.Tests.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// Logins with an RSA key at servers that may know no other hash than SHA-1 for it, whose signature algorithm is ssh-rsa. What
// such a server shows of its age are the host key algorithms of its first KEXINIT, and that it announces no server-sig-algs.
public sealed class LegacyLoginTests
{
    private const int Limit = 60_000;

    private const string Sha2 = "rsa-sha2-512,rsa-sha2-256";
    private const string Sha2AndSha1 = "rsa-sha2-512,rsa-sha2-256,ssh-rsa";

    // The certificate of an RSA key goes by the names of SHA-2 alone.
    private const string CertificateQuery = "query rsa-cert rsa-sha2-512-cert-v01@openssh.com";

    // The table of rule 21, a row each: the host key algorithms of the KEXINIT and server-sig-algs (`-`: not announced). Behind
    // them stands what an RSA key is offered with while the server refuses each: by the policy for old servers, and by the default
    // one (`-`: it is not tried); and whether the failure of the latter says that the former might help.
    [Theory(Timeout = Limit)]
    // 1: the list names RSA with SHA-2.
    [InlineData("ssh-rsa,rsa-sha2-512,rsa-sha2-256", "rsa-sha2-256,ssh-rsa", "rsa-sha2-256", "rsa-sha2-256", false)]
    [InlineData("ssh-rsa", "ssh-rsa,rsa-sha2-512", "rsa-sha2-512", "rsa-sha2-512", false)]
    [InlineData("ssh-ed25519", "ssh-rsa,rsa-sha2-256,rsa-sha2-512", "rsa-sha2-512", "rsa-sha2-512", false)]
    // 2: it names no RSA algorithm at all.
    [InlineData("ssh-rsa,rsa-sha2-512,rsa-sha2-256", "ssh-ed25519", "-", "-", false)]
    [InlineData("ssh-ed25519", "ssh-ed25519,ecdsa-sha2-nistp256", "-", "-", false)]
    [InlineData("ssh-rsa", "", "-", "-", false)]
    [InlineData("", "", "-", "-", false)]
    // 3: OpenSSH 7.4, or a server of today that wants SHA-1.
    [InlineData("ssh-rsa,rsa-sha2-512,rsa-sha2-256", "ssh-ed25519,ssh-rsa", "rsa-sha2-512,ssh-rsa", Sha2, false)]
    [InlineData("rsa-sha2-256", "ssh-rsa", "rsa-sha2-512,ssh-rsa", Sha2, false)]
    // 4: no list, and a host key that shows SHA-2.
    [InlineData("ssh-rsa,rsa-sha2-512,rsa-sha2-256", "-", Sha2, Sha2, false)]
    [InlineData("ssh-rsa,rsa-sha2-256", "-", Sha2, Sha2, false)]
    [InlineData("ssh-rsa,rsa-sha2-512-cert-v01@openssh.com", "-", Sha2, Sha2, false)]
    // 5: the host has no RSA key.
    [InlineData("ssh-ed25519", "ssh-ed25519,ssh-rsa", "rsa-sha2-512,ssh-rsa", "rsa-sha2-512", true)]
    // 6: OpenSSH 6.5 to 7.1, and old devices.
    [InlineData("ssh-rsa", "-", "ssh-rsa", "rsa-sha2-512", true)]
    [InlineData("ssh-ed25519,ssh-rsa,ssh-dss", "ssh-rsa", "ssh-rsa", "rsa-sha2-512", true)]
    // 7: the server shows nothing.
    [InlineData("ssh-ed25519", "-", Sha2AndSha1, Sha2, true)]
    [InlineData("", "-", Sha2AndSha1, Sha2, true)]
    public async Task An_RSA_key_is_offered_by_what_the_server_shows_of_its_age(
        string host,
        string announced,
        string legacy,
        string modern,
        bool mightHelp
    )
    {
        // Who takes ssh-rsa for host keys alone, as the configuration line HostKeyAlgorithms +ssh-rsa has it, logs in as before.
        SshAlgorithms forHosts = SshAlgorithms.Modern with
        {
            HostKeys = SshAlgorithms.Legacy.HostKeys,
        };
        (SshAlgorithms Policy, string Offered, bool MightHelp)[] rows =
        [
            (SshAlgorithms.Legacy, legacy, false),
            (SshAlgorithms.Modern, modern, mightHelp),
            (forHosts, modern, mightHelp),
        ];
        foreach ((SshAlgorithms policy, string offered, bool helps) in rows)
        {
            await using ScriptedLogin login = LoginTo(host, policy, announced);

            SshAuthenticationException error = await RefusedAsync(login, new SshPublicKeyAuthentication(LoginKeys.Rsa));

            string[] names = offered == "-" ? [] : offered.Split(',');
            Assert.Equal(["none", .. names.Select(name => $"query rsa {name}")], login.Heard);
            Assert.Equal(
                names.Length == 0 ? SshAuthenticationOutcome.NotTried : SshAuthenticationOutcome.Refused,
                Assert.Single(error.Attempts).Outcome
            );
            Assert.Equal(helps, error.LegacyMightHelp);
        }
    }

    // OpenSSH since 9.6 announces what it takes from users, so a list without RSA is the word of a server that takes no such key.
    [Theory(Timeout = Limit)]
    [InlineData("ssh-ed25519")]
    [InlineData("")]
    public async Task A_server_whose_list_names_no_RSA_is_offered_no_RSA_key(string announced)
    {
        foreach (SshAlgorithms policy in new[] { SshAlgorithms.Legacy, SshAlgorithms.Modern })
        {
            await using ScriptedLogin login = LoginTo("ssh-ed25519", policy, announced);

            SshAuthenticationException error = await RefusedAsync(login, new SshPublicKeyAuthentication(LoginKeys.Rsa));

            Assert.Equal(["none"], login.Heard);
            SshAuthenticationAttempt attempt = Assert.Single(error.Attempts);
            Assert.Equal(SshAuthenticationOutcome.NotTried, attempt.Outcome);
            Assert.Equal(
                $"The server names no algorithm that the policy allows for the key {LoginKeys.Rsa.PublicKey.Fingerprint}.",
                attempt.WhyNotTried
            );
            Assert.False(error.LegacyMightHelp);
        }
    }

    // A yes to SHA-2 shows that the server has it. What it then refuses is not the hash: the account may be locked. The last row
    // has the yes behind a refusal that made the server look old.
    [Theory(Timeout = Limit)]
    [InlineData("ssh-ed25519", "-", "rsa-sha2-512")]
    [InlineData("ssh-ed25519", "ssh-rsa", "rsa-sha2-512")]
    [InlineData("ssh-rsa,rsa-sha2-512", "ssh-rsa", "rsa-sha2-512")]
    [InlineData("ssh-ed25519", "-", "rsa-sha2-256")]
    public async Task A_signature_that_is_refused_after_a_yes_to_SHA2_is_the_end_of_the_key(
        string host,
        string announced,
        string taken
    )
    {
        foreach (SshAlgorithms policy in new[] { SshAlgorithms.Legacy, SshAlgorithms.Modern })
        {
            var logger = new RecordingLogger();
            await using ScriptedLogin login = LoginTo(host, policy, announced, logger);

            SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
                login.RunAsync(
                    [new SshPublicKeyAuthentication(LoginKeys.Rsa)],
                    message =>
                        message is { Method: "publickey", IsFlagged: false } && message.Algorithm == taken
                            ? [PublicKeyOk(message)]
                            : [Failure("publickey")]
                )
            );

            string[] before = taken == "rsa-sha2-256" ? ["query rsa rsa-sha2-512"] : [];
            Assert.Equal(["none", .. before, $"query rsa {taken}", $"sign rsa {taken}"], login.Heard);
            Assert.Equal(SshAuthenticationOutcome.Refused, Assert.Single(error.Attempts).Outcome);
            Assert.False(error.LegacyMightHelp);
            Assert.Empty(Warnings(logger));
        }
    }

    // Some devices hang up at the third refusal. The password behind an unknown key is to have its turn there.
    [Theory(Timeout = Limit)]
    [InlineData("ssh-rsa,rsa-sha2-512", "ssh-rsa", 2)]
    [InlineData("ssh-rsa,rsa-sha2-512", "-", 2)]
    [InlineData("ssh-ed25519", "ssh-rsa", 2)]
    [InlineData("ssh-rsa", "-", 1)]
    public async Task An_unknown_key_leaves_the_password_its_turn(string host, string announced, int tries)
    {
        await using ScriptedLogin login = LoginTo(host, SshAlgorithms.Legacy, announced);
        int refusals = 0;

        string method = await login.RunAsync(
            [new SshPublicKeyAuthentication(LoginKeys.Rsa), new LoginApplication().Password("a")],
            message =>
            {
                switch (message.Method)
                {
                    case "password":
                        return [Success];
                    case "publickey" when ++refusals == 3:
                        HangUp(login);
                        return [];
                    default:
                        return [Failure("publickey", "password")];
                }
            }
        );

        Assert.Equal("password", method);
        Assert.Equal(tries, refusals);
    }

    // A server that shows nothing gets every algorithm of a key, and an sshd hangs up at the sixth refusal, without an answer to it.
    [Fact(Timeout = Limit)]
    public async Task Two_unknown_keys_end_the_login_at_a_server_that_shows_nothing()
    {
        await using ScriptedLogin login = LoginTo("ssh-ed25519", SshAlgorithms.Legacy);
        int refusals = 0;

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPublicKeyAuthentication(LoginKeys.Rsa, LoginKeys.SmallRsa), new LoginApplication().Password("a")],
                message =>
                {
                    if (message.Method == "publickey" && ++refusals == 6)
                    {
                        HangUp(login);
                        return [];
                    }

                    return [Failure("publickey", "password")];
                }
            )
        );

        Assert.Equal(
            [
                "none",
                .. Sha2AndSha1.Split(',').Select(name => $"query rsa {name}"),
                .. Sha2AndSha1.Split(',').Select(name => $"query rsa1024 {name}"),
            ],
            login.Heard
        );
        Assert.Equal(["rsa Refused", "rsa1024 Refused"], Describe(error.Attempts));
        Assert.Contains("ended during the login, at try 6: ", error.Message, StringComparison.Ordinal);
        Assert.False(error.LegacyMightHelp);
    }

    // The two servers that look the same: one that takes SHA-1 alone, and one that takes SHA-2 without saying so.
    [Theory(Timeout = Limit)]
    [InlineData("ssh-rsa,rsa-sha2-512", "ssh-rsa")]
    [InlineData("ssh-ed25519", "ssh-rsa")]
    public async Task SHA1_comes_once_SHA2_was_refused_and_never_where_it_is_taken(string host, string announced)
    {
        foreach (string taken in new[] { "ssh-rsa", "rsa-sha2-512" })
        {
            var logger = new RecordingLogger();
            await using ScriptedLogin login = LoginTo(host, SshAlgorithms.Legacy, announced, logger);

            await login.RunAsync(
                [new SshPublicKeyAuthentication(LoginKeys.Rsa)],
                message => message.Algorithm == taken ? Take(message) : [Failure("publickey")]
            );

            string[] before = taken == "ssh-rsa" ? ["query rsa rsa-sha2-512"] : [];
            Assert.Equal(["none", .. before, $"query rsa {taken}", $"sign rsa {taken}"], login.Heard);
            Assert.Equal(before.Length, Warnings(logger).Length);
        }
    }

    // The algorithms of RSA certificates came later than such a server.
    [Theory(Timeout = Limit)]
    [InlineData("-")]
    [InlineData("ssh-rsa")]
    public async Task A_server_from_before_SHA2_costs_one_try_and_none_for_a_certificate(string announced)
    {
        (SshAlgorithms Policy, string Offered)[] rows =
        [
            (SshAlgorithms.Legacy, "ssh-rsa"),
            (SshAlgorithms.Modern, "rsa-sha2-512"),
        ];
        foreach ((SshAlgorithms policy, string offered) in rows)
        {
            await using ScriptedLogin login = LoginTo("ssh-ed25519,ssh-rsa", policy, announced);

            SshAuthenticationException error = await RefusedAsync(login, WithCertificate());

            Assert.Equal(["none", $"query rsa {offered}"], login.Heard);
            Assert.Equal(["rsa NotTried", "rsa Refused"], Describe(error.Attempts));
            Assert.Equal(
                "The server shows RSA with SHA-1 alone, and no such server takes "
                    + $"the certificate over the key {LoginKeys.Rsa.PublicKey.Fingerprint}.",
                error.Attempts[0].WhyNotTried
            );
        }
    }

    // To a server without the SHA-2 names each of them is a failure, and it hangs up after a few, with a word or without one. A
    // refusal counts as soon as it came: whoever took the end for a passing fault would try again, against the account.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_server_that_hangs_up_between_two_algorithms_may_be_an_old_one_too(bool isTransient)
    {
        await using ScriptedLogin login = LoginTo("ssh-ed25519", SshAlgorithms.Modern);
        Task<string> running = login.Start([new SshPublicKeyAuthentication(LoginKeys.Rsa)]);
        await login.GreetAsync("publickey");
        await login.ReceiveAsync();
        login.Send(Failure("publickey"));
        await login.ReceiveAsync();
        login.Link.End(new RemoteConnectionException("Too many authentication failures.", isTransient));

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() => login.EndAsync(running));

        Assert.Equal(["none", "query rsa rsa-sha2-512", "query rsa rsa-sha2-256"], login.Heard);
        Assert.Equal(["rsa Refused"], Describe(error.Attempts));
        Assert.False(error.IsTransient);
        Assert.True(error.LegacyMightHelp);
    }

    // The profile does not help there. The system is asked last, because the first time it makes a key to find out.
    [Theory(Timeout = Limit)]
    [InlineData("ssh-ed25519", "-", true)]
    [InlineData("ssh-ed25519", "ssh-rsa", true)]
    [InlineData("ssh-rsa", "-", true)]
    [InlineData("ssh-rsa,rsa-sha2-512", "-", false)]
    public async Task On_a_system_without_SHA1_no_login_is_sent_to_legacy(string host, string announced, bool isAsked)
    {
        int asked = 0;
        await using ScriptedLogin login = LoginTo(
            host,
            SshAlgorithms.Modern,
            announced,
            systemSigns: () =>
            {
                asked++;
                return false;
            }
        );

        SshAuthenticationException error = await RefusedAsync(login, new SshPublicKeyAuthentication(LoginKeys.Rsa));

        Assert.False(error.LegacyMightHelp);
        Assert.Equal(isAsked ? 1 : 0, asked);
    }

    [Theory(Timeout = Limit)]
    [InlineData("a loaded key")]
    [InlineData("a key file")]
    [InlineData("a key of the agent")]
    public async Task A_key_that_is_too_short_for_the_policy_is_named_with_both_sizes(string has)
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-login-");
        try
        {
            string path = Path.Combine(folder.FullName, "id");
            await File.WriteAllTextAsync(path, OpenSshKeyFileTests.Rsa1024, TestContext.Current.CancellationToken);
            SshAuthenticationMethod method = has switch
            {
                "a loaded key" => new SshPublicKeyAuthentication(LoginKeys.SmallRsa),
                "a key file" => new SshPublicKeyAuthentication([path]),
                _ => new SshAgentAuthentication(new SigningAgent(LoginKeys.SmallRsa).Connector),
            };
            string fingerprint = (
                has == "a key file" ? SshPublicKey.Parse(OpenSshKeyFileTests.Rsa1024Public) : LoginKeys.SmallRsa.PublicKey
            ).Fingerprint;
            await using ScriptedLogin login = LoginTo("ssh-ed25519", SshAlgorithms.Modern);

            SshAuthenticationException error = await RefusedAsync(login, method);

            Assert.Equal(["none"], login.Heard);
            SshAuthenticationAttempt attempt = Assert.Single(error.Attempts);
            Assert.Equal(SshAuthenticationOutcome.NotTried, attempt.Outcome);

            // One attempt stands for an agent that has no other key.
            bool isAgent = has == "a key of the agent";
            Assert.Equal(isAgent ? null : fingerprint, attempt.KeyFingerprint);
            Assert.Equal(
                (isAgent ? "The SSH agent holds no key that may be used. " : "")
                    + $"The algorithm policy does not allow the key {fingerprint}: it has 1024 bits, and an RSA key needs 2048.",
                attempt.WhyNotTried
            );
            Assert.False(error.LegacyMightHelp);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact(Timeout = Limit)]
    public async Task Only_a_refused_RSA_key_makes_a_server_look_old()
    {
        // The server has judged neither the short key nor the RSA key behind the certificate, which no list allows.
        var certificatesAlone = new SshAlgorithms
        {
            UserKeys = [SshSignatureAlgorithm.Ed25519],
            UserCertificates = [SshSignatureAlgorithm.RsaSha512],
        };
        (string Name, SshAlgorithms Policy, SshAuthenticationMethod Method, string[] Heard)[] rows =
        [
            ("a short key", SshAlgorithms.Modern, new SshPublicKeyAuthentication(LoginKeys.SmallRsa), ["none"]),
            (
                "another type of key",
                SshAlgorithms.Modern,
                new SshPublicKeyAuthentication(LoginKeys.Ed25519),
                ["none", "query ed25519 ssh-ed25519"]
            ),
            ("a certificate", certificatesAlone, WithCertificate(), ["none", CertificateQuery]),
        ];
        foreach ((string name, SshAlgorithms policy, SshAuthenticationMethod method, string[] heard) in rows)
        {
            await using ScriptedLogin login = LoginTo("ssh-ed25519", policy);

            SshAuthenticationException error = await RefusedAsync(login, method);

            Assert.Equal(heard, login.Heard);
            Assert.False(error.LegacyMightHelp, name);
        }
    }

    // The server took the key with the second hash and wants something that this login does not have.
    [Fact(Timeout = Limit)]
    public async Task An_RSA_key_that_was_taken_in_the_end_makes_no_server_look_old()
    {
        await using ScriptedLogin login = LoginTo("ssh-ed25519", SshAlgorithms.Modern);

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPublicKeyAuthentication(LoginKeys.Rsa)],
                message =>
                    message switch
                    {
                        { Method: "publickey", Algorithm: "rsa-sha2-512" } => [Failure("publickey")],
                        { Method: "publickey", IsFlagged: false } => [PublicKeyOk(message)],
                        { Method: "publickey" } => [Partial("password")],
                        _ => [Failure("publickey")],
                    }
            )
        );

        Assert.Equal(SshAuthenticationOutcome.PartiallyAccepted, Assert.Single(error.Attempts).Outcome);
        Assert.False(error.LegacyMightHelp);
    }

    // RFC 4252 section 7, with the name of RFC 4253 section 6.6 in the request and in the signature.
    [Fact(Timeout = Limit)]
    public async Task A_key_signs_with_SHA1_and_the_log_warns_of_it_as_the_request_leaves()
    {
        var logger = new RecordingLogger();
        string[] atQuery = ["not asked"];
        string[] atSignature = [];
        await using ScriptedLogin login = LoginTo("ssh-rsa", SshAlgorithms.Legacy, logger: logger);

        string method = await login.RunAsync(
            [new SshPublicKeyAuthentication(LoginKeys.Rsa)],
            message =>
            {
                if (message is { Method: "publickey", IsFlagged: false })
                {
                    atQuery = Warnings(logger);
                }
                else if (message.Method == "publickey")
                {
                    atSignature = Warnings(logger);
                }

                return Take(message);
            }
        );

        Assert.Equal("publickey", method);
        Assert.Equal(["none", "query rsa ssh-rsa", "sign rsa ssh-rsa"], login.Heard);
        SshPublicKey key = LoginKeys.Rsa.PublicKey;
        Assert.Equal(Request(isSigned: false, "ssh-rsa", key), login.Messages[2].Payload);
        byte[] request = Request(isSigned: true, "ssh-rsa", key);
        Assert.Equal(request, login.Messages[3].SignedPart);
        byte[] signed = [.. Field(login.Link.SessionId.Span), .. request];
        Assert.True(key.Verify(SshSignatureAlgorithm.RsaSha1, signed, login.Messages[3].Signature));

        Assert.Empty(atQuery);
        string warning = Assert.Single(atSignature);
        Assert.Contains(key.Fingerprint, warning, StringComparison.Ordinal);
        Assert.Contains("ssh-rsa", warning, StringComparison.Ordinal);
        Assert.Equal(atSignature, Warnings(logger));
    }

    // One warning says both, for the size of a user's key stands nowhere else.
    [Theory(Timeout = Limit)]
    [InlineData("rsa", "")]
    [InlineData("rsa1024", ", and has 1024 bits, where an RSA key should have 2048")]
    public async Task The_warning_of_SHA1_has_the_size_of_a_short_key(string name, string size)
    {
        SshPrivateKey key = name == "rsa" ? LoginKeys.Rsa : LoginKeys.SmallRsa;
        var logger = new RecordingLogger();
        await using ScriptedLogin login = LoginTo("ssh-rsa", SshAlgorithms.Legacy, logger: logger);

        await login.RunAsync([new SshPublicKeyAuthentication(key)], Take);

        Assert.EndsWith(
            $"the key {key.PublicKey.Fingerprint} signs with ssh-rsa, which is RSA with the broken hash SHA-1{size}.",
            Assert.Single(Warnings(logger)),
            StringComparison.Ordinal
        );
    }

    // A signature that this system does not make costs no try: some devices hang up at the third. A system that signs is the
    // control.
    [Theory(Timeout = Limit)]
    [InlineData("ssh-rsa", false, "")]
    [InlineData("", false, "rsa-sha2-512,rsa-sha2-256")]
    [InlineData("ssh-rsa", true, "ssh-rsa")]
    [InlineData("", true, "rsa-sha2-512,rsa-sha2-256,ssh-rsa")]
    public async Task A_loaded_key_is_not_offered_with_what_this_system_cannot_sign(string host, bool systemSigns, string asked)
    {
        await using ScriptedLogin login = LoginTo(host, SshAlgorithms.Legacy, systemSigns: () => systemSigns);

        SshAuthenticationException error = await RefusedAsync(login, new SshPublicKeyAuthentication(LoginKeys.Rsa));

        Assert.Equal(["none", .. Names(asked).Select(name => $"query rsa {name}")], login.Heard);
        SshAuthenticationAttempt attempt = Assert.Single(error.Attempts);
        if (systemSigns)
        {
            Assert.Equal(SshAuthenticationOutcome.Refused, attempt.Outcome);
        }
        else
        {
            Assert.Equal(SshAuthenticationOutcome.NotTried, attempt.Outcome);
            Assert.Contains("cryptographic policy of this system", attempt.WhyNotTried, StringComparison.Ordinal);
        }
    }

    // It leaves in the refused login too. One that the server takes with SHA-2 is no reason to warn.
    [Theory(Timeout = Limit)]
    [InlineData("-", "ssh-rsa", 1)]
    [InlineData("rsa-sha2-256,ssh-rsa", "rsa-sha2-256", 0)]
    public async Task A_refused_signature_was_warned_of_when_it_was_made_with_SHA1(
        string announced,
        string algorithm,
        int warnings
    )
    {
        var logger = new RecordingLogger();
        await using ScriptedLogin login = LoginTo("ssh-rsa", SshAlgorithms.Legacy, announced, logger);

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPublicKeyAuthentication(LoginKeys.Rsa)],
                message => message is { Method: "publickey", IsFlagged: false } ? [PublicKeyOk(message)] : [Failure("publickey")]
            )
        );

        Assert.Equal(["none", $"query rsa {algorithm}", $"sign rsa {algorithm}"], login.Heard);
        Assert.Equal(warnings, Warnings(logger).Length);
        Assert.False(error.LegacyMightHelp);
    }

    // RFC 9987 has a flag for each hash of SHA-2, and none for SHA-1.
    [Fact(Timeout = Limit)]
    public async Task An_agent_signs_with_SHA1_when_no_flag_asks_for_more()
    {
        SshPrivateKey key = LoginKeys.Rsa;
        List<uint> flags = [];
        var logger = new RecordingLogger();
        await using ScriptedLogin login = LoginTo("ssh-rsa", SshAlgorithms.Legacy, logger: logger);

        await login.RunAsync([new SshAgentAuthentication(new StubConnector(new AgentStream(Answer)))], Take);

        Assert.Equal(["none", "query rsa ssh-rsa", "sign rsa ssh-rsa"], login.Heard);
        Assert.Equal(0u, Assert.Single(flags));
        byte[] signed = [.. Field(login.Link.SessionId.Span), .. Request(isSigned: true, "ssh-rsa", key.PublicKey)];
        Assert.True(key.PublicKey.Verify(SshSignatureAlgorithm.RsaSha1, signed, login.Messages[3].Signature));
        Assert.Single(Warnings(logger));

        // The list of its keys, for request 11, or a signature, for request 13: the key's blob, the data and the flags.
        byte[] Answer(byte[] request)
        {
            if (request[0] == 11)
            {
                return SigningAgent.ListOf([key.PublicKey.Blob.ToArray()]);
            }

            Assert.Equal(13, (int)request[0]);
            flags.Add(BinaryPrimitives.ReadUInt32BigEndian(request.AsSpan(request.Length - 4)));
            int data = 1 + 4 + key.PublicKey.Blob.Length + 4;
            return [14, .. Field(key.Sign(SshSignatureAlgorithm.RsaSha1, request.AsSpan(data..^4)))];
        }
    }

    // The certificate and the other files beside it are not there: the public half says which key the file holds. A system that
    // signs is the control: there the passphrase is asked for, and the file logs in. The first server shows that it is old, and
    // the second shows nothing, so that SHA-2 has its tries before.
    [Theory(Timeout = Limit)]
    [InlineData("ssh-rsa", false, "")]
    [InlineData("ssh-ed25519", false, "rsa-sha2-512,rsa-sha2-256")]
    [InlineData("ssh-rsa", true, "")]
    [InlineData("ssh-ed25519", true, "rsa-sha2-512,rsa-sha2-256")]
    public async Task Nobody_is_asked_for_the_passphrase_of_a_file_that_this_system_cannot_sign_with(
        string host,
        bool systemSigns,
        string refused
    )
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-login-");
        try
        {
            string path = Path.Combine(folder.FullName, "id");
            await File.WriteAllTextAsync(path, PemKeyFileTests.RsaPkcs1Locked, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(path + ".pub", OpenSshKeyFileTests.Rsa1024Public, TestContext.Current.CancellationToken);
            var application = new LoginApplication();
            var logger = new RecordingLogger();
            await using ScriptedLogin login = LoginTo(host, SshAlgorithms.Legacy, logger: logger, systemSigns: () => systemSigns);

            await login.RunAsync(
                [
                    new SshPublicKeyAuthentication([path], application.Passphrase(OpenSshKeyFileTests.Passphrase)),
                    new SshPublicKeyAuthentication(LoginKeys.Ed25519),
                ],
                TakeSha1Alone
            );

            // The key of the file has no name among the keys of these tests, so its type stands there.
            string[] behind = systemSigns
                ? ["query ssh-rsa ssh-rsa", "sign ssh-rsa ssh-rsa"]
                : ["query ed25519 ssh-ed25519", "sign ed25519 ssh-ed25519"];
            Assert.Equal(["none", .. Names(refused).Select(name => $"query ssh-rsa {name}"), .. behind], login.Heard);
            Assert.Equal(systemSigns ? 1 : 0, application.Given);
            Assert.Equal(systemSigns ? 1 : 0, Warnings(logger).Length);
            Assert.NotNull(login.Attempts);
            Assert.Equal(systemSigns ? 1 : 2, login.Attempts.Count);
            SshAuthenticationAttempt ofFile = login.Attempts[0];
            Assert.Equal(SshPublicKey.Parse(OpenSshKeyFileTests.Rsa1024Public).Fingerprint, ofFile.KeyFingerprint);
            if (!systemSigns)
            {
                Assert.Equal(SshAuthenticationOutcome.NotTried, ofFile.Outcome);
                Assert.Contains("cryptographic policy of this system", ofFile.WhyNotTried, StringComparison.Ordinal);
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // An agent gives no reason. Without a flag for SHA-2 it may be the system that lets it sign with SHA-1 for nobody, so its no
    // is not its user's, and whoever else has the key is asked. What the server has refused by then is not said to it again.
    [Theory(Timeout = Limit)]
    [InlineData("the file of the key")]
    [InlineData("another agent")]
    public async Task An_agent_that_does_not_sign_with_SHA1_leaves_the_key_to_the_next_that_has_it(string next)
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("darkraise-login-");
        try
        {
            string path = Path.Combine(folder.FullName, "id");
            await File.WriteAllTextAsync(path, PeerKeys.RsaUserFile, TestContext.Current.CancellationToken);
            var unable = new SigningAgent(LoginKeys.Rsa) { InsteadOfSigning = _ => [5] };
            await using ScriptedLogin login = LoginTo("ssh-ed25519", SshAlgorithms.Legacy);

            await login.RunAsync(
                [
                    new SshAgentAuthentication(unable.Connector),
                    next == "another agent"
                        ? new SshAgentAuthentication(new SigningAgent(LoginKeys.Rsa).Connector)
                        : new SshPublicKeyAuthentication([path]),
                ],
                TakeSha1Alone
            );

            Assert.Equal(
                [
                    "none",
                    "query rsa rsa-sha2-512",
                    "query rsa rsa-sha2-256",
                    "query rsa ssh-rsa",
                    "query rsa ssh-rsa",
                    "sign rsa ssh-rsa",
                ],
                login.Heard
            );
            Assert.NotNull(login.Attempts);
            Assert.Equal(["rsa NotSigned", "rsa Accepted"], Describe(login.Attempts));
            Assert.Equal("The SSH agent refused the request.", login.Attempts[0].WhyNotTried);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // What a server refuses as the first step it may take as the second, by any name.
    [Fact(Timeout = Limit)]
    public async Task Each_step_of_a_login_starts_with_every_name_of_the_key()
    {
        var unable = new SigningAgent(LoginKeys.Rsa) { InsteadOfSigning = _ => [5] };
        await using ScriptedLogin login = LoginTo("ssh-ed25519", SshAlgorithms.Legacy);

        bool isSecond = false;
        await login.RunAsync(
            [new SshAgentAuthentication(unable.Connector), new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.Rsa)],
            message =>
            {
                if (message is { Method: "publickey", IsFlagged: true } && !isSecond)
                {
                    isSecond = true;
                    return [Partial("publickey")];
                }

                return isSecond ? Take(message) : TakeSha1Alone(message);
            }
        );

        Assert.Equal(
            [
                "none",
                .. Names(Sha2AndSha1).Select(name => $"query rsa {name}"),
                "query ed25519 ssh-ed25519",
                "sign ed25519 ssh-ed25519",
                "query rsa rsa-sha2-512",
                "query rsa rsa-sha2-512",
                "sign rsa rsa-sha2-512",
            ],
            login.Heard
        );
    }

    // Old agents know no flags and sign with SHA-1 whatever they are asked for. Nothing of it leaves, so there is nothing to warn
    // of either.
    [Theory(Timeout = Limit)]
    [InlineData("rsa-sha2-512", SshSignatureAlgorithm.RsaSha1, "ssh-rsa")]
    [InlineData("ssh-rsa", SshSignatureAlgorithm.RsaSha512, "rsa-sha2-512")]
    public async Task An_agent_that_signs_with_another_algorithm_leaves_the_next_key_its_turn(
        string asked,
        SshSignatureAlgorithm answer,
        string answered
    )
    {
        var agent = new SigningAgent(LoginKeys.Rsa, LoginKeys.Ed25519)
        {
            InsteadOfSigning = name => name == "rsa" ? [14, .. Field(LoginKeys.Rsa.Sign(answer, "any data"u8.ToArray()))] : null,
        };
        var logger = new RecordingLogger();
        await using ScriptedLogin login = LoginTo("ssh-rsa", SshAlgorithms.Legacy, asked, logger);

        await login.RunAsync([new SshAgentAuthentication(agent.Connector)], Take);

        Assert.Equal(["none", $"query rsa {asked}", "query ed25519 ssh-ed25519", "sign ed25519 ssh-ed25519"], login.Heard);
        Assert.NotNull(login.Attempts);
        Assert.Equal(["rsa NotTried", "ed25519 Accepted"], Describe(login.Attempts));
        Assert.Equal($"The SSH agent signed with '{answered}' and not with '{asked}'.", login.Attempts[0].WhyNotTried);
        Assert.Empty(Warnings(logger));
    }

    [Fact(Timeout = Limit)]
    public async Task Of_two_keys_in_an_agent_the_one_that_signs_with_SHA1_is_warned_of()
    {
        var logger = new RecordingLogger();
        await using ScriptedLogin login = LoginTo("ssh-rsa", SshAlgorithms.Legacy, logger: logger);

        await login.RunAsync(
            [new SshAgentAuthentication(new SigningAgent(LoginKeys.SmallRsa, LoginKeys.Rsa).Connector)],
            message =>
                message.Method == "publickey" && LoginKeys.NameOf(message.Blob) == "rsa1024"
                    ? [Failure("publickey")]
                    : Take(message)
        );

        Assert.Equal(["none", "query rsa1024 ssh-rsa", "query rsa ssh-rsa", "sign rsa ssh-rsa"], login.Heard);
        Assert.Contains(LoginKeys.Rsa.PublicKey.Fingerprint, Assert.Single(Warnings(logger)), StringComparison.Ordinal);
    }

    // The login tells the connection of what the server accepted, also as one step of several, and of nothing else that was
    // signed.
    [Theory(Timeout = Limit)]
    [InlineData("ssh-rsa", "rsa", true, true, false)]
    [InlineData("ssh-rsa", "rsa", false, false, false)]
    [InlineData("rsa-sha2-512", "rsa", true, false, false)]
    [InlineData("rsa-sha2-512", "rsa1024", true, false, true)]
    [InlineData("rsa-sha2-512", "rsa1024", false, false, false)]
    [InlineData("ssh-rsa", "rsa1024", true, true, true)]
    public async Task What_a_step_of_the_login_was_signed_with_is_known_behind_it(
        string algorithm,
        string key,
        bool isAccepted,
        bool usedSha1,
        bool usedShortKey
    )
    {
        var logger = new RecordingLogger();
        await using ScriptedLogin login = LoginTo("ssh-rsa", SshAlgorithms.Legacy, algorithm, logger);
        SshPrivateKey signer = key == "rsa" ? LoginKeys.Rsa : LoginKeys.SmallRsa;

        string method = await login.RunAsync(
            [new SshPublicKeyAuthentication(signer), new LoginApplication().Password("a")],
            message =>
                message switch
                {
                    { Method: "password" } => [Success],
                    { Method: "publickey", IsFlagged: false } => [PublicKeyOk(message)],
                    { Method: "publickey" } when isAccepted => [Partial("password")],
                    _ => [Failure("publickey", "password")],
                }
        );

        Assert.Equal("password", method);
        Assert.Equal(["none", $"query {key} {algorithm}", $"sign {key} {algorithm}", "password a"], login.Heard);
        Assert.NotNull(login.Result);
        Assert.Equal(usedSha1, login.Result.UsedSha1);
        Assert.Equal(usedShortKey, login.Result.UsedShortKey);

        // Each signature that left is one warning, whatever became of it.
        Assert.Equal(algorithm == "ssh-rsa" || key == "rsa1024" ? 1 : 0, Warnings(logger).Length);
    }

    // The next key may do, as with a file that does not open.
    [Fact(Timeout = Limit)]
    public async Task A_key_is_passed_over_on_a_system_that_lets_nobody_sign_with_SHA1()
    {
        var logger = new RecordingLogger();
        using SshPrivateKey refused = SshPrivateKey.FromMaterial(new RefusingKey(LoginKeys.Rsa.PublicKey), "");
        await using ScriptedLogin login = LoginTo("ssh-rsa", SshAlgorithms.Legacy, logger: logger);

        await login.RunAsync([new SshPublicKeyAuthentication(refused, LoginKeys.Ed25519)], Take);

        Assert.Equal(["none", "query rsa ssh-rsa", "query ed25519 ssh-ed25519", "sign ed25519 ssh-ed25519"], login.Heard);
        Assert.NotNull(login.Attempts);
        Assert.Equal(
            [SshAuthenticationOutcome.NotTried, SshAuthenticationOutcome.Accepted],
            login.Attempts.Select(attempt => attempt.Outcome)
        );
        SshAuthenticationAttempt passedOver = login.Attempts[0];
        Assert.Equal(refused.PublicKey.Fingerprint, passedOver.KeyFingerprint);
        Assert.Contains("cryptographic policy of this system", passedOver.WhyNotTried, StringComparison.Ordinal);
        Assert.Empty(Warnings(logger));
    }

    [Theory(Timeout = Limit)]
    [InlineData(1024, true)]
    [InlineData(2048, false)]
    public async Task A_key_of_1024_bits_logs_in_unless_the_policy_is_stricter(int least, bool isOffered)
    {
        Assert.Equal(1024, SshAlgorithms.Legacy.MinimumRsaKeySize);
        await using ScriptedLogin login = LoginTo("ssh-rsa", SshAlgorithms.Legacy with { MinimumRsaKeySize = least });

        SshAuthenticationException error = await RefusedAsync(login, new SshPublicKeyAuthentication(LoginKeys.SmallRsa));

        string[] expected = isOffered ? ["none", "query rsa1024 ssh-rsa"] : ["none"];
        Assert.Equal(expected, login.Heard);
        Assert.False(error.LegacyMightHelp);
    }

    // An RSA certificate is offered with SHA-2 or not at all, also where the policy names SHA-1 for certificates.
    [Fact(Timeout = Limit)]
    public async Task No_certificate_is_shown_with_SHA1()
    {
        string[] keyAlone = [.. Sha2AndSha1.Split(',').Select(name => $"query rsa {name}")];
        (SshAlgorithms Policy, string[] Heard)[] rows =
        [
            (SshAlgorithms.Legacy, ["none", CertificateQuery, .. keyAlone]),
            (SshAlgorithms.Legacy with { UserCertificates = [SshSignatureAlgorithm.RsaSha1] }, ["none", .. keyAlone]),
        ];
        foreach ((SshAlgorithms policy, string[] heard) in rows)
        {
            await using ScriptedLogin login = LoginTo("ssh-ed25519", policy);

            await RefusedAsync(login, WithCertificate());

            Assert.Equal(heard, login.Heard);
        }
    }

    // RSA with this padding signs without a random number, so every byte is known. The servers are those that do not show RSA with
    // SHA-1 alone, whose one try the table above has.
    [Fact(Timeout = Limit)]
    public async Task With_the_default_policy_a_login_says_the_same_to_every_server_that_may_have_SHA2()
    {
        SshPrivateKey key = LoginKeys.Rsa;
        foreach (string host in new[] { "", "ssh-ed25519", "ssh-rsa,rsa-sha2-512,rsa-sha2-256" })
        {
            var logger = new RecordingLogger();
            await using ScriptedLogin login = LoginTo(host, SshAlgorithms.Modern, logger: logger);

            await login.RunAsync(
                [new SshPublicKeyAuthentication(key)],
                message => message is { Method: "publickey", Algorithm: "rsa-sha2-512" } ? [Failure("publickey")] : Take(message)
            );

            byte[] request = Request(isSigned: true, "rsa-sha2-256", key.PublicKey);
            byte[] signature = key.Sign(SshSignatureAlgorithm.RsaSha256, [.. Field(login.Link.SessionId.Span), .. request]);
            byte[][] expected =
            [
                [5, .. Field("ssh-userauth")],
                [50, .. Field("user"), .. Field("ssh-connection"), .. Field("none")],
                Request(isSigned: false, "rsa-sha2-512", key.PublicKey),
                Request(isSigned: false, "rsa-sha2-256", key.PublicKey),
                [.. request, .. Field(signature)],
            ];
            Assert.Equal(
                expected.Select(payload => Convert.ToHexString(payload)),
                login.Messages.Select(message => Convert.ToHexString(message.Payload))
            );
            Assert.Empty(Warnings(logger));
        }
    }

    // A login at a server with these host key algorithms, separated by commas, and with this server-sig-algs, or `-` for none.
    // The system makes signatures with SHA-1 when the test does not say otherwise.
    private static ScriptedLogin LoginTo(
        string host,
        SshAlgorithms policy,
        string announced = "-",
        ISimpleLogger? logger = null,
        Func<bool>? systemSigns = null
    )
    {
        var login = new ScriptedLogin(policy, logger: logger) { SystemSignsSha1 = systemSigns ?? (static () => true) };
        login.Link.HostKeyAlgorithms = Names(host);
        login.Link.Extensions = new SshServerExtensions { SignatureAlgorithms = announced == "-" ? null : Names(announced) };
        return login;
    }

    // The server closes the connection without a word.
    private static void HangUp(ScriptedLogin login) =>
        login.Link.End(new RemoteConnectionException("The server closed the connection.", isTransient: true));

    private static IEnumerable<string> Describe(IEnumerable<SshAuthenticationAttempt> attempts) =>
        attempts.Select(attempt => $"{LoginKeys.NameOf(attempt.KeyFingerprint)} {attempt.Outcome}");

    private static string[] Names(string list) => list.Split(',', StringSplitOptions.RemoveEmptyEntries);

    // The server refuses all that comes.
    private static Task<SshAuthenticationException> RefusedAsync(ScriptedLogin login, SshAuthenticationMethod method) =>
        Assert.ThrowsAsync<SshAuthenticationException>(() => login.RunAsync([method], _ => [Failure("publickey")]));

    // The server takes every key, and the signature.
    private static byte[][] Take(LoginMessage message) =>
        message switch
        {
            { Method: "publickey", IsFlagged: false } => [PublicKeyOk(message)],
            { Method: "publickey" } => [Success],
            _ => [Failure("publickey")],
        };

    // The server takes no RSA key with SHA-2.
    private static byte[][] TakeSha1Alone(LoginMessage message) =>
        message.Algorithm is "rsa-sha2-512" or "rsa-sha2-256" ? [Failure("publickey")] : Take(message);

    private static SshPublicKeyAuthentication WithCertificate() =>
        new(LoginKeys.Rsa)
        {
            Certificates = [new CertificateBuilder(LoginKeys.Rsa.PublicKey, PeerKeys.OtherEd25519Host).Certificate()],
        };

    // A request of the method publickey, without the signature that stands behind a signed one.
    private static byte[] Request(bool isSigned, string algorithm, SshPublicKey key) =>
        [
            50,
            .. Field("user"),
            .. Field("ssh-connection"),
            .. Field("publickey"),
            isSigned ? (byte)1 : (byte)0,
            .. Field(algorithm),
            .. Field(key.Blob.Span),
        ];

    private static string[] Warnings(RecordingLogger logger) =>
        [.. logger.Lines.Where(line => line.StartsWith("Warning: ", StringComparison.Ordinal))];

    // The private half of a key on a system whose policy refuses SHA-1.
    private sealed class RefusingKey(SshPublicKey publicKey) : SshPrivateKeyMaterial(publicKey)
    {
        private readonly RefusingRsa _key = new();

        public override void Sign(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, WireBuffer blob)
        {
            Assert.Equal(SshSignatureAlgorithm.RsaSha1, algorithm);
            blob.WriteString(RsaSha1Signatures.Sign(_key, data, static () => false));
        }

        public override void Dispose() => _key.Dispose();
    }
}
