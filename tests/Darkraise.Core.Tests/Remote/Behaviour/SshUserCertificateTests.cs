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

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // An RSA key logs in twice, because its certificate goes by two algorithms.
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
            keys.SelectMany(static key => key.PublicKey.SignatureAlgorithms),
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
        }
    }

    // It is as good as the others but for its time. The key in it is offered next, which nobody has authorized, and then the file.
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
    }

    private static SshAuthenticationAttempt Attempt(SshPrivateKey key, SshAuthenticationOutcome outcome) =>
        new("publickey", key.PublicKey.Fingerprint, outcome);
}
