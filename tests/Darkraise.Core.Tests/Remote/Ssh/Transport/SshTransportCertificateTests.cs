using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// Hosts that prove themselves with a certificate, or with a security key: what is asked for, what the verifier gets to judge,
// which answers go on, and what an exchange refuses before anybody is asked.
public sealed class SshTransportCertificateTests
{
    private const string Ed25519Certificate = "ssh-ed25519-cert-v01@openssh.com";
    private const string RsaSha512Certificate = "rsa-sha2-512-cert-v01@openssh.com";
    private const string RsaSha256Certificate = "rsa-sha2-256-cert-v01@openssh.com";

    // What a server puts in place of its certificate, over the Ed25519 key of the host unless the row says otherwise. A row is
    // made when its test runs.
    private static readonly Dictionary<string, Func<Row>> Refused = new()
    {
        // The signature of a trusted authority is easy to claim. Were a name that is not known here passed over as one that
        // cannot be checked, a forger would only have to write one.
        ["an Ed25519 authority with a signature of another kind"] = static () =>
            Shows(SignatureNamed("ssh-mldsa44-ed25519"), SshKeyError.Malformed),
        ["an Ed25519 authority with an RSA signature"] = static () =>
            Shows(SignatureNamed("rsa-sha2-512"), SshKeyError.Malformed),
        ["an Ed25519 authority with a signature that has no known name"] = static () =>
            Shows(SignatureNamed("x"), SshKeyError.Malformed),
        ["a signature that does not hold"] = static () => Shows(Changed("signature", LastBitFlipped), SshKeyError.Malformed),
        ["a principal that was not signed"] = static () =>
            Shows(Replaced(Certify(PeerKeys.Ed25519Host).Blob.ToArray(), "peer.test"u8, "evil.test"u8), SshKeyError.Malformed),
        ["bytes behind the certificate"] = static () =>
            Shows([.. Certify(PeerKeys.Ed25519Host).Blob.Span, 0], SshKeyError.Malformed),
        ["half a certificate"] = static () => Shows(Certify(PeerKeys.Ed25519Host).Blob.ToArray()[..200], SshKeyError.Malformed),
        ["a role that there is not"] = static () => Shows(Changed("role", static _ => [0, 0, 0, 3]), SshKeyError.Malformed),
        ["more principals than the limit"] = static () =>
            Shows(
                new CertificateBuilder(PeerKeys.Ed25519Host.PublicKey, Authority)
                {
                    Role = 2,
                    Principals = ["peer.test", "peer.test", "peer.test"],
                }.Blob(),
                SshKeyError.TooLarge
            ) with
            {
                Says = "MaxCertificateEntries is 2",
            },
        ["nothing at all"] = static () => Shows([], SshKeyError.Malformed),

        // The name that was agreed on says which of the two it is, and of which type.
        ["the key alone"] = static () =>
            Shows(PeerKeys.Ed25519Host.PublicKey.Blob.ToArray()) with
            {
                Says = $"a host key of type ssh-ed25519, but {Ed25519Certificate} was agreed on",
            },
        ["a certificate where the key was agreed on"] = static () =>
            Shows(Certify(PeerKeys.Ed25519Host).Blob.ToArray()) with
            {
                Says = $"a host key of type {Ed25519Certificate}, but ssh-ed25519 was agreed on",
                Offers = "ssh-ed25519",
            },
        ["a certificate over a key of another type"] = static () =>
            Shows(Certify(PeerKeys.EcdsaP256Host).Blob.ToArray()) with
            {
                Says = $"of type ecdsa-sha2-nistp256-cert-v01@openssh.com, but {Ed25519Certificate} was agreed on",
            },

        // Right certificates, which the server has not proved. The exchange hash covers all of what was shown, so another
        // certificate over the same key is not proved either.
        ["a certificate over another key than it signs with"] = static () =>
            Shows(Certify(PeerKeys.OtherEd25519Host).Blob.ToArray()) with
            {
                Says = "signature over the key exchange does not hold",
            },
        ["another certificate over the same key than it signed"] = static () =>
            Shows(Certify(PeerKeys.Ed25519Host, serial: 2).Blob.ToArray()) with
            {
                Says = "signature over the key exchange does not hold",
            },
        ["a signature with the name of the certificate"] = static () =>
            new Row
            {
                Says = "signature over the key exchange does not hold",
                Signature = static signature => WithName(Ed25519Certificate, signature),
            },
    };

    private readonly ManualClock _clock = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static SshPrivateKey Authority => PeerKeys.EcdsaP256Host;

    public static TheoryData<string> RefusedRows() => [.. Refused.Keys];

    // Each algorithm with a certificate, from the KEXINIT to a second exchange. The name is the certificate's in the KEXINIT
    // alone: the signature has the plain one, and the scripted server signs with it.
    [Theory(Timeout = 30_000)]
    [InlineData(SshSignatureAlgorithm.Ed25519, Ed25519Certificate)]
    [InlineData(SshSignatureAlgorithm.EcdsaNistP256, "ecdsa-sha2-nistp256-cert-v01@openssh.com")]
    [InlineData(SshSignatureAlgorithm.EcdsaNistP384, "ecdsa-sha2-nistp384-cert-v01@openssh.com")]
    [InlineData(SshSignatureAlgorithm.EcdsaNistP521, "ecdsa-sha2-nistp521-cert-v01@openssh.com")]
    [InlineData(SshSignatureAlgorithm.RsaSha512, RsaSha512Certificate)]
    [InlineData(SshSignatureAlgorithm.RsaSha256, RsaSha256Certificate)]
    [InlineData(SshSignatureAlgorithm.SecurityKeyEd25519, "sk-ssh-ed25519-cert-v01@openssh.com")]
    [InlineData(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256, "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com")]
    public async Task A_host_is_trusted_by_a_certificate_of_every_kind(SshSignatureAlgorithm algorithm, string name)
    {
        SshPrivateKey key = KeyFor(algorithm);
        SshCertificate certificate = Certify(key);
        TransportVerifier verifier = TrustsAuthority();
        await using var run = new TransportRun(_clock, Server(key, certificate, name))
        {
            Verifier = verifier,
            Algorithms = TransportRun.Policy with { HostKeys = [], HostCertificates = [algorithm] },
        };

        await run.LogInAsync();
        await run.Peer.RekeyAsync().WaitAsync(Token);
        await run.RoundTripAsync();

        SshTransportInfo info = run.Transport.Info;
        Assert.Equal(algorithm, info.Agreement.HostKey);
        Assert.True(info.Agreement.IsHostCertificate);
        Assert.Equal(key.PublicKey, info.HostKey);
        Assert.NotNull(info.HostCertificate);
        Assert.True(info.HostCertificate.Blob.Span.SequenceEqual(certificate.Blob.Span));
        HostKeyContext asked = Assert.Single(verifier.Asked);
        Assert.Equal(TransportRun.Endpoint, asked.Endpoint);
        Assert.Equal(key.PublicKey, asked.Key);
        Assert.Same(asked.Certificate, info.HostCertificate);
        await run.EndAsync();
    }

    // Modern has both kinds of security key at its end, for hosts too.
    [Theory(Timeout = 30_000)]
    [InlineData(SshSignatureAlgorithm.SecurityKeyEd25519)]
    [InlineData(SshSignatureAlgorithm.SecurityKeyEcdsaNistP256)]
    public async Task A_host_may_prove_itself_with_a_security_key(SshSignatureAlgorithm algorithm)
    {
        SshPrivateKey key = SoftwareSecurityKey.Create(algorithm);
        await using var run = new TransportRun(_clock, new SshServerPeerOptions { Time = _clock, HostKeys = [key] });

        await run.LogInAsync();
        await run.Peer.RekeyAsync().WaitAsync(Token);
        await run.RoundTripAsync();

        Assert.Equal(key.PublicKey, run.Transport.Info.HostKey);
        Assert.Equal(algorithm, run.Transport.Info.Agreement.HostKey);
        Assert.False(run.Transport.Info.Agreement.IsHostCertificate);
        Assert.Null(run.Transport.Info.HostCertificate);
        await run.EndAsync();
    }

    // A verifier that has no authority for the host could do nothing with a certificate, so the host shows its key as ever.
    [Theory(Timeout = 30_000)]
    [InlineData("", false)]
    [InlineData("ssh-ed25519", false)]
    [InlineData("ssh-rsa-cert-v01@openssh.com", false)]
    [InlineData(Ed25519Certificate, true)]
    [InlineData("ssh-ed25519," + Ed25519Certificate, true)]
    public async Task A_host_that_has_both_shows_its_certificate_to_a_verifier_that_names_the_type(
        string knownKeyTypes,
        bool showsCertificate
    )
    {
        var verifier = new TransportVerifier
        {
            KeyTypes = _ =>
                ValueTask.FromResult<IReadOnlyList<string>>(knownKeyTypes.Split(',', StringSplitOptions.RemoveEmptyEntries)),
            Judge = static (context, _) =>
                ValueTask.FromResult(context.Certificate is null ? HostKeyDecision.Accept : HostKeyDecision.AcceptCertificate),
        };
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            HostKeys = [PeerKeys.Ed25519Host],
            HostCertificates = [Certify(PeerKeys.Ed25519Host)],
        };
        await using var run = new TransportRun(_clock, server) { Verifier = verifier };

        await run.LogInAsync();

        HostKeyContext asked = Assert.Single(verifier.Asked);
        Assert.Equal(PeerKeys.Ed25519Host.PublicKey, asked.Key);
        Assert.Equal(showsCertificate, asked.Certificate is not null);
        Assert.Equal(showsCertificate, run.Transport.Info.Agreement.IsHostCertificate);
        Assert.Same(asked.Certificate, run.Transport.Info.HostCertificate);
        await run.EndAsync();
    }

    // Some fleets give their hosts certificates alone. The names stand at the end of the offer for them, whatever the verifier
    // knows, and a policy that wants no certificates is told what the server has.
    [Fact(Timeout = 30_000)]
    public async Task A_server_that_has_nothing_but_certificates_is_reached_unless_the_policy_takes_none()
    {
        SshCertificate certificate = Certify(PeerKeys.Ed25519Host);
        var verifier = new TransportVerifier();
        await using (
            var run = new TransportRun(_clock, Server(PeerKeys.Ed25519Host, certificate, Ed25519Certificate))
            {
                Verifier = verifier,
            }
        )
        {
            await run.LogInAsync();
            Assert.True(run.Transport.Info.Agreement.IsHostCertificate);
            Assert.NotNull(Assert.Single(verifier.Asked).Certificate);
            await run.EndAsync();
        }

        await using var without = new TransportRun(_clock, Server(PeerKeys.Ed25519Host, certificate, Ed25519Certificate))
        {
            Algorithms = TransportRun.Policy with { HostCertificates = [] },
        };

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() => without.ConnectAsync());

        Assert.Equal(SshAlgorithmKind.HostKey, refused.Kind);
        Assert.Contains("No host key algorithm could be agreed on", refused.Message, StringComparison.Ordinal);
        Assert.Contains($"the server offers {Ed25519Certificate}.", refused.Message, StringComparison.Ordinal);
    }

    // The certificates follow the keys while nobody has named them, so without keys there are none of either.
    [Fact(Timeout = 30_000)]
    public async Task A_policy_that_takes_neither_keys_nor_certificates_agrees_with_no_host()
    {
        var verifier = new TransportVerifier();
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            HostKeys = [PeerKeys.Ed25519Host],
            HostCertificates = [Certify(PeerKeys.Ed25519Host)],
        };
        await using var run = new TransportRun(_clock, server)
        {
            Verifier = verifier,
            Algorithms = TransportRun.Policy with { HostKeys = [] },
        };

        SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() => run.ConnectAsync());

        Assert.Equal(SshAlgorithmKind.HostKey, refused.Kind);
        Assert.Contains("The client offers nothing", refused.Message, StringComparison.Ordinal);
        Assert.Empty(verifier.Asked);
    }

    // Accept trusts the key, and the certificate that it came in is not what the host is trusted by then. A policy that takes
    // such keys in certificates alone does not go on with that.
    [Theory(Timeout = 30_000)]
    [InlineData(HostKeyDecision.AcceptCertificate, true, true, true)]
    [InlineData(HostKeyDecision.AcceptCertificate, false, true, true)]
    [InlineData(HostKeyDecision.Accept, true, true, false)]
    [InlineData(HostKeyDecision.Accept, false, false, false)]
    [InlineData(HostKeyDecision.Reject, true, false, false)]
    [InlineData(HostKeyDecision.Reject, false, false, false)]
    [InlineData((HostKeyDecision)7, true, false, false)]
    public async Task What_the_answer_about_a_certificate_means_depends_on_whether_the_key_is_taken_alone(
        HostKeyDecision decision,
        bool takesKeyAlone,
        bool goesOn,
        bool isTrustedByCertificate
    )
    {
        SshCertificate certificate = Certify(PeerKeys.Ed25519Host);
        var verifier = new TransportVerifier { Judge = (_, _) => ValueTask.FromResult(decision) };
        await using var run = new TransportRun(_clock, Server(PeerKeys.Ed25519Host, certificate, Ed25519Certificate))
        {
            Verifier = verifier,
            Algorithms = TransportRun.Policy with
            {
                HostKeys = [takesKeyAlone ? SshSignatureAlgorithm.Ed25519 : SshSignatureAlgorithm.EcdsaNistP256],
                HostCertificates = [SshSignatureAlgorithm.Ed25519],
                AuthoritySignatures = [SshSignatureAlgorithm.EcdsaNistP256],
            },
        };

        if (goesOn)
        {
            await run.LogInAsync();
            Assert.Equal(PeerKeys.Ed25519Host.PublicKey, run.Transport.Info.HostKey);
            Assert.Equal(isTrustedByCertificate, run.Transport.Info.HostCertificate is not null);
            await run.EndAsync();
        }
        else
        {
            SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() => run.ConnectAsync());
            Assert.Null(refused.Status);
            Assert.False(refused.IsDuringConnection);
            Assert.Empty(refused.KnownKeys);
            Assert.Equal(TransportRun.Endpoint, refused.Endpoint);
            Assert.Contains(PeerKeys.Ed25519Host.PublicKey.Fingerprint, refused.Message, StringComparison.Ordinal);
            Assert.Equal(decision == HostKeyDecision.Accept, refused.Message.Contains("certificate", StringComparison.Ordinal));
            Assert.Same(Assert.Single(verifier.Asked), refused.Context);

            // SSH_DISCONNECT_HOST_KEY_NOT_VERIFIABLE, and no NEWKEYS in front of it.
            Assert.Equal(9u, run.GoodbyeInTheClear());
        }

        Assert.Equal(takesKeyAlone, Assert.Single(verifier.Asked).AllowsBareKey);
    }

    // An RSA key has one type and two algorithms. A policy that takes it with either of them takes the key, whichever one the host
    // has signed with under the name of its certificate.
    [Theory(Timeout = 30_000)]
    [InlineData(SshSignatureAlgorithm.RsaSha256, true)]
    [InlineData(SshSignatureAlgorithm.RsaSha512, true)]
    [InlineData(SshSignatureAlgorithm.Ed25519, false)]
    public async Task Whether_a_key_is_taken_alone_goes_by_its_type(SshSignatureAlgorithm hostKeys, bool goesOn)
    {
        var verifier = new TransportVerifier();
        SshServerPeerOptions server = Server(PeerKeys.RsaHost, Certify(PeerKeys.RsaHost), RsaSha512Certificate);
        await using var run = new TransportRun(_clock, server)
        {
            Verifier = verifier,
            Algorithms = TransportRun.Policy with
            {
                HostKeys = [hostKeys],
                HostCertificates = [SshSignatureAlgorithm.RsaSha512],
                AuthoritySignatures = [SshSignatureAlgorithm.EcdsaNistP256],
            },
        };

        if (goesOn)
        {
            await run.LogInAsync();
            Assert.Equal(SshSignatureAlgorithm.RsaSha512, run.Transport.Info.Agreement.HostKey);
            Assert.True(run.Transport.Info.Agreement.IsHostCertificate);
            Assert.Null(run.Transport.Info.HostCertificate);
            await run.EndAsync();
        }
        else
        {
            SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() => run.ConnectAsync());
            Assert.Contains("without which no key of its type is taken", refused.Message, StringComparison.Ordinal);
            Assert.Equal(9u, run.GoodbyeInTheClear());
        }

        Assert.Equal(goesOn, Assert.Single(verifier.Asked).AllowsBareKey);
    }

    // A verifier may compare the authority with its list and look at nothing else. Which authority is trusted for the host, and
    // by which name the host is known, it alone can say.
    [Theory(Timeout = 30_000)]
    [InlineData("a valid certificate", "")]
    [InlineData("one for another host", "")]
    [InlineData("the key alone", "there is none over this key")]
    [InlineData("one that has expired", "it was valid until 1970-01-01 00:00:01Z")]
    [InlineData("a user's", "it is the certificate of a user")]
    [InlineData("one with a signature that nobody can check", "its signature could not be verified")]
    [InlineData("one of an authority whose key is too short", "in a way that is not allowed here")]
    [InlineData("one with a critical option", "it holds a critical option")]
    [InlineData("one with a critical option for another host", "it holds a critical option")]
    public async Task A_certificate_that_the_verifier_trusts_has_to_hold(string shows, string says)
    {
        SshPublicKey key = PeerKeys.Ed25519Host.PublicKey;
        string[] principals = [TransportRun.Endpoint.Host];
        string[] other = ["other.test"];
        SshCertificate? certificate = shows switch
        {
            "a valid certificate" => Certify(PeerKeys.Ed25519Host),
            "one for another host" => new CertificateBuilder(key, Authority) { Role = 2, Principals = other }.Certificate(),
            "one that has expired" => new CertificateBuilder(key, Authority)
            {
                Role = 2,
                Principals = principals,
                ValidBefore = 1,
            }.Certificate(),
            "a user's" => new CertificateBuilder(key, Authority) { Role = 1, Principals = principals }.Certificate(),
            "one with a signature that nobody can check" => Unverified(),
            "one of an authority whose key is too short" => Certify(PeerKeys.Ed25519Host, PeerKeys.Rsa1024Host),
            "one with a critical option" => new CertificateBuilder(key, Authority)
            {
                Role = 2,
                Principals = principals,
                CriticalOptions = [("an-option", [])],
            }.Certificate(),
            "one with a critical option for another host" => new CertificateBuilder(key, Authority)
            {
                Role = 2,
                Principals = other,
                CriticalOptions = [("an-option", [])],
            }.Certificate(),
            _ => null,
        };
        var verifier = new TransportVerifier { Judge = static (_, _) => ValueTask.FromResult(HostKeyDecision.AcceptCertificate) };
        SshServerPeerOptions server = certificate is null
            ? new SshServerPeerOptions { Time = _clock, HostKeys = [PeerKeys.Ed25519Host] }
            : Server(PeerKeys.Ed25519Host, certificate, Ed25519Certificate);
        await using var run = new TransportRun(_clock, server) { Verifier = verifier };

        if (says.Length == 0)
        {
            await run.LogInAsync();
            Assert.Same(Assert.Single(verifier.Asked).Certificate, run.Transport.Info.HostCertificate);
            Assert.NotNull(run.Transport.Info.HostCertificate);
            await run.EndAsync();
            return;
        }

        SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() => run.ConnectAsync());

        Assert.Contains("was accepted for its certificate, which does not hold: ", refused.Message, StringComparison.Ordinal);
        Assert.Contains(says, refused.Message, StringComparison.Ordinal);
        Assert.Contains(key.Fingerprint, refused.Message, StringComparison.Ordinal);
        Assert.Null(refused.Status);
        Assert.Same(Assert.Single(verifier.Asked), refused.Context);
        Assert.Equal(9u, run.GoodbyeInTheClear());
    }

    // The same verifier. The clock is the connection's, on which it is a day of October 2026 or, where the row says so, a hundred
    // years later: the system's own says otherwise of each of these windows. What an authority may sign with is the policy's.
    [Fact(Timeout = 30_000)]
    public async Task What_the_verifier_trusts_is_held_to_the_clock_and_the_policy_of_the_connection()
    {
        const ulong In2100 = 4_102_444_800;
        const SshSignatureAlgorithm Ecdsa = SshSignatureAlgorithm.EcdsaNistP256;
        const SshSignatureAlgorithm Rsa512 = SshSignatureAlgorithm.RsaSha512;
        const SshSignatureAlgorithm Rsa256 = SshSignatureAlgorithm.RsaSha256;
        const string NotAllowed =
            "its signature could not be verified, or the authority signed in a way that is not allowed here";
        ulong now = (ulong)_clock.GetUtcNow().ToUnixTimeSeconds();
        SshCertificate rsa = Valid(signsWith: Rsa256, authority: PeerKeys.RsaHost);
        (SshCertificate Shown, int Years, SshSignatureAlgorithm[] Allowed, string Says)[] rows =
        [
            (Valid(from: now, to: now + 60), 0, [Ecdsa], ""),
            (Valid(from: now + 1), 0, [Ecdsa], "it is not valid before 2026-10-16 00:00:01Z"),
            (Valid(from: In2100), 100, [Ecdsa], ""),
            (Valid(to: In2100), 100, [Ecdsa], "it was valid until 2100-01-01 00:00:00Z"),
            (Valid(), 0, [Rsa512, Rsa256, SshSignatureAlgorithm.Ed25519], NotAllowed),
            (Valid(), 0, [Rsa512, Ecdsa], ""),
            (rsa, 0, [Rsa512, Ecdsa], NotAllowed),
            (rsa, 0, [Rsa256], ""),
        ];
        foreach ((SshCertificate shown, int years, SshSignatureAlgorithm[] allowed, string says) in rows)
        {
            var clock = new ManualClock();
            clock.Advance(clock.GetUtcNow().AddYears(years) - clock.GetUtcNow());
            var verifier = new TransportVerifier
            {
                Judge = static (_, _) => ValueTask.FromResult(HostKeyDecision.AcceptCertificate),
            };
            await using var run = new TransportRun(clock, Server(PeerKeys.Ed25519Host, shown, Ed25519Certificate))
            {
                Verifier = verifier,
                Algorithms = TransportRun.Policy with { AuthoritySignatures = allowed },
            };

            if (says.Length == 0)
            {
                await run.LogInAsync();
                Assert.Same(Assert.Single(verifier.Asked).Certificate, run.Transport.Info.HostCertificate);
                Assert.NotNull(run.Transport.Info.HostCertificate);
                await run.EndAsync();
                continue;
            }

            SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() => run.ConnectAsync());
            Assert.Contains($"which does not hold: {says}", refused.Message, StringComparison.Ordinal);
            Assert.Null(refused.Status);
            Assert.Equal(9u, run.GoodbyeInTheClear());
        }

        static SshCertificate Valid(
            ulong from = 0,
            ulong to = ulong.MaxValue,
            SshPrivateKey? authority = null,
            SshSignatureAlgorithm? signsWith = null
        ) =>
            new CertificateBuilder(PeerKeys.Ed25519Host.PublicKey, authority ?? Authority)
            {
                Role = 2,
                Principals = [TransportRun.Endpoint.Host],
                ValidAfter = from,
                ValidBefore = to,
                SignsWith = signsWith,
            }.Certificate();
    }

    // What the connection asks of an authority travels with the question, so that one check serves every verifier.
    [Fact(Timeout = 30_000)]
    public async Task The_verifier_judges_by_what_the_connection_asks_of_an_authority()
    {
        // The authority signs with ECDSA over P-256, which the policy of the hosts takes or leaves out.
        Assert.Equal(HostCertificateProblem.None, await JudgeAsync(TransportRun.Policy));
        Assert.Equal(
            HostCertificateProblem.AlgorithmNotAllowed,
            await JudgeAsync(TransportRun.Policy with { HostKeys = [SshSignatureAlgorithm.Ed25519] })
        );
        Assert.Equal(
            HostCertificateProblem.None,
            await JudgeAsync(
                TransportRun.Policy with
                {
                    HostKeys = [SshSignatureAlgorithm.Ed25519],
                    AuthoritySignatures = [SshSignatureAlgorithm.EcdsaNistP256],
                }
            )
        );

        async Task<HostCertificateProblem> JudgeAsync(SshAlgorithms policy)
        {
            HostKeyContext asked = await AskAsync(Certify(PeerKeys.Ed25519Host), policy);
            return asked.CheckCertificate([Authority.PublicKey], _clock.GetUtcNow());
        }
    }

    // The key that the host proves is held to the policy at once, as it is without a certificate. An authority that is too short
    // breaks no rule of the protocol: its certificate counts for nothing, and the key can still be trusted.
    [Fact(Timeout = 30_000)]
    public async Task The_least_rsa_key_holds_for_the_certified_key_and_for_the_authority()
    {
        foreach (string name in new[] { RsaSha512Certificate, RsaSha256Certificate })
        {
            var verifier = new TransportVerifier();
            await using var run = new TransportRun(_clock, Server(PeerKeys.Rsa1024Host, Certify(PeerKeys.Rsa1024Host), name))
            {
                Verifier = verifier,
            };

            SshAlgorithmException refused = await Assert.ThrowsAsync<SshAlgorithmException>(() => run.ConnectAsync());

            Assert.Equal(SshAlgorithmKind.HostKey, refused.Kind);
            Assert.Equal([name], refused.ServerAlgorithms.AsEnumerable());
            Assert.Contains("has 1024 bits; at least 2048", refused.Message, StringComparison.Ordinal);
            Assert.Equal(3u, run.GoodbyeInTheClear());
            Assert.Empty(verifier.Asked);
        }

        SshCertificate weak = Certify(PeerKeys.Ed25519Host, PeerKeys.Rsa1024Host);
        HostKeyContext asked = await AskAsync(weak, TransportRun.Policy);
        Assert.Equal(2048, asked.MinimumRsaKeySize);
        Assert.Equal(
            HostCertificateProblem.AlgorithmNotAllowed,
            asked.CheckCertificate([PeerKeys.Rsa1024Host.PublicKey], _clock.GetUtcNow())
        );

        asked = await AskAsync(weak, TransportRun.Policy with { MinimumRsaKeySize = 1024 });
        Assert.Equal(HostCertificateProblem.None, asked.CheckCertificate([PeerKeys.Rsa1024Host.PublicKey], _clock.GetUtcNow()));
    }

    // Whoever has no key of the authority can still write a certificate that names it, with a signature of a kind that this
    // module leaves unchecked. Neither the check nor the log takes it for the authority's.
    [Fact(Timeout = 30_000)]
    public async Task A_signature_that_cannot_be_checked_vouches_for_nothing()
    {
        var logger = new TransportLogger(LogLevel.Debug);

        HostKeyContext asked = await AskAsync(Unverified(), TransportRun.Policy, logger);

        Assert.NotNull(asked.Certificate);
        Assert.False(asked.Certificate.IsSignatureVerified);
        Assert.Equal(
            HostCertificateProblem.AlgorithmNotAllowed,
            asked.CheckCertificate([PeerKeys.RsaHost.PublicKey], _clock.GetUtcNow())
        );
        string line = Assert.Single(logger.LinesAt(LogLevel.Debug), IsAboutCertificate);
        Assert.Contains("could not be verified", line, StringComparison.Ordinal);
        Assert.DoesNotContain("signed by", line, StringComparison.Ordinal);
    }

    [Theory(Timeout = 30_000)]
    [MemberData(nameof(RefusedRows))]
    public async Task What_is_no_certificate_or_not_the_hosts_ends_the_connect_before_anybody_is_asked(string shows)
    {
        Row row = Refused[shows]();
        var verifier = new TransportVerifier();
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            HostKeys = [PeerKeys.Ed25519Host],
            HostCertificates = [Certify(PeerKeys.Ed25519Host)],
            HostKeyAlgorithms = [row.Offers],
            Outgoing = payload => payload.Span[0] == SshMessage.KexReply ? [Replaced(payload.ToArray(), row)] : [payload],
        };
        await using var run = new TransportRun(_clock, server)
        {
            Verifier = verifier,
            Limits = RemoteLimits.Default with { MaxCertificateEntries = 2 },
        };

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.ConnectAsync());

        Assert.Contains(row.Says, breach.Message, StringComparison.Ordinal);
        Assert.Equal(TransportRun.Endpoint, breach.Endpoint);
        Assert.Equal(row.Reason, (breach.InnerException as SshKeyException)?.Reason);

        // SSH_DISCONNECT_KEY_EXCHANGE_FAILED.
        Assert.Equal(3u, run.GoodbyeInTheClear());
        Assert.Empty(verifier.Asked);
    }

    // Both signatures are right ones of the host's key over the exchange. The one that was not agreed on is refused all the same:
    // else whoever sits between the two sides could choose the weaker one.
    [Theory(Timeout = 30_000)]
    [InlineData(RsaSha512Certificate, SshSignatureAlgorithm.RsaSha512, true)]
    [InlineData(RsaSha512Certificate, SshSignatureAlgorithm.RsaSha256, false)]
    [InlineData(RsaSha256Certificate, SshSignatureAlgorithm.RsaSha256, true)]
    [InlineData(RsaSha256Certificate, SshSignatureAlgorithm.RsaSha512, false)]
    public async Task The_host_proves_itself_with_the_algorithm_that_was_agreed_on(
        string agreed,
        SshSignatureAlgorithm signsWith,
        bool goesOn
    )
    {
        SshServerPeer? peer = null;
        var row = new Row
        {
            Says = "signature over the key exchange does not hold",
            Signature = _ => PeerKeys.RsaHost.Sign(signsWith, peer!.SessionId.Span),
        };
        var verifier = new TransportVerifier();
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            HostKeys = [PeerKeys.RsaHost],
            HostCertificates = [Certify(PeerKeys.RsaHost)],
            HostKeyAlgorithms = [agreed],
            Outgoing = payload => payload.Span[0] == SshMessage.KexReply ? [Replaced(payload.ToArray(), row)] : [payload],
        };
        await using var run = new TransportRun(_clock, server) { Verifier = verifier };
        peer = run.Peer;

        if (goesOn)
        {
            await run.LogInAsync();
            Assert.True(run.Transport.Info.Agreement.IsHostCertificate);
            await run.EndAsync();
            return;
        }

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.ConnectAsync());

        Assert.Contains(row.Says, breach.Message, StringComparison.Ordinal);
        Assert.Equal(3u, run.GoodbyeInTheClear());
        Assert.Empty(verifier.Asked);
    }

    // The same for a host without a certificate, which makes rsa-sha2-256 whatever was agreed on, and says so.
    [Theory(Timeout = 30_000)]
    [InlineData("rsa-sha2-256", true)]
    [InlineData("rsa-sha2-512", false)]
    public async Task A_proof_by_another_algorithm_than_was_agreed_on_is_none(string agreed, bool isRight)
    {
        using SshPrivateKey key = SshPrivateKey.FromMaterial(new SignsWithSha256(PeerKeys.RsaHost), "");
        var row = new Row { Says = "", Signature = static signature => WithName("rsa-sha2-256", signature) };
        var verifier = new TransportVerifier();
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            HostKeys = [key],
            HostKeyAlgorithms = [agreed],
            Outgoing = payload => payload.Span[0] == SshMessage.KexReply ? [Replaced(payload.ToArray(), row)] : [payload],
        };
        await using var run = new TransportRun(_clock, server) { Verifier = verifier };

        if (isRight)
        {
            await run.LogInAsync();
            Assert.Equal(key.PublicKey, Assert.Single(verifier.Asked).Key);
            await run.EndAsync();
            return;
        }

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.ConnectAsync());

        Assert.Contains("signature over the key exchange does not hold", breach.Message, StringComparison.Ordinal);
        Assert.Equal(3u, run.GoodbyeInTheClear());
        Assert.Empty(verifier.Asked);
    }

    // A verifier knows the host by an alias, or has forgotten to look at the name: it takes any host of the authority then, and
    // the log is where somebody can see it.
    [Theory(Timeout = 30_000)]
    [InlineData("other.test\nforged", "\"other.test\\nforged\"")]
    [InlineData("", "no host")]
    [InlineData("peer.test", null)]
    public async Task A_certificate_of_another_name_that_the_verifier_accepts_is_said_once(string principal, string? names)
    {
        SshCertificate certificate = new CertificateBuilder(PeerKeys.Ed25519Host.PublicKey, Authority)
        {
            Role = 2,
            Principals = principal.Length == 0 ? [] : [principal],
        }.Certificate();
        var logger = new TransportLogger(LogLevel.Information);
        await using var run = new TransportRun(_clock, Server(PeerKeys.Ed25519Host, certificate, Ed25519Certificate))
        {
            Verifier = new TransportVerifier { Judge = static (_, _) => ValueTask.FromResult(HostKeyDecision.AcceptCertificate) },
            Logger = logger,
        };

        await run.LogInAsync();
        await run.Peer.RekeyAsync().WaitAsync(Token);
        await run.EndAsync();

        string[] said =
        [
            .. logger.LinesAt(LogLevel.Information).Where(line => line.Contains("does not name it", StringComparison.Ordinal)),
        ];
        string[] expected = names is null
            ? []
            : [$"The verifier has accepted a certificate for peer.test:22 that does not name it: it names {names}."];
        Assert.Equal(expected, said);
    }

    // The certificate was judged when the connection was made. One that runs out while the connection is up does not end it.
    [Fact(Timeout = 30_000)]
    public async Task New_keys_do_not_judge_the_certificate_again()
    {
        DateTimeOffset end = _clock.GetUtcNow().AddMinutes(1);
        SshCertificate certificate = new CertificateBuilder(PeerKeys.Ed25519Host.PublicKey, Authority)
        {
            Role = 2,
            Principals = [TransportRun.Endpoint.Host],
            ValidBefore = (ulong)end.ToUnixTimeSeconds(),
        }.Certificate();
        TransportVerifier verifier = TrustsAuthority();
        await using var run = new TransportRun(_clock, Server(PeerKeys.Ed25519Host, certificate, Ed25519Certificate))
        {
            Verifier = verifier,
        };
        await run.LogInAsync();
        SshTransportInfo info = run.Transport.Info;

        _clock.Advance(TimeSpan.FromMinutes(2));
        HostKeyContext asked = Assert.Single(verifier.Asked);
        Assert.Equal(HostCertificateProblem.Expired, asked.CheckCertificate([Authority.PublicKey], _clock.GetUtcNow()));
        await run.Peer.RekeyAsync().WaitAsync(Token);
        await run.RoundTripAsync();
        run.Transport.RequestRekey();
        await run.RoundTripAsync();

        Assert.Single(verifier.Asked);
        Assert.Same(info, run.Transport.Info);
        await run.EndAsync();
    }

    // Nobody is asked again, so what is shown has to be what was accepted, byte for byte. A certificate that is better than the
    // first one is another one too.
    [Theory(Timeout = 30_000)]
    [InlineData("a certificate", "another certificate over the key", "another host certificate")]
    [InlineData("a certificate", "the key alone", "showed the same host key without its certificate")]
    [InlineData("the key alone", "a certificate", "showed a certificate over the host key that it had shown alone")]
    public async Task Anything_else_than_what_was_accepted_ends_the_connection_at_new_keys(
        string first,
        string later,
        string says
    )
    {
        SshCertificate accepted = Certify(PeerKeys.Ed25519Host);
        TransportVerifier verifier = TrustsAuthority(orKey: true);
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            HostKeys = [PeerKeys.Ed25519Host],
            HostCertificates = first == "a certificate" ? [accepted] : [],
        };
        await using var run = new TransportRun(_clock, server) { Verifier = verifier };
        await run.LogInAsync();
        await run.Peer.ReceivedAsync(SshMessage.NewKeys, Token);
        run.Peer.HostCertificates = later switch
        {
            "another certificate over the key" => [Certify(PeerKeys.Ed25519Host, serial: 2)],
            "a certificate" => [accepted],
            _ => [],
        };

        // An exchange that is not refused ends well, and the connection goes on.
        await Assert.ThrowsAnyAsync<IOException>(() => run.Peer.RekeyAsync());

        SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() => run.Transport.Closed);
        Assert.Contains(says, refused.Message, StringComparison.Ordinal);
        Assert.Equal(PeerKeys.Ed25519Host.PublicKey, refused.Context.Key);
        Assert.Equal(later != "the key alone", refused.Context.Certificate is not null);
        Assert.Null(refused.Status);
        Assert.True(refused.IsDuringConnection);
        Assert.Equal(SshSignatureAlgorithm.Ed25519, refused.Context.HostKeyAlgorithm);
        Assert.Single(verifier.Asked);
        await RequireOldKeysAsync(run, 9);
    }

    // Another key is what an attack looks like, whatever comes with it: the authority that has signed it may be the right one.
    [Theory(Timeout = 30_000)]
    [InlineData(true, true, "another host certificate")]
    [InlineData(true, false, "another host key")]
    [InlineData(false, true, "another host key, in a certificate")]
    [InlineData(false, false, "another host key")]
    public async Task Another_key_at_new_keys_is_a_changed_one_with_a_certificate_or_without(
        bool hadCertificate,
        bool hasCertificate,
        string says
    )
    {
        TransportVerifier verifier = TrustsAuthority(orKey: true);
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            HostKeys = [PeerKeys.Ed25519Host],
            HostCertificates = hadCertificate ? [Certify(PeerKeys.Ed25519Host)] : [],
        };
        await using var run = new TransportRun(_clock, server) { Verifier = verifier };
        await run.LogInAsync();
        Assert.Equal(hadCertificate, run.Transport.Info.HostCertificate is not null);
        await run.Peer.ReceivedAsync(SshMessage.NewKeys, Token);
        run.Peer.HostKeys = [PeerKeys.OtherEd25519Host];
        run.Peer.HostCertificates = hasCertificate ? [Certify(PeerKeys.OtherEd25519Host)] : [];

        await Assert.ThrowsAnyAsync<IOException>(() => run.Peer.RekeyAsync());

        SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() => run.Transport.Closed);
        Assert.Equal(HostKeyStatus.Changed, refused.Status);
        Assert.True(refused.IsDuringConnection);
        Assert.Empty(refused.KnownKeys);
        Assert.Equal(SshSignatureAlgorithm.Ed25519, refused.Context.HostKeyAlgorithm);
        Assert.Contains(says, refused.Message, StringComparison.Ordinal);
        Assert.Contains(PeerKeys.OtherEd25519Host.PublicKey.Fingerprint, refused.Message, StringComparison.Ordinal);
        Assert.Equal(PeerKeys.OtherEd25519Host.PublicKey, refused.Context.Key);
        Assert.Equal(hasCertificate, refused.Context.Certificate is not null);
        Assert.Single(verifier.Asked);
        await RequireOldKeysAsync(run, 9);
    }

    // The first exchange was right. What comes in place of the certificate at the second one is a breach of the protocol, as it
    // is at the first, and no question of trust: there is no key to name. That it is the host's own key, or a certificate that the
    // authority did sign, is no excuse.
    [Theory(Timeout = 30_000)]
    [InlineData("a signature that does not hold", SshKeyError.Malformed)]
    [InlineData("half a certificate", SshKeyError.Malformed)]
    [InlineData("more principals than the limit", SshKeyError.TooLarge)]
    [InlineData("the key alone", null)]
    [InlineData("another certificate over the same key than it signed", null)]
    public async Task A_damaged_certificate_at_new_keys_ends_the_connection(string shows, SshKeyError? reason)
    {
        Row row = Refused[shows]();
        TransportVerifier verifier = TrustsAuthority();
        int replies = 0;
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            HostKeys = [PeerKeys.Ed25519Host],
            HostCertificates = [Certify(PeerKeys.Ed25519Host)],
            Outgoing = payload =>
                payload.Span[0] == SshMessage.KexReply && ++replies == 3 ? [Replaced(payload.ToArray(), row)] : [payload],
        };
        await using var run = new TransportRun(_clock, server)
        {
            Verifier = verifier,
            Limits = RemoteLimits.Default with { MaxCertificateEntries = 2 },
        };
        await run.LogInAsync();
        await run.Peer.ReceivedAsync(SshMessage.NewKeys, Token);

        // The certificate as it was goes on.
        await run.Peer.RekeyAsync();
        await run.Peer.ReceivedAsync(SshMessage.NewKeys, Token);
        await Assert.ThrowsAnyAsync<IOException>(() => run.Peer.RekeyAsync());

        RemoteProtocolException breach = await Assert.ThrowsAsync<RemoteProtocolException>(() => run.Transport.Closed);
        Assert.Contains(row.Says, breach.Message, StringComparison.Ordinal);
        Assert.Equal(reason, (breach.InnerException as SshKeyException)?.Reason);
        Assert.Equal(TransportRun.Endpoint, breach.Endpoint);
        Assert.Single(verifier.Asked);
        await RequireOldKeysAsync(run, 3);
    }

    // The key id is whatever the authority wrote, and the log is where a line of its own would be believed.
    [Fact(Timeout = 30_000)]
    public async Task The_log_says_what_the_certificate_says_and_who_signed_it()
    {
        SshCertificate bounded = new CertificateBuilder(PeerKeys.Ed25519Host.PublicKey, Authority)
        {
            Role = 2,
            Principals = [TransportRun.Endpoint.Host],
            Serial = ulong.MaxValue,
            KeyId = "web\n2026-01-01 forged \u001b[2J",
            ValidAfter = (ulong)new DateTimeOffset(2026, 10, 15, 6, 30, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
            ValidBefore = (ulong)new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero).ToUnixTimeSeconds(),
        }.Certificate();
        var logger = new TransportLogger(LogLevel.Debug);
        await AskAsync(bounded, TransportRun.Policy, logger);
        await AskAsync(Certify(PeerKeys.Ed25519Host), TransportRun.Policy, logger);

        string[] lines = [.. logger.LinesAt(LogLevel.Debug).Where(IsAboutCertificate)];
        Assert.Equal(2, lines.Length);
        Assert.Contains("peer.test:22", lines[0], StringComparison.Ordinal);
        Assert.Contains($"signed by ecdsa-sha2-nistp256 {Authority.PublicKey.Fingerprint}", lines[0], StringComparison.Ordinal);
        Assert.Contains("\"web\\n2026-01-01 forged \\u001B[2J\"", lines[0], StringComparison.Ordinal);
        Assert.Contains("serial 18446744073709551615", lines[0], StringComparison.Ordinal);
        Assert.Contains("from 2026-10-15 06:30:00Z to 2027-01-02 03:04:05Z", lines[0], StringComparison.Ordinal);
        Assert.Contains("\"test\"", lines[1], StringComparison.Ordinal);
        Assert.Contains("serial 1,", lines[1], StringComparison.Ordinal);
        Assert.Contains("from always to forever", lines[1], StringComparison.Ordinal);

        // The name that was agreed on, and not that of the signature.
        string[] connected =
        [
            .. logger.LinesAt(LogLevel.Information).Where(static line => line.StartsWith("Connected", StringComparison.Ordinal)),
        ];
        Assert.Equal(2, connected.Length);
        Assert.All(connected, static line => Assert.Contains($" {Ed25519Certificate},", line, StringComparison.Ordinal));
    }

    // The announcement comes behind the first NEWKEYS, and a server that has no other sends an EXT_INFO for it alone.
    [Theory(Timeout = 30_000)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public async Task A_server_announces_that_it_takes_logins_bound_to_its_host_key(
        bool isAnnounced,
        bool hasAlgorithms,
        bool forwardsAgent
    )
    {
        var server = new SshServerPeerOptions
        {
            Time = _clock,
            AnnouncesHostBound = isAnnounced,
            AnnouncesAgentForward = forwardsAgent,
            SignatureAlgorithms = hasAlgorithms ? ["ssh-ed25519"] : null,
        };
        await using var run = new TransportRun(_clock, server);

        await run.LogInAsync();

        Assert.Equal(isAnnounced, run.Transport.Extensions.HostBoundPublicKey);
        Assert.Equal(hasAlgorithms, run.Transport.Extensions.SignatureAlgorithms is not null);
        Assert.Equal(forwardsAgent, run.Transport.Extensions.AgentForward);
        await run.EndAsync();
    }

    // A server that has this certificate and offers it under this one name.
    private SshServerPeerOptions Server(SshPrivateKey key, SshCertificate certificate, string name) =>
        new()
        {
            Time = _clock,
            HostKeys = [key],
            HostCertificates = [certificate],
            HostKeyAlgorithms = [name],
        };

    // As a known_hosts file with a line for the authority judges, with a line for the key as well where that is asked for.
    private TransportVerifier TrustsAuthority(bool orKey = false) =>
        new()
        {
            KeyTypes = static _ => ValueTask.FromResult(SshCertificate.KeyTypes),
            Judge = (context, _) =>
                ValueTask.FromResult(
                    context.CheckCertificate([Authority.PublicKey], _clock.GetUtcNow()) == HostCertificateProblem.None
                        ? HostKeyDecision.AcceptCertificate
                    : orKey ? HostKeyDecision.Accept
                    : HostKeyDecision.Reject
                ),
        };

    // This side has sent no NEWKEYS for the exchange that it refused, and has said why it leaves. The test has taken those of the
    // exchanges before.
    private static async Task RequireOldKeysAsync(TransportRun run, uint reason)
    {
        await Assert.ThrowsAsync<EndOfStreamException>(() => run.Peer.ReceivedAsync(SshMessage.NewKeys, Token));
        byte[] goodbye = await run.Peer.ReceivedAsync(SshMessage.Disconnect, Token);
        Assert.Equal(reason, TransportMessage.DisconnectCode(goodbye));
    }

    // What the verifier is asked about a host that shows this certificate, over PeerKeys.Ed25519Host.
    private async Task<HostKeyContext> AskAsync(SshCertificate certificate, SshAlgorithms policy, TransportLogger? logger = null)
    {
        var verifier = new TransportVerifier();
        await using var run = new TransportRun(_clock, Server(PeerKeys.Ed25519Host, certificate, Ed25519Certificate))
        {
            Verifier = verifier,
            Algorithms = policy,
            Logger = logger,
        };
        await run.LogInAsync();
        await run.EndAsync();
        return Assert.Single(verifier.Asked);
    }

    private static bool IsAboutCertificate(string line) => line.Contains("came in a certificate", StringComparison.Ordinal);

    private static SshPrivateKey KeyFor(SshSignatureAlgorithm algorithm) =>
        algorithm switch
        {
            SshSignatureAlgorithm.Ed25519 => PeerKeys.Ed25519Host,
            SshSignatureAlgorithm.EcdsaNistP256 => PeerKeys.EcdsaP256Host,
            SshSignatureAlgorithm.EcdsaNistP384 => PeerKeys.EcdsaP384Host,
            SshSignatureAlgorithm.EcdsaNistP521 => PeerKeys.EcdsaP521Host,
            SshSignatureAlgorithm.RsaSha512 or SshSignatureAlgorithm.RsaSha256 => PeerKeys.RsaHost,
            _ => SoftwareSecurityKey.Create(algorithm),
        };

    // A certificate for the host of these tests that is valid for ever.
    private static SshCertificate Certify(SshPrivateKey key, SshPrivateKey? authority = null, ulong serial = 1) =>
        new CertificateBuilder(key.PublicKey, authority ?? Authority)
        {
            Role = 2,
            Principals = [TransportRun.Endpoint.Host],
            Serial = serial,
        }.Certificate();

    // Names the authority RsaHost, over noise under the name of the signature that is made with SHA-1.
    private static SshCertificate Unverified()
    {
        byte[] noise = [.. Enumerable.Repeat((byte)0x5A, 256)];
        return SshCertificate.FromBlob(
            new CertificateBuilder(PeerKeys.Ed25519Host.PublicKey, PeerKeys.RsaHost)
            {
                Role = 2,
                Principals = [TransportRun.Endpoint.Host],
                Field = (name, content) => name == "signature" ? Signature("ssh-rsa", noise) : content,
            }.Blob()
        );
    }

    private static Row Shows(byte[] hostKey, SshKeyError? reason = null) =>
        new()
        {
            Says = "The server's host certificate was refused.",
            Reason = reason,
            HostKey = hostKey,
        };

    // A certificate of an Ed25519 authority with one field changed, behind which the authority signs what stands there.
    private static byte[] Changed(string field, Func<byte[], byte[]> change) =>
        new CertificateBuilder(PeerKeys.Ed25519Host.PublicKey, PeerKeys.OtherEd25519Host)
        {
            Role = 2,
            Principals = [TransportRun.Endpoint.Host],
            Field = (name, content) => name == field ? change(content) : content,
        }.Blob();

    private static byte[] SignatureNamed(string name) => Changed("signature", signature => WithName(name, signature));

    private static byte[] LastBitFlipped(byte[] bytes) => [.. bytes[..^1], (byte)(bytes[^1] ^ 1)];

    // Both texts have one length, so that nothing else changes.
    private static byte[] Replaced(byte[] bytes, ReadOnlySpan<byte> text, ReadOnlySpan<byte> other)
    {
        other.CopyTo(bytes.AsSpan(bytes.AsSpan().IndexOf(text), text.Length));
        return bytes;
    }

    // The reply with what the row has instead: string K_S, string Q_S, string signature (RFC 5656 section 4).
    private static ReadOnlyMemory<byte> Replaced(byte[] reply, Row row)
    {
        var reader = new WireReader(reply, "The reply");
        byte number = reader.ReadByte();
        byte[] hostKey = reader.ReadString().ToArray();
        byte[] value = reader.ReadString().ToArray();
        byte[] signature = reader.ReadString().ToArray();
        return TransportMessage.Of(
            number,
            message =>
            {
                message.WriteString(row.HostKey ?? hostKey);
                message.WriteString(value);
                message.WriteString(row.Signature is null ? signature : row.Signature(signature));
            }
        );
    }

    private static byte[] WithName(string name, byte[] signature)
    {
        var reader = new WireReader(signature, "The signature");
        _ = reader.ReadString();
        return Signature(name, reader.ReadString());
    }

    // string name, string signature.
    private static byte[] Signature(string name, ReadOnlySpan<byte> value)
    {
        using var signature = new WireBuffer();
        signature.WriteText(name);
        signature.WriteString(value);
        return signature.Span.ToArray();
    }

    // Signs with rsa-sha2-256 whatever it is asked for. The key stays the test's.
    private sealed class SignsWithSha256(SshPrivateKey key) : SshPrivateKeyMaterial(key.PublicKey)
    {
        public override void Sign(SshSignatureAlgorithm algorithm, ReadOnlySpan<byte> data, WireBuffer blob)
        {
            // The name in front is not this class's to write.
            var signature = new WireReader(key.Sign(SshSignatureAlgorithm.RsaSha256, data), "The signature");
            _ = signature.ReadString();
            blob.WriteBytes(signature.ReadBytes(signature.Remaining));
        }

        public override void Dispose() { }
    }

    // What the message of the exception holds, the name that the server offers, and what its reply has in place of its own.
    private sealed record Row
    {
        public required string Says { get; init; }

        public SshKeyError? Reason { get; init; }

        public string Offers { get; init; } = Ed25519Certificate;

        public byte[]? HostKey { get; init; }

        public Func<byte[], byte[]>? Signature { get; init; }
    }
}
