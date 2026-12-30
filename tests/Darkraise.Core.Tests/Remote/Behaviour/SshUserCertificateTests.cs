using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// Certificates over the keys of a user. The host is told of an authority and of none of the keys, so a login that works was let
// in for what the authority says.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshUserCertificateTests
{
    // 14 November 2023.
    private const ulong Past = 1_700_000_000;

    // 2 October 2096.
    private const ulong Future = 4_000_000_000;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // An RSA key logs in twice, because its certificate goes by two algorithms. A certificate of an authority that the host was
    // not told of lets none of them in.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_certificate_over_each_type_of_key_logs_in(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using SshPrivateKey authority = AuthorizedLines.NewAuthority();
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, $"cert-authority {authority.PublicKey}");
        SshPrivateKey[] keys =
        [
            PeerKeys.Ed25519User,
            PeerKeys.EcdsaP256Host,
            PeerKeys.EcdsaP384Host,
            PeerKeys.EcdsaP521Host,
            PeerKeys.RsaUser,
        ];

        await EachOf.CheckAsync(
            keys.SelectMany(static key => key.PublicKey.SignatureAlgorithms)
                .Where(static algorithm => SshSignatureAlgorithms.ForCertificates.Contains(algorithm)),
            algorithm => LogInAsync(algorithm, keys.First(key => key.PublicKey.SignatureAlgorithms.Contains(algorithm)))
        );

        async Task LogInAsync(SshSignatureAlgorithm algorithm, SshPrivateKey key)
        {
            SshCertificate certificate = new CertificateBuilder(key.PublicKey, authority)
            {
                KeyId = SshAlgorithms.NameOf(algorithm),
                Principals = [announced.User],
            }.Certificate();
            SshConnectionOptions options = announced.ConnectOptions();
            options.Algorithms = SshAlgorithms.Modern with { UserCertificates = [algorithm] };
            options.Authentication = [new SshPublicKeyAuthentication(key) { Certificates = [certificate] }];

            await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

            SshAuthenticationAttempt accepted = Attempt(key, SshAuthenticationOutcome.Accepted) with
            {
                CertificateId = certificate.KeyId,
            };
            Assert.Equal(accepted, Assert.Single(connection.Info.AuthenticationAttempts));
            Assert.Equal(announced.User, await connection.AskAsync("whoami"));

            using SshPrivateKey stranger = AuthorizedLines.NewAuthority();
            SshCertificate unknown = new CertificateBuilder(key.PublicKey, stranger)
            {
                KeyId = "of a stranger",
                Principals = [announced.User],
            }.Certificate();
            options.Authentication = [new SshPublicKeyAuthentication(key) { Certificates = [unknown] }];
            SshAuthenticationException refused = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
                SshConnection.ConnectAsync(options, Token)
            );
            SshAuthenticationAttempt bare = Attempt(key, SshAuthenticationOutcome.Refused);
            Assert.Equal([bare with { CertificateId = unknown.KeyId }, bare], refused.Attempts);
        }
    }

    // It is as good as the others but for its time, and the one without an end is accepted. The key in it is offered next, which
    // nobody has authorized, and then the file.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task An_expired_certificate_is_refused_and_the_login_goes_on(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using SshPrivateKey authority = AuthorizedLines.NewAuthority();
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, $"cert-authority {authority.PublicKey}");
        SshPrivateKey key = PeerKeys.Ed25519User;
        SshCertificate expired = new CertificateBuilder(key.PublicKey, authority)
        {
            KeyId = "expired",
            Principals = [announced.User],
            ValidBefore = Past,
        }.Certificate();
        SshCertificate endless = new CertificateBuilder(key.PublicKey, authority)
        {
            KeyId = "endless",
            Principals = [announced.User],
        }.Certificate();
        ServerLog log = await ServerLog.FromNowAsync(own);
        SshConnectionOptions options = announced.ConnectOptions();
        options.Authentication = [new SshPublicKeyAuthentication(key) { Certificates = [expired] }, .. options.Authentication];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        SshAuthenticationAttempt refused = Attempt(key, SshAuthenticationOutcome.Refused);
        Assert.Collection(
            connection.Info.AuthenticationAttempts,
            certificate => Assert.Equal(refused with { CertificateId = "expired" }, certificate),
            itsKey => Assert.Equal(refused, itsKey),
            keyFile => Assert.Equal(SshAuthenticationOutcome.Accepted, keyFile.Outcome)
        );
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));
        await log.AssertSaysAsync("Certificate invalid: expired");
        await announced.AssertAcceptedAsync(
            new SshPublicKeyAuthentication(key) { Certificates = [endless] },
            Attempt(key, SshAuthenticationOutcome.Accepted) with
            {
                CertificateId = "endless",
            }
        );
    }

    // The key itself is known to the server, so it lets the user in after each certificate that it refuses. Each reason stands
    // alone: the certificate with that one thing put right is accepted. Nothing is logged about an authority that the server was
    // not told of.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task The_key_logs_in_after_a_certificate_that_the_server_refuses(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using SshPrivateKey authority = AuthorizedLines.NewAuthority();
        using SshPrivateKey stranger = AuthorizedLines.NewAuthority();
        using SshPrivateKey key = AuthorizedLines.NewKey();
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(
            own,
            $"cert-authority {authority.PublicKey}",
            key.PublicKey.ToString()
        );
        Dictionary<string, (Func<bool, CertificateBuilder> Make, string? Reason)> refusals = new()
        {
            ["not yet valid"] = (
                isRight => new(key.PublicKey, authority) { Principals = [announced.User], ValidAfter = isRight ? Past : Future },
                "Certificate invalid: not yet valid"
            ),
            ["for another user"] = (
                isRight => new(key.PublicKey, authority) { Principals = [isRight ? announced.User : "somebody"] },
                "Certificate invalid: name is not a listed principal"
            ),
            ["of an unknown authority"] = (
                isRight => new(key.PublicKey, isRight ? authority : stranger) { Principals = [announced.User] },
                null
            ),
            ["for nobody"] = (
                isRight => new(key.PublicKey, authority) { Principals = isRight ? [announced.User] : [] },
                "Certificate lacks principal list"
            ),
            ["from elsewhere"] = (
                isRight =>
                    new(key.PublicKey, authority)
                    {
                        Principals = [announced.User],
                        CriticalOptions = [("source-address", Text(isRight ? "0.0.0.0/0,::/0" : "192.0.2.0/24"))],
                    },
                "certificate but not from a permitted source address"
            ),
        };

        await EachOf.CheckAsync(refusals.Keys, CheckAsync);

        async Task CheckAsync(string name)
        {
            (Func<bool, CertificateBuilder> make, string? reason) = refusals[name];
            SshCertificate wrong = make(false).Certificate();
            SshCertificate right = make(true).Certificate();
            SshAuthenticationAttempt accepted = Attempt(key, SshAuthenticationOutcome.Accepted);
            SshAuthenticationAttempt[] expected =
            [
                accepted with
                {
                    CertificateId = wrong.KeyId,
                    Outcome = SshAuthenticationOutcome.Refused,
                },
                accepted,
            ];

            // This version takes a certificate without principals as one for everybody.
            if (name == "for nobody" && announced.Version == "8.9p1")
            {
                (expected, reason) = ([accepted with { CertificateId = wrong.KeyId }], null);
            }

            ServerLog log = await ServerLog.FromNowAsync(own);
            await announced.AssertAcceptedAsync(new SshPublicKeyAuthentication(key) { Certificates = [wrong] }, expected);
            if (reason is not null)
            {
                await log.AssertSaysAsync(reason);
            }

            await announced.AssertAcceptedAsync(
                new SshPublicKeyAuthentication(key) { Certificates = [right] },
                accepted with
                {
                    CertificateId = right.KeyId,
                }
            );
        }
    }

    // What `ssh-keygen -s` signed on the server is read as its `ssh-keygen -L` prints it, and logs in. One for another user does
    // not, over the same key and from the same authority.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_certificate_that_ssh_keygen_signed_logs_in(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using HostFolder folder = await HostFolder.MakeAsync(own);
        await folder.RunAsync(
            $"""
            export TZ=UTC
            ssh-keygen -q -t ed25519 -N '' -C "" -f authority
            for type in ed25519 ecdsa rsa; do
              ssh-keygen -q -t $type -N '' -C "" -f $type
              ssh-keygen -q -s authority -I "not for this user" -n somebody $type.pub
              mv $type-cert.pub $type-other.pub
              ssh-keygen -q -s authority -I "signed over $type" -z 42 -n {announced.User},somebody -V 20200101:20991231 $type.pub
              ssh-keygen -L -f $type-cert.pub > $type.printed
            done
            """
        );
        Dictionary<string, string> files = await folder.ReadAsync("*");
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(
            own,
            $"cert-authority {files["authority.pub"].TrimEnd()}"
        );

        await EachOf.CheckAsync(["ed25519", "ecdsa", "rsa"], CheckAsync);

        async Task CheckAsync(string type)
        {
            using SshPrivateKey key = SshPrivateKey.Parse(Encoding.UTF8.GetBytes(files[type]));
            SshCertificate certificate = SshCertificate.Parse(files[$"{type}-cert.pub"]);
            SshCertificate other = SshCertificate.Parse(files[$"{type}-other.pub"]);
            string[] printed = [.. files[$"{type}.printed"].Split('\n').Select(static line => line.Trim())];
            Assert.True(certificate.IsSignatureVerified);
            Assert.Equal(key.PublicKey, certificate.Key);
            Assert.Equal(42ul, certificate.Serial);
            Assert.Equal([announced.User, "somebody"], certificate.Principals);
            Assert.Contains($"Type: {SshSignatureAlgorithms.CertificateTypeOf(key.PublicKey.KeyType)} user certificate", printed);
            Assert.Contains(
                printed,
                line =>
                    line.StartsWith("Public key: ", StringComparison.Ordinal)
                    && line.EndsWith($" {certificate.Key.Fingerprint}", StringComparison.Ordinal)
            );
            Assert.Contains($"Signing CA: ED25519 {certificate.Authority.Fingerprint} (using ssh-ed25519)", printed);
            Assert.Contains($"Key ID: \"{certificate.KeyId}\"", printed);
            Assert.Contains($"Serial: {certificate.Serial}", printed);
            Assert.Contains(
                $"Valid: from {certificate.ValidAfter:yyyy-MM-ddTHH:mm:ss} to {certificate.ValidBefore:yyyy-MM-ddTHH:mm:ss}",
                printed
            );
            Assert.All(certificate.Principals, principal => Assert.Contains(principal, printed));

            ServerLog log = await ServerLog.FromNowAsync(own);
            SshAuthenticationAttempt refused = Attempt(key, SshAuthenticationOutcome.Refused);
            await announced.AssertRefusedAsync(
                new SshPublicKeyAuthentication(key) { Certificates = [other] },
                refused with
                {
                    CertificateId = "not for this user",
                },
                refused
            );
            await log.AssertSaysAsync("Certificate invalid: name is not a listed principal");
            await announced.AssertAcceptedAsync(
                new SshPublicKeyAuthentication(key) { Certificates = [certificate] },
                Attempt(key, SshAuthenticationOutcome.Accepted) with
                {
                    CertificateId = $"signed over {type}",
                }
            );
        }
    }

    // The login works, and whatever the client asks for, the server runs the command of the certificate.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.OpenSshIds), MemberType = typeof(AnnouncedServers))]
    public async Task The_server_runs_the_command_that_a_certificate_forces(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using SshPrivateKey authority = AuthorizedLines.NewAuthority();
        using SshPrivateKey key = AuthorizedLines.NewKey();
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(own, $"cert-authority {authority.PublicKey}");

        Assert.Equal(
            "forced in place of whoami",
            await AskAsync([("force-command", Text("echo \"forced in place of $SSH_ORIGINAL_COMMAND\""))])
        );
        Assert.Equal(announced.User, await AskAsync([]));

        async Task<string> AskAsync(IReadOnlyList<(string, byte[])> criticalOptions)
        {
            SshCertificate certificate = new CertificateBuilder(key.PublicKey, authority)
            {
                Principals = [announced.User],
                CriticalOptions = criticalOptions,
            }.Certificate();
            SshConnectionOptions options = announced.ConnectOptions();
            options.Authentication = [new SshPublicKeyAuthentication(key) { Certificates = [certificate] }];
            await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
            Assert.Equal(certificate.KeyId, Assert.Single(connection.Info.AuthenticationAttempts).CertificateId);
            return await connection.AskAsync("whoami");
        }
    }

    // Dropbear knows no certificates and refuses one of each algorithm, whose key it takes then. The same login at a server with
    // OpenSSH ends with the certificate.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task The_key_logs_in_where_no_certificate_is_known(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using SshPrivateKey authority = AuthorizedLines.NewAuthority();
        using SshPrivateKey own25519 = AuthorizedLines.NewKey();
        SshPrivateKey[] keys = [own25519, PeerKeys.EcdsaP256Host, PeerKeys.RsaUser];
        await using SshConnection own = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);
        await using AuthorizedLines authorized = await AuthorizedLines.AddAsync(
            own,
            [$"cert-authority {authority.PublicKey}", .. keys.Select(static key => key.PublicKey.ToString())]
        );

        await EachOf.CheckAsync(
            keys.Select(static key => key.PublicKey.KeyType),
            type =>
            {
                SshPrivateKey key = keys.First(key => key.PublicKey.KeyType == type);
                SshCertificate certificate = new CertificateBuilder(key.PublicKey, authority)
                {
                    Principals = [announced.User],
                }.Certificate();
                SshAuthenticationAttempt accepted = Attempt(key, SshAuthenticationOutcome.Accepted);
                SshAuthenticationAttempt shown = accepted with { CertificateId = certificate.KeyId };
                return announced.AssertAcceptedAsync(
                    new SshPublicKeyAuthentication(key) { Certificates = [certificate] },
                    announced.Software == "openssh"
                        ? [shown]
                        : [shown with { Outcome = SshAuthenticationOutcome.Refused }, accepted]
                );
            }
        );
    }

    // The value of a critical option is a string of its own.
    private static byte[] Text(string value)
    {
        using var text = new WireBuffer();
        text.WriteText(value);
        return text.Span.ToArray();
    }

    private static SshAuthenticationAttempt Attempt(SshPrivateKey key, SshAuthenticationOutcome outcome) =>
        new("publickey", key.PublicKey.Fingerprint, outcome);
}
