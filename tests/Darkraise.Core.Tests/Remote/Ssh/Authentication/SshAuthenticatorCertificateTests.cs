using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using Darkraise.Tests.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The public key method with certificates over keys that the application has loaded (OpenSSH's PROTOCOL.certkeys), and logins
// that name the host's key (section 3.1 of OpenSSH's PROTOCOL). A certificate over the key `ed25519` goes by the name
// `ed25519-cert`.
public sealed class SshAuthenticatorCertificateTests
{
    private const int Limit = 60_000;
    private const string Ed25519Certificate = "ssh-ed25519-cert-v01@openssh.com";
    private const string HostBound = "publickey-hostbound-v00@openssh.com";

    // The most that a message of a login holds (RFC 4253 section 6.1).
    private const int LongestMessage = 32_768;

    // The time on a new ManualClock, in seconds since 1970: 2026-10-16.
    private const ulong Now = 1_792_108_800;

    private static readonly Dictionary<string, SshPrivateKey> Keys = new()
    {
        ["ed25519"] = LoginKeys.Ed25519,
        ["p256"] = LoginKeys.P256,
        ["rsa"] = LoginKeys.Rsa,
        ["sk-ed25519"] = LoginKeys.SkEd25519,
        ["sk-p256"] = LoginKeys.SkP256,
    };

    // The name in the request is the certificate's, and the one in the signature is that of the plain algorithm.
    [Theory(Timeout = Limit)]
    [InlineData("ed25519", Ed25519Certificate, SshSignatureAlgorithm.Ed25519)]
    [InlineData("p256", "ecdsa-sha2-nistp256-cert-v01@openssh.com", SshSignatureAlgorithm.EcdsaNistP256)]
    [InlineData("rsa", "rsa-sha2-512-cert-v01@openssh.com", SshSignatureAlgorithm.RsaSha512)]
    [InlineData("sk-ed25519", "sk-ssh-ed25519-cert-v01@openssh.com", SshSignatureAlgorithm.SecurityKeyEd25519)]
    [InlineData("sk-p256", "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com", SshSignatureAlgorithm.SecurityKeyEcdsaNistP256)]
    public async Task A_certificate_is_asked_about_and_then_signed_for_with_its_key(
        string name,
        string algorithm,
        SshSignatureAlgorithm kind
    )
    {
        SshPrivateKey key = Keys[name];
        SshCertificate certificate = Certify(key);
        await using var login = new ScriptedLogin();

        string method = await login.RunAsync([new SshPublicKeyAuthentication(key) { Certificates = [certificate] }], Take);

        Assert.Equal("publickey", method);
        Assert.Equal(["none", $"query {name}-cert {algorithm}", $"sign {name}-cert {algorithm}"], login.Heard);
        byte[] start = [50, .. Field("user"), .. Field("ssh-connection"), .. Field("publickey")];
        byte[] shown = [.. Field(algorithm), .. Field(certificate.Blob.Span)];
        byte[] query = [.. start, 0, .. shown];
        byte[] request = [.. start, 1, .. shown];
        Assert.Equal(query, login.Messages[2].Payload);
        Assert.Equal(request, login.Messages[3].SignedPart);
        byte[] signed = [.. Field(login.Link.SessionId.Span), .. request];
        Assert.True(key.PublicKey.Verify(kind, signed, login.Messages[3].Signature));
        var expected = new SshAuthenticationAttempt("publickey", key.PublicKey.Fingerprint, SshAuthenticationOutcome.Accepted)
        {
            CertificateId = "test",
        };
        Assert.Equal(expected, Assert.Single(login.Attempts!));
    }

    // A server may trust the key and know nothing of the authority. Each certificate is judged by itself, whether the server says
    // no to the question or to the signature.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refused_certificate_leaves_the_next_one_and_the_key_their_turn(bool refusesTheQuestion)
    {
        SshCertificate[] certificates = [Certify(LoginKeys.Ed25519, "first"), Certify(LoginKeys.Ed25519, "second")];
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [new SshPublicKeyAuthentication(LoginKeys.Ed25519) { Certificates = certificates }],
            message =>
                message.Algorithm == Ed25519Certificate && (message.IsFlagged || refusesTheQuestion)
                    ? [Failure("publickey")]
                    : Take(message)
        );

        string[] offer = refusesTheQuestion
            ? [$"query ed25519-cert {Ed25519Certificate}"]
            : [$"query ed25519-cert {Ed25519Certificate}", $"sign ed25519-cert {Ed25519Certificate}"];
        Assert.Equal(["none", .. offer, .. offer, "query ed25519 ssh-ed25519", "sign ed25519 ssh-ed25519"], login.Heard);
        Assert.Equal(["ed25519 first Refused", "ed25519 second Refused", "ed25519  Accepted"], Describe(login.Attempts!));
    }

    // One over a key that is not here is no attempt, and one that is named twice is offered once.
    [Fact(Timeout = Limit)]
    public async Task Each_key_has_the_certificates_over_it_in_front_of_it()
    {
        SshCertificate first = Certify(LoginKeys.Ed25519, "first");
        SshCertificate[] certificates =
        [
            Certify(LoginKeys.P256, "of the other key"),
            first,
            Certify(LoginKeys.Rsa, "of no key here"),
            SshCertificate.FromBlob(first.Blob.Span),
            Certify(LoginKeys.Ed25519, "second"),
        ];
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.P256) { Certificates = certificates }],
                _ => [Failure("publickey")]
            )
        );

        Assert.Equal(
            [
                "ed25519 first Refused",
                "ed25519 second Refused",
                "ed25519  Refused",
                "p256 of the other key Refused",
                "p256  Refused",
            ],
            Describe(error.Attempts)
        );
        Assert.Equal(6, login.Heard.Count());
    }

    // A key that was loaded from a file has the certificate along that the file stored.
    [Fact(Timeout = Limit)]
    public async Task The_certificate_that_came_with_a_loaded_key_is_offered_first_and_once()
    {
        SshPublicKey certified = SshPublicKey.FromBlob(new PuttyKeyFileTests.Parts().PublicBlob);
        SshCertificate own = new CertificateBuilder(certified, LoginKeys.Other) { KeyId = "own" }.Certificate();
        SshCertificate given = new CertificateBuilder(certified, LoginKeys.Other) { KeyId = "given" }.Certificate();
        byte[] file = new PuttyKeyFileTests.Parts { Algorithm = Ed25519Certificate, PublicBlob = own.Blob.ToArray() }.Write();
        using SshPrivateKey key = SshPrivateKey.Parse(file);
        Assert.Equal(own.Blob.ToArray(), Assert.Single(key.Certificates).Blob.ToArray());
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPublicKeyAuthentication(key) { Certificates = [given, SshCertificate.FromBlob(own.Blob.Span)] }],
                _ => [Failure("publickey")]
            )
        );

        string?[] shown = ["own", "given", null];
        Assert.Equal(shown, error.Attempts.Select(attempt => attempt.CertificateId));
        Assert.All(error.Attempts, attempt => Assert.Equal(SshAuthenticationOutcome.Refused, attempt.Outcome));
        Assert.Equal(own.Blob.ToArray(), login.Messages[2].Blob);
        Assert.Equal(4, login.Heard.Count());
    }

    // The server counts each refusal, so what it has refused is not offered by the next method. That method has another
    // certificate over the same key.
    [Fact(Timeout = Limit)]
    public async Task What_was_refused_is_remembered_as_it_was_shown()
    {
        SshCertificate refused = Certify(LoginKeys.Ed25519, "refused");
        SshCertificate next = Certify(LoginKeys.Ed25519, "next");
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [
                new SshPublicKeyAuthentication(LoginKeys.Ed25519) { Certificates = [refused] },
                new SshPublicKeyAuthentication(LoginKeys.Ed25519) { Certificates = [refused, next] },
            ],
            message => message.Blob.AsSpan().SequenceEqual(next.Blob.Span) ? Take(message) : [Failure("publickey")]
        );

        Assert.Equal(["ed25519 refused Refused", "ed25519  Refused", "ed25519 next Accepted"], Describe(login.Attempts!));
    }

    // OpenSSH's server takes a key once in a login, whichever way it is shown.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_partial_success_neither_the_key_nor_a_certificate_over_it_is_offered_again(bool takesCertificates)
    {
        SshCertificate[] certificates = [Certify(LoginKeys.Ed25519, "first"), Certify(LoginKeys.Ed25519, "second")];
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.P256) { Certificates = certificates }],
            message =>
                message switch
                {
                    { Algorithm: Ed25519Certificate } when !takesCertificates => [Failure("publickey")],
                    { Algorithm: Ed25519Certificate or "ssh-ed25519", IsFlagged: true } => [Partial("publickey")],
                    _ => Take(message),
                }
        );

        string[] expected = takesCertificates
            ? ["ed25519 first PartiallyAccepted", "p256  Accepted"]
            : ["ed25519 first Refused", "ed25519 second Refused", "ed25519  PartiallyAccepted", "p256  Accepted"];
        Assert.Equal(expected, Describe(login.Attempts!));
    }

    // What the server has refused by itself it may take as the second step.
    [Fact(Timeout = Limit)]
    public async Task A_refused_certificate_is_offered_again_behind_a_partial_success()
    {
        var application = new LoginApplication();
        bool isPasswordKnown = false;
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [
                new SshPublicKeyAuthentication(LoginKeys.Ed25519) { Certificates = [Certify(LoginKeys.Ed25519)] },
                application.Password("p"),
            ],
            message =>
            {
                if (message.Method == "password")
                {
                    isPasswordKnown = true;
                    return [Partial("publickey")];
                }

                return isPasswordKnown ? Take(message) : [Failure("publickey", "password")];
            }
        );

        Assert.Equal(
            [
                "none",
                $"query ed25519-cert {Ed25519Certificate}",
                "query ed25519 ssh-ed25519",
                "password p",
                $"query ed25519-cert {Ed25519Certificate}",
                $"sign ed25519-cert {Ed25519Certificate}",
            ],
            login.Heard
        );
    }

    // The lists of the policy for keys and for certificates (`-`: not set, which means the first one), what the server announces
    // in server-sig-algs (`-`: nothing), and the algorithm that an RSA certificate is offered with. `-` there is one that is not
    // tried. One refusal says enough, so it never has a second algorithm. OpenSSH 7.4 is the server that leaves both RSA
    // names out, and it does not have those for certificates either.
    [Theory(Timeout = Limit)]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "-", "-", "rsa-sha2-512")]
    [InlineData("rsa-sha2-256,rsa-sha2-512", "-", "-", "rsa-sha2-512")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "rsa-sha2-256", "-", "rsa-sha2-256")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "-", "ssh-ed25519,rsa-sha2-256", "rsa-sha2-256")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "-", "rsa-sha2-256,rsa-sha2-512", "rsa-sha2-512")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "rsa-sha2-512", "rsa-sha2-256", "-")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "-", "ssh-ed25519,ssh-rsa", "-")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "-", "rsa-sha2-512-cert-v01@openssh.com", "-")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "-", "", "-")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "ssh-ed25519", "-", "-")]
    [InlineData("rsa-sha2-512,rsa-sha2-256", "", "-", "-")]
    [InlineData("ssh-ed25519", "-", "-", "-")]
    [InlineData("ssh-ed25519", "rsa-sha2-512", "-", "rsa-sha2-512")]
    public async Task An_RSA_certificate_is_offered_once_as_the_policy_and_the_server_allow(
        string keys,
        string certificates,
        string announced,
        string offered
    )
    {
        await using var login = new ScriptedLogin(
            new SshAlgorithms { UserKeys = Parse(keys), UserCertificates = certificates == "-" ? null : Parse(certificates) }
        );
        login.Link.Extensions = new SshServerExtensions
        {
            SignatureAlgorithms = announced == "-" ? null : announced.Split(',', StringSplitOptions.RemoveEmptyEntries),
        };

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPublicKeyAuthentication(LoginKeys.Rsa) { Certificates = [Certify(LoginKeys.Rsa)] }],
                _ => [Failure("publickey")]
            )
        );

        string[] expected = offered == "-" ? [] : [$"query rsa-cert {offered}-cert-v01@openssh.com"];
        Assert.Equal(expected, login.Heard.Where(text => text.Contains("-cert ", StringComparison.Ordinal)));
        Assert.Equal(2, error.Attempts.Count);
        SshAuthenticationAttempt attempt = error.Attempts[0];
        Assert.Equal("test", attempt.CertificateId);
        if (offered == "-")
        {
            Assert.Equal(SshAuthenticationOutcome.NotTried, attempt.Outcome);
            string what = $"the certificate over the key {LoginKeys.Rsa.PublicKey.Fingerprint}.";
            Assert.EndsWith(what, attempt.WhyNotTried, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(SshAuthenticationOutcome.Refused, attempt.Outcome);
            Assert.Null(attempt.WhyNotTried);
        }
    }

    // OpenSSH 7.2 and 7.3 announce the two RSA algorithms alone, and take the others all the same.
    [Fact(Timeout = Limit)]
    public async Task A_certificate_with_one_algorithm_is_offered_whatever_the_server_announces()
    {
        SshPrivateKey[] keys = [LoginKeys.Ed25519, LoginKeys.P256, LoginKeys.SkEd25519, LoginKeys.SkP256];
        await using var login = new ScriptedLogin();
        login.Link.Extensions = new SshServerExtensions { SignatureAlgorithms = ["rsa-sha2-256", "rsa-sha2-512"] };

        await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPublicKeyAuthentication(keys) { Certificates = [.. keys.Select(key => Certify(key))] }],
                _ => [Failure("publickey")]
            )
        );

        Assert.Equal(
            [
                "none",
                $"query ed25519-cert {Ed25519Certificate}",
                "query ed25519 ssh-ed25519",
                "query p256-cert ecdsa-sha2-nistp256-cert-v01@openssh.com",
                "query p256 ecdsa-sha2-nistp256",
                "query sk-ed25519-cert sk-ssh-ed25519-cert-v01@openssh.com",
                "query sk-ed25519 sk-ssh-ed25519@openssh.com",
                "query sk-p256-cert sk-ecdsa-sha2-nistp256-cert-v01@openssh.com",
                "query sk-p256 sk-ecdsa-sha2-nistp256@openssh.com",
            ],
            login.Heard
        );
    }

    // The size of a key says how much its signature is worth, whoever has certified it.
    [Fact(Timeout = Limit)]
    public async Task A_certificate_over_a_small_RSA_key_is_not_offered()
    {
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPublicKeyAuthentication(LoginKeys.SmallRsa) { Certificates = [Certify(LoginKeys.SmallRsa)] }],
                _ => [Failure("publickey")]
            )
        );

        Assert.Equal(["none"], login.Heard);
        Assert.Equal(["rsa1024 test NotTried", "rsa1024  NotTried"], Describe(error.Attempts));
        Assert.StartsWith(
            "The algorithm policy does not allow the certificate",
            error.Attempts[0].WhyNotTried,
            StringComparison.Ordinal
        );
    }

    // The signature would cover something else than the server was asked about. The name of the algorithm in the answer is not
    // compared, because some servers put the type of the key there.
    [Theory(Timeout = Limit)]
    [InlineData("the key alone", false)]
    [InlineData("another certificate over the key", false)]
    [InlineData("the certificate under another name", true)]
    public async Task An_ok_has_to_show_the_certificate_that_was_offered(string answer, bool isTaken)
    {
        SshCertificate certificate = Certify(LoginKeys.Ed25519);
        byte[] shown = answer switch
        {
            "the key alone" => LoginKeys.Ed25519.PublicKey.Blob.ToArray(),
            "another certificate over the key" => Certify(LoginKeys.Ed25519, "another").Blob.ToArray(),
            _ => certificate.Blob.ToArray(),
        };
        await using var login = new ScriptedLogin();

        Task<string> running = login.RunAsync(
            [new SshPublicKeyAuthentication(LoginKeys.Ed25519) { Certificates = [certificate] }],
            message =>
                message is { Method: "publickey", IsFlagged: false }
                    ?
                    [
                        [60, .. Field("ssh-ed25519"), .. Field(shown)],
                    ]
                    : Take(message)
        );

        if (isTaken)
        {
            Assert.Equal("publickey", await running);
        }
        else
        {
            RemoteProtocolException error = await Assert.ThrowsAsync<RemoteProtocolException>(() => running);
            Assert.Contains("another key", error.Message, StringComparison.Ordinal);
        }

        Assert.Equal(isTaken ? 3 : 2, login.Heard.Count());
    }

    // The server has a clock and rules of its own. Only the log says what this side thinks, for whoever looks for the reason.
    [Theory(Timeout = Limit)]
    [InlineData(0ul, ulong.MaxValue, "'test' was refused.")]
    [InlineData(Now, Now + 1, "'test' was refused.")]
    [InlineData(0ul, Now, "'test', which expired at 2026-10-16 00:00:00Z by this side's clock, was refused.")]
    [InlineData(
        Now + 1,
        ulong.MaxValue,
        "'test', which is not valid before 2026-10-16 00:00:01Z by this side's clock, was refused."
    )]
    public async Task A_certificate_that_looks_invalid_here_is_offered_all_the_same(ulong from, ulong until, string line)
    {
        SshCertificate certificate = new CertificateBuilder(LoginKeys.Ed25519.PublicKey, LoginKeys.Other)
        {
            ValidAfter = from,
            ValidBefore = until,
            Principals = ["somebody else"],
            CriticalOptions = [("unknown@example.org", [])],
        }.Certificate();
        var logger = new RecordingLogger();
        await using var login = new ScriptedLogin(time: new ManualClock(), logger: logger);

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPublicKeyAuthentication(LoginKeys.Ed25519) { Certificates = [certificate] }],
                _ => [Failure("publickey")]
            )
        );

        Assert.Equal(["ed25519 test Refused", "ed25519  Refused"], Describe(error.Attempts));
        string fingerprint = LoginKeys.Ed25519.PublicKey.Fingerprint;
        Assert.Equal(
            [
                $"Login to peer.test:22: publickey with the key {fingerprint} in the certificate {line}",
                $"Login to peer.test:22: publickey with the key {fingerprint} was refused.",
            ],
            logger.Lines
        );
    }

    // The key id is whatever the authority wrote. U+009B starts an escape sequence in a terminal, as ESC and [ do.
    [Fact(Timeout = Limit)]
    public async Task The_id_of_a_certificate_can_be_shown_as_it_stands_in_the_attempt()
    {
        SshCertificate certificate = Certify(LoginKeys.Ed25519, "a\u009B2J\nLogged in" + new string('x', 1_000));
        var logger = new RecordingLogger();
        await using var login = new ScriptedLogin(logger: logger);

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPublicKeyAuthentication(LoginKeys.Ed25519) { Certificates = [certificate] }],
                _ => [Failure("publickey")]
            )
        );

        SshAuthenticationAttempt attempt = error.Attempts[0];
        Assert.StartsWith(@"a\u009B2J\nLogged in", attempt.CertificateId, StringComparison.Ordinal);
        Assert.True(attempt.CertificateId!.Length < 300, $"{attempt.CertificateId.Length} characters");
        string text = attempt.ToString();
        Assert.Contains(@"a\u009B2J\nLogged in", text, StringComparison.Ordinal);
        Assert.DoesNotContain(text, char.IsControl);
        Assert.All(logger.Lines, line => Assert.DoesNotContain(line, char.IsControl));
        Assert.Contains(@"'a\u009B2J\nLogged in", logger.Lines.First(), StringComparison.Ordinal);
    }

    // The length of the certificate, whether the server is asked about it, and whether the signed request leaves. That one is
    // longer by the signature and its lengths, 87 bytes, and the server may see nothing of it: 32,768 bytes is a legal
    // message, and one byte more would end the connection. What stands around the certificate in the question is 81 bytes.
    [Theory(Timeout = Limit)]
    [InlineData(LongestMessage - 81 - 87, true, true)]
    [InlineData(LongestMessage - 81 - 87 + 1, true, false)]
    [InlineData(LongestMessage - 81, true, false)]
    [InlineData(LongestMessage - 81 + 1, false, false)]
    public async Task A_certificate_that_is_too_long_for_a_message_is_passed_over(int length, bool isAsked, bool isSigned)
    {
        int around = Certify(LoginKeys.Ed25519, "").Blob.Length;
        SshCertificate certificate = Certify(LoginKeys.Ed25519, new string('k', length - around));
        Assert.Equal(length, certificate.Blob.Length);
        await using var login = new ScriptedLogin();

        await login.RunAsync([new SshPublicKeyAuthentication(LoginKeys.Ed25519) { Certificates = [certificate] }], Take);

        List<string> expected = ["none"];
        if (isAsked)
        {
            expected.Add($"query ed25519-cert {Ed25519Certificate}");
        }

        if (isSigned)
        {
            expected.Add($"sign ed25519-cert {Ed25519Certificate}");
            Assert.Equal(LongestMessage, login.Messages[^1].Payload.Length);
        }
        else
        {
            expected.AddRange(["query ed25519 ssh-ed25519", "sign ed25519 ssh-ed25519"]);
            SshAuthenticationAttempt attempt = login.Attempts![0];
            Assert.Equal(SshAuthenticationOutcome.NotTried, attempt.Outcome);
            int tooLong = length + 81 + (isAsked ? 87 : 0);
            Assert.Contains($" {tooLong} bytes", attempt.WhyNotTried, StringComparison.Ordinal);
        }

        Assert.Equal(expected, login.Heard);
    }

    // A request that names the host's key is longer by that key, its length and the longer name of the method. `over` is how far
    // such a request is over the limit. One that does not name it has room to spare.
    [Theory(Timeout = Limit)]
    [InlineData(true, 0, true)]
    [InlineData(true, 1, false)]
    [InlineData(false, 1, true)]
    public async Task The_host_that_a_request_names_counts_for_its_length(bool isHostBound, int over, bool isSigned)
    {
        byte[] hostKey = PeerKeys.EcdsaP384Host.PublicKey.Blob.ToArray();
        int more = HostBound.Length - "publickey".Length + 4 + hostKey.Length;
        int length = LongestMessage - 81 - 87 - more + over;
        int around = Certify(LoginKeys.Ed25519, "").Blob.Length;
        SshCertificate certificate = Certify(LoginKeys.Ed25519, new string('k', length - around));
        await using var login = new ScriptedLogin();
        login.Link.Extensions = new SshServerExtensions { HostBoundPublicKey = isHostBound };
        login.Link.HostKeyBlob = hostKey;

        await login.RunAsync([new SshPublicKeyAuthentication(LoginKeys.Ed25519) { Certificates = [certificate] }], Take);

        string form = isHostBound ? "host-bound sign" : "sign";
        string query = $"query ed25519-cert {Ed25519Certificate}";
        if (isSigned)
        {
            Assert.Equal(["none", query, $"{form} ed25519-cert {Ed25519Certificate}"], login.Heard);
            Assert.Equal(LongestMessage + over - (isHostBound ? 0 : more), login.Messages[^1].Payload.Length);
            return;
        }

        Assert.Equal(["none", query, "query ed25519 ssh-ed25519", $"{form} ed25519 ssh-ed25519"], login.Heard);
        Assert.Equal(SshAuthenticationOutcome.NotTried, login.Attempts![0].Outcome);
        Assert.Contains($" {LongestMessage + over} bytes", login.Attempts[0].WhyNotTried, StringComparison.Ordinal);
    }

    // The request names the host's key under a method of its own, and the signature covers it. The question goes under the old
    // name, and so does the attempt.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_server_that_takes_it_is_told_which_host_the_signature_is_for(bool isCertificate)
    {
        SshPrivateKey key = LoginKeys.Ed25519;
        SshCertificate certificate = Certify(key);
        byte[] hostKey = PeerKeys.EcdsaP384Host.PublicKey.Blob.ToArray();
        await using var login = new ScriptedLogin();
        login.Link.Extensions = new SshServerExtensions { HostBoundPublicKey = true };
        login.Link.HostKeyBlob = hostKey;

        await login.RunAsync([new SshPublicKeyAuthentication(key) { Certificates = isCertificate ? [certificate] : [] }], Take);

        (string name, string algorithm) = isCertificate ? ("ed25519-cert", Ed25519Certificate) : ("ed25519", "ssh-ed25519");
        Assert.Equal(["none", $"query {name} {algorithm}", $"host-bound sign {name} {algorithm}"], login.Heard);
        byte[] blob = (isCertificate ? certificate.Blob : key.PublicKey.Blob).ToArray();
        byte[] request =
        [
            50,
            .. Field("user"),
            .. Field("ssh-connection"),
            .. Field(HostBound),
            1,
            .. Field(algorithm),
            .. Field(blob),
            .. Field(hostKey),
        ];
        LoginMessage sent = login.Messages[^1];
        Assert.Equal(request, sent.SignedPart);
        byte[] signed = [.. Field(login.Link.SessionId.Span), .. request];
        Assert.True(key.PublicKey.Verify(SshSignatureAlgorithm.Ed25519, signed, sent.Signature));
        Assert.Equal("publickey", Assert.Single(login.Attempts!).Method);
    }

    // The announcement of a server may come late, and what counts is what it has said when the request is written. Without a key
    // exchange there is no host's key to name.
    [Theory(Timeout = Limit)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task The_host_is_named_when_the_server_has_said_so_by_then(bool isAnnounced, bool hasHostKey)
    {
        await using var login = new ScriptedLogin();
        login.Link.HostKeyBlob = hasHostKey ? PeerKeys.Ed25519Host.PublicKey.Blob : default;
        Task<string> running = login.Start([new SshPublicKeyAuthentication(LoginKeys.Ed25519)]);
        await login.GreetAsync("publickey");
        LoginMessage query = await login.ReceiveAsync();

        login.Link.Extensions = new SshServerExtensions { HostBoundPublicKey = isAnnounced };
        login.Send(PublicKeyOk(query));

        LoginMessage request = await login.ReceiveAsync();
        Assert.Equal(isAnnounced && hasHostKey ? HostBound : "publickey", request.Method);
        login.Send(Success);
        Assert.Equal("publickey", await login.EndAsync(running));
    }

    private static SshCertificate Certify(SshPrivateKey key, string keyId = "test") =>
        new CertificateBuilder(key.PublicKey, LoginKeys.Other) { KeyId = keyId }.Certificate();

    private static SshSignatureAlgorithm[] Parse(string names) =>
        [
            .. names
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(name =>
                {
                    Assert.True(SshSignatureAlgorithms.TryParse(name, out SshSignatureAlgorithm algorithm));
                    return algorithm;
                }),
        ];

    private static byte[][] Take(LoginMessage message) =>
        message.Number != 50 || message.Method == "none" ? [Failure("publickey")]
        : message.IsFlagged ? [Success]
        : [PublicKeyOk(message)];

    private static IEnumerable<string> Describe(IReadOnlyList<SshAuthenticationAttempt> attempts) =>
        attempts.Select(attempt => $"{LoginKeys.NameOf(attempt.KeyFingerprint)} {attempt.CertificateId} {attempt.Outcome}");
}
