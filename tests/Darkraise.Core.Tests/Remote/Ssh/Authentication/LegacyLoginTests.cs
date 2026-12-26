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

    // The host key algorithms of the KEXINIT and server-sig-algs (`-`: not announced). Behind them stands what an RSA key is
    // offered with while the server refuses each: by the policy for old servers, and by the default one; and whether the failure
    // of the latter says that the former might help. The first row is OpenSSH 7.4.
    [Theory(Timeout = Limit)]
    [InlineData("ssh-rsa,rsa-sha2-512,rsa-sha2-256", "ssh-ed25519,ssh-rsa", Sha2AndSha1, Sha2, false)]
    [InlineData("ssh-rsa,rsa-sha2-512,rsa-sha2-256", "rsa-sha2-256,ssh-rsa", "rsa-sha2-256", "rsa-sha2-256", false)]
    [InlineData("ssh-ed25519", "-", Sha2AndSha1, Sha2, true)]
    [InlineData("ssh-rsa", "-", "ssh-rsa", Sha2, true)]
    [InlineData("ssh-rsa,ssh-dss", "ssh-rsa", "ssh-rsa", Sha2, true)]
    [InlineData("ssh-rsa", "", "ssh-rsa", Sha2, true)]
    [InlineData("ssh-rsa", "ssh-rsa,rsa-sha2-512", "rsa-sha2-512", "rsa-sha2-512", false)]
    [InlineData("ssh-rsa,rsa-sha2-256", "-", Sha2AndSha1, Sha2, false)]
    [InlineData("ssh-rsa,rsa-sha2-512-cert-v01@openssh.com", "-", Sha2AndSha1, Sha2, false)]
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

            Assert.Equal(["none", .. offered.Split(',').Select(name => $"query rsa {name}")], login.Heard);
            Assert.Equal(SshAuthenticationOutcome.Refused, Assert.Single(error.Attempts).Outcome);
            Assert.Equal(helps, error.LegacyMightHelp);
        }
    }

    // To a server without the SHA-2 names each of them is a failure, and it hangs up after a few.
    [Fact(Timeout = Limit)]
    public async Task A_server_that_hangs_up_between_two_algorithms_may_be_an_old_one_too()
    {
        await using ScriptedLogin login = LoginTo("ssh-rsa", SshAlgorithms.Modern);
        Task<string> running = login.Start([new SshPublicKeyAuthentication(LoginKeys.Rsa)]);
        await login.GreetAsync("publickey");
        await login.ReceiveAsync();
        login.Send(Failure("publickey"));
        await login.ReceiveAsync();
        login.Link.End(new RemoteConnectionException("Too many authentication failures.", isTransient: false));

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() => login.EndAsync(running));

        Assert.Equal(["none", "query rsa rsa-sha2-512", "query rsa rsa-sha2-256"], login.Heard);
        Assert.True(error.LegacyMightHelp);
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
            await using ScriptedLogin login = LoginTo("ssh-rsa", policy);

            SshAuthenticationException error = await RefusedAsync(login, method);

            Assert.Equal(heard, login.Heard);
            Assert.False(error.LegacyMightHelp, name);
        }
    }

    // The server took the key with the second hash and wants something that this login does not have.
    [Fact(Timeout = Limit)]
    public async Task An_RSA_key_that_was_taken_in_the_end_makes_no_server_look_old()
    {
        await using ScriptedLogin login = LoginTo("ssh-rsa", SshAlgorithms.Modern);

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
        (SshAlgorithms Policy, string[] Heard)[] rows =
        [
            (SshAlgorithms.Legacy, ["none", CertificateQuery, "query rsa ssh-rsa"]),
            (SshAlgorithms.Legacy with { UserCertificates = [SshSignatureAlgorithm.RsaSha1] }, ["none", "query rsa ssh-rsa"]),
        ];
        foreach ((SshAlgorithms policy, string[] heard) in rows)
        {
            await using ScriptedLogin login = LoginTo("ssh-rsa", policy);

            await RefusedAsync(login, WithCertificate());

            Assert.Equal(heard, login.Heard);
        }
    }

    // RSA with this padding signs without a random number, so every byte is known.
    [Fact(Timeout = Limit)]
    public async Task With_the_default_policy_a_login_says_the_same_to_every_server()
    {
        SshPrivateKey key = LoginKeys.Rsa;
        foreach (string host in new[] { "", "ssh-ed25519", "ssh-rsa", "ssh-rsa,rsa-sha2-512,rsa-sha2-256" })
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
    private static ScriptedLogin LoginTo(string host, SshAlgorithms policy, string announced = "-", ISimpleLogger? logger = null)
    {
        var login = new ScriptedLogin(policy, logger: logger);
        login.Link.HostKeyAlgorithms = Names(host);
        login.Link.Extensions = new SshServerExtensions { SignatureAlgorithms = announced == "-" ? null : Names(announced) };
        return login;
    }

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
