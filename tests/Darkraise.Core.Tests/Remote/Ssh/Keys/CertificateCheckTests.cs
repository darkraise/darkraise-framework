using Darkraise.Remote;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Keys;

// Whom a host's certificate vouches for. HostKeyContext.CheckCertificate alone answers it, and it names the first problem in the
// order of the enum, so that a person who is asked learns of the gravest.
public sealed class CertificateCheckTests
{
    private static readonly SshPublicKey Key = SshPublicKey.Parse(OpenSshKey.Ed25519.Line);
    private static readonly SshPrivateKey Authority = PeerKeys.Ed25519Host;
    private static readonly SshPublicKey[] Trusted = [PeerKeys.OtherEd25519Host.PublicKey, Authority.PublicKey];
    private static readonly RemoteEndpoint Endpoint = new("web1.example.org", 2222);

    // The time of each check here, but where a test is about it.
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly ulong NowSeconds = (ulong)Now.ToUnixTimeSeconds();

    [Fact]
    public void An_authority_vouches_for_the_key_of_a_host()
    {
        HostKeyContext context = Context(HostCertificate());
        Assert.Equal(HostCertificateProblem.None, context.CheckCertificate(Trusted, Now));

        // The certificate as ssh-keygen signs one, for a host it names by a pattern.
        SshCertificate sample = SshCertificate.Parse(OpenSshCertificate.P256.Line);
        var host = new HostKeyContext(new RemoteEndpoint("mail.example.net", 22), sample.Key) { Certificate = sample };
        Assert.Equal(HostCertificateProblem.None, host.CheckCertificate([sample.Authority], Now));
        Assert.Equal(HostCertificateProblem.UntrustedAuthority, host.CheckCertificate(Trusted, Now));
    }

    // Each certificate has the problem of its row and every one behind it.
    [Fact]
    public void The_first_problem_there_is_is_named()
    {
        SshPublicKey otherKey = SshPublicKey.Parse(OpenSshKey.P256.Line);
        SshPublicKey[] none = [];
        SshSignatureAlgorithm[] rsaAlone = [SshSignatureAlgorithm.RsaSha512];
        (HostCertificateProblem Expected, HostKeyContext Context, SshPublicKey[] Authorities)[] rows =
        [
            (HostCertificateProblem.Missing, new HostKeyContext(Endpoint, Key) { AuthoritySignatures = rsaAlone }, none),
            (
                HostCertificateProblem.Missing,
                Context(Broken(role: 1, startsIn: 60), otherKey) with
                {
                    AuthoritySignatures = rsaAlone,
                },
                none
            ),
            (
                HostCertificateProblem.UntrustedAuthority,
                Context(Broken(role: 1, startsIn: 60)) with
                {
                    AuthoritySignatures = rsaAlone,
                },
                none
            ),
            (
                HostCertificateProblem.AlgorithmNotAllowed,
                Context(Broken(role: 1, startsIn: 60)) with
                {
                    AuthoritySignatures = rsaAlone,
                },
                Trusted
            ),
            (HostCertificateProblem.NotForHosts, Context(Broken(role: 1, startsIn: 60)), Trusted),
            (HostCertificateProblem.NotYetValid, Context(Broken(role: 2, startsIn: 60)), Trusted),
            (HostCertificateProblem.Expired, Context(Broken(role: 2, startsIn: -60)), Trusted),
            (HostCertificateProblem.WrongHost, Context(Certificate(["db1.example.org"], hasOption: true)), Trusted),
            (HostCertificateProblem.CriticalOption, Context(Certificate(["web1.example.org"], hasOption: true)), Trusted),
            (HostCertificateProblem.None, Context(Certificate(["web1.example.org"], hasOption: false)), Trusted),
        ];

        List<string> wrong = [];
        foreach ((HostCertificateProblem expected, HostKeyContext context, SshPublicKey[] authorities) in rows)
        {
            HostCertificateProblem found = context.CheckCertificate(authorities, Now);
            if (found != expected)
            {
                wrong.Add($"{expected} was reported as {found}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));

        // The rows go through all of them in the order in which the enum has them.
        Assert.Equal(
            Enum.GetValues<HostCertificateProblem>().Where(problem => problem != HostCertificateProblem.None),
            rows.Select(row => row.Expected).Where(problem => problem != HostCertificateProblem.None).Distinct()
        );
        Assert.Equal(0, (int)HostCertificateProblem.None);
    }

    [Fact]
    public void A_certificate_is_valid_from_its_first_moment_until_its_last_but_not_at_it()
    {
        SshCertificate certificate = new CertificateBuilder(Key, Authority)
        {
            Role = 2,
            Principals = ["*"],
            ValidAfter = NowSeconds,
            ValidBefore = NowSeconds + 60,
        }.Certificate();
        HostKeyContext context = Context(certificate);
        DateTimeOffset end = Now.AddSeconds(60);
        (DateTimeOffset Time, HostCertificateProblem Expected)[] rows =
        [
            (DateTimeOffset.MinValue, HostCertificateProblem.NotYetValid),
            (Now.AddTicks(-1), HostCertificateProblem.NotYetValid),
            (Now, HostCertificateProblem.None),
            (Now.ToOffset(TimeSpan.FromHours(-11)), HostCertificateProblem.None),
            (end.AddTicks(-1), HostCertificateProblem.None),
            (end, HostCertificateProblem.Expired),
            (end.ToOffset(TimeSpan.FromHours(14)), HostCertificateProblem.Expired),
            (DateTimeOffset.MaxValue, HostCertificateProblem.Expired),
        ];
        foreach ((DateTimeOffset time, HostCertificateProblem expected) in rows)
        {
            Assert.Equal((time, expected), (time, context.CheckCertificate(Trusted, time)));
        }

        // Without a bound there is no time at which it is not valid.
        HostKeyContext always = Context(HostCertificate());
        Assert.Equal(HostCertificateProblem.None, always.CheckCertificate(Trusted, DateTimeOffset.MinValue));
        Assert.Equal(HostCertificateProblem.None, always.CheckCertificate(Trusted, DateTimeOffset.MaxValue));
    }

    [Fact]
    public void A_principal_is_one_pattern_for_the_name_or_the_address_of_the_host()
    {
        (string Host, string[] Principals, bool IsNamed)[] rows =
        [
            ("example.org", ["example.org"], true),
            ("EXAMPLE.org", ["example.ORG"], true),
            ("example.org", ["other.org", "example.org"], true),
            ("example.org", [], false),
            ("example.org", [""], false),
            ("example.org", ["example.or"], false),
            ("example.org", ["example.org."], false),
            ("example.org", [" example.org"], false),
            ("a.example.org", ["*.example.org"], true),
            ("a.b.example.org", ["*.example.org"], true),
            ("example.org", ["*.example.org"], false),
            ("example.org.evil.net", ["*.example.org"], false),
            ("web1.example.org", ["web?.example.org"], true),
            ("web10.example.org", ["web?.example.org"], false),
            ("example.org", ["*"], true),
            ("192.0.2.1", ["*"], true),
            // No list, no negation, no port and no file name: it is one pattern.
            ("example.org", ["other.org,example.org"], false),
            ("other.org", ["!example.org"], false),
            ("example.org", ["!example.org", "example.org"], true),
            ("example.org", ["example.org:2222"], false),
            ("example.org", ["[example.org]:2222"], false),
            // An address as .NET writes it, however the application did.
            ("192.0.2.1", ["192.0.2.1"], true),
            ("192.0.2.1", ["192.0.2.*"], true),
            ("127.1", ["127.0.0.1"], true),
            ("127.1", ["127.1"], false),
            ("2001:DB8:0:0::1", ["2001:db8::1"], true),
            ("[2001:db8::1]", ["2001:db8::1"], true),
            ("[2001:db8::1]", ["[2001:db8::1]"], false),
            ("2001:db8::1", ["2001:DB8::1"], true),
            ("2001:db8::1", ["2001:db8:0::1"], false),
            ("fe80::1%7", ["fe80::1%7"], true),
            ("[fe80:0::1%7]", ["fe80::1%7"], true),
            ("fe80::1%7", ["fe80::1"], false),
        ];

        List<string> wrong = [];
        foreach ((string host, string[] principals, bool isNamed) in rows)
        {
            HostKeyContext context = Context(Certificate(principals, hasOption: false)) with
            {
                Endpoint = new RemoteEndpoint(host, 2222),
            };
            HostCertificateProblem found = context.CheckCertificate(Trusted, Now);
            if (found != (isNamed ? HostCertificateProblem.None : HostCertificateProblem.WrongHost))
            {
                wrong.Add($"{host} for {string.Join(" and ", principals)}: {found}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void An_RSA_authority_needs_as_long_a_key_as_any_other_RSA_key_of_the_connection()
    {
        SshPublicKey small = PeerKeys.Rsa1024Host.PublicKey;
        SshCertificate certificate = new CertificateBuilder(Key, PeerKeys.Rsa1024Host)
        {
            Role = 2,
            Principals = ["*"],
        }.Certificate();
        HostKeyContext context = Context(certificate);

        Assert.True(certificate.IsSignatureVerified);
        Assert.Equal(HostCertificateProblem.AlgorithmNotAllowed, context.CheckCertificate([small], Now));
        Assert.Equal(
            HostCertificateProblem.None,
            (context with { MinimumRsaKeySize = small.KeySize }).CheckCertificate([small], Now)
        );
        Assert.Equal(
            HostCertificateProblem.AlgorithmNotAllowed,
            (context with { MinimumRsaKeySize = small.KeySize + 1 }).CheckCertificate([small], Now)
        );

        // It is a matter of RSA alone: the key of an Ed25519 authority has 256 bits.
        HostKeyContext ed25519 = Context(HostCertificate()) with
        {
            MinimumRsaKeySize = 16_384,
        };
        Assert.Equal(HostCertificateProblem.None, ed25519.CheckCertificate(Trusted, Now));
    }

    // The way it was signed counts and not what the authority's key could have made.
    [Fact]
    public void The_authority_signs_with_an_algorithm_of_the_connection()
    {
        SshPublicKey rsa = PeerKeys.RsaHost.PublicKey;
        foreach (SshSignatureAlgorithm algorithm in new[] { SshSignatureAlgorithm.RsaSha512, SshSignatureAlgorithm.RsaSha256 })
        {
            SshCertificate certificate = new CertificateBuilder(Key, PeerKeys.RsaHost)
            {
                Role = 2,
                Principals = ["*"],
                SignsWith = algorithm,
            }.Certificate();
            HostKeyContext context = Context(certificate) with { AuthoritySignatures = [SshSignatureAlgorithm.RsaSha512] };

            HostCertificateProblem expected =
                algorithm == SshSignatureAlgorithm.RsaSha512
                    ? HostCertificateProblem.None
                    : HostCertificateProblem.AlgorithmNotAllowed;
            Assert.Equal((algorithm, expected), (algorithm, context.CheckCertificate([rsa], Now)));
            Assert.Equal(HostCertificateProblem.None, Context(certificate).CheckCertificate([rsa], Now));
        }
    }

    // Anybody can write a certificate that names a trusted authority under a signature that nobody here can check.
    [Fact]
    public void An_unverified_certificate_vouches_for_nobody()
    {
        byte[] withSha1 = [.. KeyWire.Text("ssh-rsa"), .. KeyWire.Field(new byte[256])];
        SshCertificate forged = new CertificateBuilder(Key, PeerKeys.RsaHost)
        {
            Role = 2,
            Principals = ["*"],
            Field = (name, value) => name == "signature" ? withSha1 : value,
        }.Certificate();
        Assert.False(forged.IsSignatureVerified);
        Assert.Equal(
            HostCertificateProblem.AlgorithmNotAllowed,
            Context(forged).CheckCertificate([PeerKeys.RsaHost.PublicKey], Now)
        );

        // Nor does one whose signature is right and was not looked at.
        SshCertificate unread = SshCertificate.ReadUnverified(HostCertificate().Blob.Span, RemoteLimits.Default);
        Assert.Equal(HostCertificateProblem.AlgorithmNotAllowed, Context(unread).CheckCertificate(Trusted, Now));
    }

    // The device signs without a touch when it was set up so, and OpenSSH takes that from an authority.
    [Fact]
    public void A_security_key_is_an_authority_too()
    {
        SshSignatureAlgorithm[] algorithms =
        [
            SshSignatureAlgorithm.SecurityKeyEd25519,
            SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
        ];
        foreach (SshSignatureAlgorithm algorithm in algorithms)
        {
            using SshPrivateKey authority = SoftwareSecurityKey.Create(algorithm, flags: 0);
            SshCertificate certificate = new CertificateBuilder(Key, authority) { Role = 2, Principals = ["*"] }.Certificate();
            HostKeyContext context = Context(certificate);
            Assert.Equal(
                (algorithm, HostCertificateProblem.None),
                (algorithm, context.CheckCertificate([authority.PublicKey], Now))
            );

            // Another application of the same key pair is another authority.
            using SshPrivateKey other = SoftwareSecurityKey.Create(algorithm, application: "ssh:other");
            Assert.Equal(HostCertificateProblem.UntrustedAuthority, context.CheckCertificate([other.PublicKey], Now));
        }
    }

    [Fact]
    public void The_authorities_are_needed()
    {
        var bare = new HostKeyContext(Endpoint, Key);
        ArgumentNullException error = Assert.Throws<ArgumentNullException>(() => bare.CheckCertificate(null!, Now));
        Assert.Equal("authorities", error.ParamName);
    }

    private static HostKeyContext Context(SshCertificate certificate, SshPublicKey? key = null) =>
        new(Endpoint, key ?? Key) { Certificate = certificate };

    // One that is right in everything.
    private static SshCertificate HostCertificate() => Certificate([Endpoint.Host], hasOption: false);

    private static SshCertificate Certificate(string[] principals, bool hasOption) =>
        new CertificateBuilder(Key, Authority)
        {
            Role = 2,
            Principals = principals,
            CriticalOptions = hasOption ? [("force-command", [])] : [],
        }.Certificate();

    // One for another host with an option, whose time is over. It starts so many seconds from now on.
    private static SshCertificate Broken(uint role, int startsIn) =>
        new CertificateBuilder(Key, Authority)
        {
            Role = role,
            Principals = ["db1.example.org"],
            CriticalOptions = [("force-command", [])],
            ValidAfter = (ulong)Now.AddSeconds(startsIn).ToUnixTimeSeconds(),
            ValidBefore = NowSeconds - 30,
        }.Certificate();
}
